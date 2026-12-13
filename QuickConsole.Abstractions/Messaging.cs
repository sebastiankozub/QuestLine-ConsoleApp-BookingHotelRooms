namespace QuickConsole.Abstractions;

/// <summary>A message that is answered with a <typeparamref name="TResponse"/>.</summary>
public interface IRequest<TResponse>;

/// <summary>A state-changing request with nothing to return.</summary>
public interface ICommand : IRequest<Unit>;

/// <summary>A state-changing request that returns a value.</summary>
public interface ICommand<TResponse> : IRequest<TResponse>;

/// <summary>A read-only request.</summary>
public interface IQuery<TResponse> : IRequest<TResponse>;

/// <summary>
/// Handles one request type. Expected failures are returned as a failed <see cref="Result{T}"/>;
/// only unexpected faults are thrown.
/// </summary>
public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    Task<Result<TResponse>> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
}

public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand, Unit>
    where TCommand : ICommand;

public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, TResponse>
    where TCommand : ICommand<TResponse>;

public interface IQueryHandler<in TQuery, TResponse> : IRequestHandler<TQuery, TResponse>
    where TQuery : IQuery<TResponse>;

/// <summary>Rules a request has to satisfy before its handler runs.</summary>
public interface IValidator<in TRequest>
{
    Result Validate(TRequest request);
}

public interface IDispatcher
{
    Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);

    /// <summary>
    /// For callers that learn the request type only at run time, such as one that read it from a command
    /// line. <paramref name="request"/> must implement <see cref="IRequest{TResponse}"/>.
    /// </summary>
    Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default);
}
