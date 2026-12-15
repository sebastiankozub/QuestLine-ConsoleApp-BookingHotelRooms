using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// Sends a request to its handler. Each request gets its own DI scope; registered validators run first, then
/// the registered <see cref="IPipelineBehavior{TRequest, TResponse}"/>s in ascending
/// <see cref="IPipelineBehavior{TRequest, TResponse}.Order"/> around the handler. The dispatcher catches nothing:
/// turning a fault into an <see cref="Error.UnexpectedCode"/> failure and the caller's cancellation into an
/// <see cref="Error.CancelledCode"/> one is the job of <see cref="ExceptionBehavior{TRequest, TResponse}"/>, which
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs"/> registers.
/// </summary>
/// <remarks>
/// Internal: callers depend on <see cref="ICommandDispatcher"/>, <see cref="IQueryDispatcher"/> or
/// <see cref="IDispatcher"/>, all three resolved to one instance by
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs"/>. Invokers are cached per request type, so the
/// reflection cost is paid once.
/// </remarks>
/// <param name="scopeFactory">Creates the DI scope each request runs in.</param>
internal sealed class Dispatcher(IServiceScopeFactory scopeFactory) : IDispatcher, ICommandDispatcher, IQueryDispatcher
{
    private static readonly ConcurrentDictionary<(Type Request, Type Response), Invoker> Invokers = new();

    /// <inheritdoc />
    public Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoker = (Invoker<TResponse>)GetInvoker(request.GetType(), typeof(TResponse));

        return InScopeAsync(services => invoker.InvokeAsync(request, services, cancellationToken));
    }

    /// <inheritdoc />
    public Task<Result<Unit>> SendAsync(ICommand command, CancellationToken cancellationToken = default) =>
        SendAsync<Unit>(command, cancellationToken);

    /// <inheritdoc />
    public Task<Result<TResponse>> SendAsync<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default) =>
        SendAsync((IRequest<TResponse>)command, cancellationToken);

    /// <inheritdoc />
    public Task<Result<TResponse>> QueryAsync<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default) =>
        SendAsync((IRequest<TResponse>)query, cancellationToken);

    /// <inheritdoc />
    public Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var contract = request.GetType().GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>));

        if (contract is null)
            return Task.FromResult(Result.Failure<object>(Error.Unexpected($"{request.GetType().Name} is not a request.")));

        var invoker = GetInvoker(request.GetType(), contract.GetGenericArguments()[0]);

        return InScopeAsync(services => invoker.InvokeUntypedAsync(request, services, cancellationToken));
    }

    private static Invoker GetInvoker(Type requestType, Type responseType) => Invokers.GetOrAdd(
        (requestType, responseType),
        key => (Invoker)Activator.CreateInstance(typeof(Invoker<,>).MakeGenericType(key.Request, key.Response))!);

    /// <summary>
    /// Runs <paramref name="send"/> in the request's own DI scope, disposed once the pipeline has finished.
    /// </summary>
    private async Task<Result<T>> InScopeAsync<T>(Func<IServiceProvider, Task<Result<T>>> send)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await send(scope.ServiceProvider);
    }

    // Bridges an untyped request to the generic Invoker<TRequest, TResponse> that knows its types.
    private abstract class Invoker
    {
        /// <summary>Runs the request and boxes the response, for <see cref="Dispatcher.SendAsync(object, CancellationToken)"/>.</summary>
        public abstract Task<Result<object>> InvokeUntypedAsync(object request, IServiceProvider services, CancellationToken cancellationToken);
    }

    private abstract class Invoker<TResponse> : Invoker
    {
        /// <summary>
        /// Runs the validators, then the registered <see cref="IPipelineBehavior{TRequest, TResponse}"/>s in
        /// ascending order around the handler, all resolved from <paramref name="services"/>.
        /// </summary>
        public abstract Task<Result<TResponse>> InvokeAsync(IRequest<TResponse> request, IServiceProvider services, CancellationToken cancellationToken);

        public override async Task<Result<object>> InvokeUntypedAsync(object request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var result = await InvokeAsync((IRequest<TResponse>)request, services, cancellationToken);
            return result.Map<object>(value => value!);
        }
    }

    private sealed class Invoker<TRequest, TResponse> : Invoker<TResponse> where TRequest : IRequest<TResponse>
    {
        public override async Task<Result<TResponse>> InvokeAsync(IRequest<TResponse> request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var typedRequest = (TRequest)request;

            foreach (var validator in services.GetServices<IValidator<TRequest>>())
            {
                var validation = validator.Validate(typedRequest);
                if (validation.IsFailure)
                    return Result.Failure<TResponse>(validation.Error);
            }

            Func<Task<Result<TResponse>>> next = () => CallHandlerAsync(typedRequest, services, cancellationToken);

            // OrderBy is stable, so behaviours with the same Order keep their registration order
            var behaviors = services.GetServices<IPipelineBehavior<TRequest, TResponse>>().OrderBy(b => b.Order);
            foreach (var behavior in behaviors.Reverse())
            {
                var inner = next;
                next = () => behavior.HandleAsync(typedRequest, inner, cancellationToken);
            }

            return await next();
        }

        /// <summary>The innermost step of the pipeline: resolves and calls the request's one handler.</summary>
        private static async Task<Result<TResponse>> CallHandlerAsync(TRequest request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var handler = services.GetService<IRequestHandler<TRequest, TResponse>>();
            if (handler is null)
                return Result.Failure<TResponse>(Error.Unexpected($"No handler is registered for {typeof(TRequest).Name}."));

            return await handler.HandleAsync(request, cancellationToken);
        }
    }
}
