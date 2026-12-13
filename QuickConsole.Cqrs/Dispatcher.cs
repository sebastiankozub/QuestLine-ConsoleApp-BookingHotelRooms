using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using QuickConsole.Abstractions;

namespace QuickConsole.Cqrs;

/// <summary>
/// Sends a request to its handler. Each request gets its own DI scope; registered validators run first,
/// and an unexpected exception is returned as an <see cref="Error.UnexpectedCode"/> failure.
/// </summary>
public sealed class Dispatcher(IServiceScopeFactory scopeFactory) : IDispatcher
{
    private static readonly ConcurrentDictionary<(Type Request, Type Response), object> Invokers = new();

    public async Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoker = (Invoker<TResponse>)Invokers.GetOrAdd(
            (request.GetType(), typeof(TResponse)),
            key => Activator.CreateInstance(typeof(Invoker<,>).MakeGenericType(key.Request, key.Response))!);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            return await invoker.InvokeAsync(request, scope.ServiceProvider, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result.Failure<TResponse>(Error.Unexpected(ex.Message));
        }
    }

    private abstract class Invoker<TResponse>
    {
        public abstract Task<Result<TResponse>> InvokeAsync(IRequest<TResponse> request, IServiceProvider services, CancellationToken cancellationToken);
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

            var handler = services.GetService<IRequestHandler<TRequest, TResponse>>();
            if (handler is null)
                return Result.Failure<TResponse>(Error.Unexpected($"No handler is registered for {typeof(TRequest).Name}."));

            return await handler.HandleAsync(typedRequest, cancellationToken);
        }
    }
}
