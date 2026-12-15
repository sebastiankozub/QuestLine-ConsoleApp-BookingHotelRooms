namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// A message that is answered with a <typeparamref name="TResponse"/>. Prefer the more specific
/// <see cref="ICommand"/>, <see cref="ICommand{TResponse}"/> or <see cref="IQuery{TResponse}"/>; each public
/// request type found by the console becomes a command whose arguments are its constructor's parameters.
/// </summary>
/// <typeparam name="TResponse">What a successful handler returns.</typeparam>
public interface IRequest<TResponse>;

/// <summary>
/// A state-changing request with nothing to return. Handle it with an <see cref="ICommandHandler{TCommand}"/>;
/// its response type is <see cref="Unit"/>.
/// </summary>
public interface ICommand : IRequest<Unit>;

/// <summary>
/// A state-changing request that returns a value, such as the id of something it created. Handle it with an
/// <see cref="ICommandHandler{TCommand, TResponse}"/>.
/// </summary>
/// <typeparam name="TResponse">What a successful handler returns.</typeparam>
public interface ICommand<TResponse> : IRequest<TResponse>;

/// <summary>
/// A read-only request. Handle it with an <see cref="IQueryHandler{TQuery, TResponse}"/>; it should not change
/// any state, so it is safe to repeat.
/// </summary>
/// <typeparam name="TResponse">What a successful handler returns.</typeparam>
public interface IQuery<TResponse> : IRequest<TResponse>;

/// <summary>
/// Handles one request type. Expected failures are returned as a failed <see cref="Result{T}"/>;
/// only unexpected faults are thrown.
/// </summary>
/// <remarks>
/// Implement <see cref="ICommandHandler{TCommand}"/>, <see cref="ICommandHandler{TCommand, TResponse}"/> or
/// <see cref="IQueryHandler{TQuery, TResponse}"/> rather than this interface directly. Handlers are discovered
/// by assembly scanning, one per request type, and invoked through <see cref="IDispatcher"/>.
/// </remarks>
/// <typeparam name="TRequest">The request this handler answers.</typeparam>
/// <typeparam name="TResponse">The value of a successful result.</typeparam>
public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    /// <summary>
    /// Answers <paramref name="request"/>. Runs only after every <see cref="IValidator{TRequest}"/> registered
    /// for the request has passed, inside the registered <see cref="IPipelineBehavior{TRequest, TResponse}"/>s.
    /// An exception thrown here becomes an <see cref="Error.UnexpectedCode"/> failure whose message is only an id; the
    /// exception is logged under that id. Cancellation on <paramref name="cancellationToken"/> becomes an
    /// <see cref="Error.CancelledCode"/> failure, while a timeout of the handler's own stays unexpected.
    /// </summary>
    /// <param name="request">The request to answer, already validated.</param>
    /// <param name="cancellationToken">Cancelled when the caller gives up on the request.</param>
    /// <returns>A success with the response, or a failure describing an expected problem.</returns>
    Task<Result<TResponse>> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Handles an <see cref="ICommand"/> that returns nothing. Return <see cref="Unit.Value"/> on success; it
/// converts implicitly to <see cref="Result{T}"/>.
/// </summary>
/// <typeparam name="TCommand">The command this handler answers.</typeparam>
public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand, Unit>
    where TCommand : ICommand;

/// <summary>Handles an <see cref="ICommand{TResponse}"/> that returns a value.</summary>
/// <typeparam name="TCommand">The command this handler answers.</typeparam>
/// <typeparam name="TResponse">The value of a successful result.</typeparam>
public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, TResponse>
    where TCommand : ICommand<TResponse>;

/// <summary>Handles an <see cref="IQuery{TResponse}"/>.</summary>
/// <typeparam name="TQuery">The query this handler answers.</typeparam>
/// <typeparam name="TResponse">The value of a successful result.</typeparam>
public interface IQueryHandler<in TQuery, TResponse> : IRequestHandler<TQuery, TResponse>
    where TQuery : IQuery<TResponse>;

/// <summary>
/// Rules a request has to satisfy before its handler runs. Any number of validators may exist for one request
/// type; <see cref="IDispatcher"/> runs them in registration order and stops at the first failure.
/// </summary>
/// <typeparam name="TRequest">The request type being checked.</typeparam>
public interface IValidator<in TRequest>
{
    /// <summary>
    /// Checks <paramref name="request"/>. Return <see cref="Result.Success()"/> to let it through, or a
    /// failure, typically <see cref="Error.Validation"/>, to stop it before the handler.
    /// </summary>
    /// <param name="request">The request about to be handled.</param>
    /// <returns>A success, or the reason the request is rejected.</returns>
    Result Validate(TRequest request);
}

/// <summary>
/// The write side's entry point: sends an <see cref="ICommand"/> or <see cref="ICommand{TResponse}"/> to its
/// handler. Application code that changes state depends on this rather than on <see cref="IDispatcher"/>, so
/// the command/query split shows in its constructor.
/// </summary>
/// <remarks>
/// Registered by <c>services.AddCommandeerCqrs(assemblies)</c> from <c>Commandeer.Cqrs</c>, as the same instance
/// as <see cref="IQueryDispatcher"/> and <see cref="IDispatcher"/>; the pipeline (validators, the registered
/// <see cref="IPipelineBehavior{TRequest, TResponse}"/>s around the handler, error handling, DI scope per request)
/// is identical for all three.
/// </remarks>
public interface ICommandDispatcher
{
    /// <summary>Validates and handles a command that returns nothing.</summary>
    /// <param name="command">The command to send; not null.</param>
    /// <param name="cancellationToken">Cancels the command; passed on to the handler.</param>
    /// <returns><see cref="Unit.Value"/> on success, or the validator's or handler's failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    /// <exception cref="OperationCanceledException">
    /// Only from a behaviour that runs outside Commandeer's own; the caller's cancellation otherwise comes back as an
    /// <see cref="Error.CancelledCode"/> failure.
    /// </exception>
    Task<Result<Unit>> SendAsync(ICommand command, CancellationToken cancellationToken = default);

    /// <summary>Validates and handles a command that returns a value, such as the id of what it created.</summary>
    /// <typeparam name="TResponse">The value the command returns.</typeparam>
    /// <param name="command">The command to send; not null.</param>
    /// <param name="cancellationToken">Cancels the command; passed on to the handler.</param>
    /// <returns>The handler's result, or the validator's failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    /// <exception cref="OperationCanceledException">
    /// Only from a behaviour that runs outside Commandeer's own; the caller's cancellation otherwise comes back as an
    /// <see cref="Error.CancelledCode"/> failure.
    /// </exception>
    Task<Result<TResponse>> SendAsync<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default);
}

/// <summary>
/// The read side's entry point: sends an <see cref="IQuery{TResponse}"/> to its handler. Code that only reads
/// depends on this, so it cannot send a command by accident.
/// </summary>
/// <remarks>
/// Registered by <c>services.AddCommandeerCqrs(assemblies)</c> as the same instance as
/// <see cref="ICommandDispatcher"/> and <see cref="IDispatcher"/>, so the same validators and
/// <see cref="IPipelineBehavior{TRequest, TResponse}"/>s run around a query's handler.
/// </remarks>
public interface IQueryDispatcher
{
    /// <summary>Validates and handles a query.</summary>
    /// <typeparam name="TResponse">The value the query returns.</typeparam>
    /// <param name="query">The query to send; not null.</param>
    /// <param name="cancellationToken">Cancels the query; passed on to the handler.</param>
    /// <returns>The handler's result, or the validator's failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="OperationCanceledException">
    /// Only from a behaviour that runs outside Commandeer's own; the caller's cancellation otherwise comes back as an
    /// <see cref="Error.CancelledCode"/> failure.
    /// </exception>
    Task<Result<TResponse>> QueryAsync<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sends any request to its single <see cref="IRequestHandler{TRequest, TResponse}"/> after its
/// <see cref="IValidator{TRequest}"/>s have passed, wrapped in the registered
/// <see cref="IPipelineBehavior{TRequest, TResponse}"/>s. For generic callers that handle commands and queries
/// alike, such as the text layer; application code prefers <see cref="ICommandDispatcher"/> and
/// <see cref="IQueryDispatcher"/>. Register it with <c>services.AddCommandeerCqrs(assemblies)</c> from
/// <c>Commandeer.Cqrs</c>.
/// </summary>
public interface IDispatcher
{
    /// <summary>
    /// Validates and handles <paramref name="request"/> in a DI scope of its own, through the registered
    /// behaviours. Exceptions from a behaviour inside the built-in one, or from the handler, come back as
    /// <see cref="Error.UnexpectedCode"/> failures with an id that matches the logged exception, and the caller's
    /// own cancellation as an <see cref="Error.CancelledCode"/> failure.
    /// </summary>
    /// <typeparam name="TResponse">The response type declared by the request.</typeparam>
    /// <param name="request">The request to send; not null.</param>
    /// <param name="cancellationToken">Cancels the request; passed on to the handler.</param>
    /// <returns>The validator's failure, or the handler's result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="OperationCanceledException">
    /// Only from a behaviour that runs outside Commandeer's own; the caller's cancellation otherwise comes back as an
    /// <see cref="Error.CancelledCode"/> failure.
    /// </exception>
    Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);

    /// <summary>
    /// For callers that learn the request type only at run time, such as one that read it from a command
    /// line. <paramref name="request"/> must implement <see cref="IRequest{TResponse}"/>; otherwise the result
    /// is an <see cref="Error.UnexpectedCode"/> failure.
    /// </summary>
    /// <param name="request">The request to send; not null.</param>
    /// <param name="cancellationToken">Cancels the request; passed on to the handler.</param>
    /// <returns>The handler's result with its value boxed, or a failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="OperationCanceledException">
    /// Only from a behaviour that runs outside Commandeer's own; the caller's cancellation otherwise comes back as an
    /// <see cref="Error.CancelledCode"/> failure.
    /// </exception>
    Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default);
}
