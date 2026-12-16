using System.Reflection;
using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// Sends a request to its handler. Each top-level request gets its own DI scope, in which the registered
/// <see cref="IPipelineBehavior{TRequest, TResponse}"/>s run in ascending
/// <see cref="IPipelineBehavior{TRequest, TResponse}.Order"/> around the handler. The dispatcher neither validates
/// (<see cref="ValidationBehavior{TRequest, TResponse}"/> does) nor catches anything: turning a fault into an
/// <see cref="Error.UnexpectedCode"/> failure and the caller's cancellation into an
/// <see cref="Error.CancelledCode"/> one is the job of <see cref="ExceptionBehavior{TRequest, TResponse}"/>, which
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Assembly[])"/>
/// registers.
/// </summary>
/// <remarks>
/// A request sent from inside a handler of this dispatcher's request, while that request is still running, is nested
/// (design 4.4): it runs in the caller's scope, through every behaviour, and is refused with an
/// <see cref="Error.UnexpectedCode"/> failure naming the chain once it is more than
/// <see cref="CqrsOptions.MaxNestingDepth"/> requests below the top-level one. The caller is tracked in an
/// <see cref="AsyncLocal{T}"/>, so a send left running after its caller's request ended, or one through another
/// container's dispatcher, is top-level again.
/// 
/// Internal: callers depend on <see cref="ICommandDispatcher"/>, <see cref="IQueryDispatcher"/> or
/// <see cref="IDispatcher"/>, all three resolved to one instance by
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Assembly[])"/>.
/// Invokers are cached per request type, so the reflection cost is paid once.
/// </remarks>
/// <param name="scopeFactory">Creates the DI scope each top-level request runs in.</param>
/// <param name="options">The nesting depth limit; the defaults when the app registered the dispatcher by hand.</param>
internal sealed class Dispatcher(IServiceScopeFactory scopeFactory, CqrsOptions? options = null)
    : IDispatcher, ICommandDispatcher, IQueryDispatcher
{
    private static readonly ConcurrentDictionary<(Type Request, Type Response), Invoker> Invokers = new();

    /// <summary>The request being handled in the current async flow, if any; see <see cref="Frame"/>.</summary>
    private static readonly AsyncLocal<Frame?> Current = new();

    private readonly int _maxNestingDepth = options?.MaxNestingDepth ?? CqrsOptions.DefaultMaxNestingDepth;

    /// <inheritdoc />
    public Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoker = (Invoker<TResponse>)GetInvoker(request.GetType(), typeof(TResponse));

        return InScopeAsync(request.GetType(), services => invoker.InvokeAsync(request, services, cancellationToken));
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

        return InScopeAsync(request.GetType(), services => invoker.InvokeUntypedAsync(request, services, cancellationToken));
    }

    private static Invoker GetInvoker(Type requestType, Type responseType) => Invokers.GetOrAdd(
        (requestType, responseType),
        key => (Invoker)Activator.CreateInstance(typeof(Invoker<,>).MakeGenericType(key.Request, key.Response))!);

    /// <summary>
    /// Runs <paramref name="send"/> nested in the caller's scope when a request of this dispatcher is running in the
    /// current async flow, or else in a new DI scope, disposed once the pipeline has finished. A nested request past
    /// the depth limit is refused before anything runs for it.
    /// </summary>
    /// <param name="requestType">The request's type, whose name goes into the chain.</param>
    /// <param name="send">Runs the pipeline in the given scope.</param>
    /// <returns>What <paramref name="send"/> returned, or the depth limit's failure.</returns>
    private async Task<Result<T>> InScopeAsync<T>(Type requestType, Func<IServiceProvider, Task<Result<T>>> send)
    {
        var caller = Current.Value;
        if (caller is not null && caller.Root.Owner == this && !caller.Root.Ended)
        {
            var chain = caller.Chain.Append(requestType.Name).ToArray();

            // the top-level request is depth 0, so a chain of n names is n - 1 deep
            if (chain.Length - 1 > _maxNestingDepth)
                return Result.Failure<T>(Error.Unexpected(
                    $"{requestType.Name} is nested more than {_maxNestingDepth} requests deep ({string.Join(" → ", chain)})."));

            // set inside this async method, so the caller's frame is back once it returns
            Current.Value = new Frame(caller.Root, chain);
            return await send(caller.Root.Services);
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var root = new Root(this, scope.ServiceProvider);
        Current.Value = new Frame(root, [requestType.Name]);
        try
        {
            return await send(scope.ServiceProvider);
        }
        finally
        {
            root.Ended = true;
        }
    }

    /// <summary>
    /// A top-level request's scope, shared by the requests nested in it, and whether it has ended, after which a send
    /// that still carries it (one left running on a background task) starts its own scope.
    /// </summary>
    /// <param name="owner">The dispatcher that created the scope.</param>
    /// <param name="services">The scope's provider.</param>
    private sealed class Root(Dispatcher owner, IServiceProvider services)
    {
        private volatile bool _ended;

        /// <summary>The dispatcher that created the scope; another container's dispatcher does not nest in it.</summary>
        public Dispatcher Owner { get; } = owner;

        /// <summary>The scope's provider, where nested requests resolve their behaviours and handlers.</summary>
        public IServiceProvider Services { get; } = services;

        /// <summary>True once the top-level request has finished and its scope is being disposed.</summary>
        public bool Ended
        {
            get => _ended;
            set => _ended = value;
        }
    }

    /// <summary>One running request: its top-level <see cref="Root"/> and the names from there down to it.</summary>
    /// <param name="Root">The top-level request's scope.</param>
    /// <param name="Chain">The request names from the top-level request to this one.</param>
    private sealed record Frame(Root Root, string[] Chain);

    // Bridges an untyped request to the generic Invoker<TRequest, TResponse> that knows its types.
    private abstract class Invoker
    {
        /// <summary>Runs the request and boxes the response, for <see cref="Dispatcher.SendAsync(object, CancellationToken)"/>.</summary>
        public abstract Task<Result<object>> InvokeUntypedAsync(object request, IServiceProvider services, CancellationToken cancellationToken);
    }

    private abstract class Invoker<TResponse> : Invoker
    {
        /// <summary>
        /// Runs the registered <see cref="IPipelineBehavior{TRequest, TResponse}"/>s, validation among them, in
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
        /// <summary>
        /// Builds the pipeline and runs it. The <c>next</c> each behaviour inside
        /// <see cref="BehaviorOrder.Event"/> receives is wrapped in <see cref="EventCollector.AttemptAsync{T}"/>, so
        /// every call of it is an attempt whose events are dropped when it fails (F27); without a registered
        /// <see cref="EventCollector"/> it is passed on as it is.
        /// </summary>
        public override async Task<Result<TResponse>> InvokeAsync(IRequest<TResponse> request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var typedRequest = (TRequest)request;
            var collector = services.GetService<EventCollector>();

            Func<Task<Result<TResponse>>> next = () => CallHandlerAsync(typedRequest, services, cancellationToken);

            // OrderBy is stable, so behaviours with the same Order keep their registration order
            var behaviors = services.GetServices<IPipelineBehavior<TRequest, TResponse>>().OrderBy(b => b.Order);
            foreach (var behavior in behaviors.Reverse())
            {
                var step = next;
                Func<Task<Result<TResponse>>> inner = collector is not null && behavior.Order > BehaviorOrder.Event
                    ? () => collector.AttemptAsync(step)
                    : step;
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
