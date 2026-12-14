using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Asp.TestHost;

/// <summary>A query that answers 1.</summary>
public sealed record CountQuery : IQuery<int>;

/// <summary>A command whose handler returns a failed result.</summary>
public sealed record FailCommand : ICommand;

/// <summary>Answers <see cref="CountQuery"/> with 1.</summary>
internal sealed class CountQueryHandler : IQueryHandler<CountQuery, int>
{
    /// <summary>Answers 1.</summary>
    /// <param name="request">The query.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A successful result of 1.</returns>
    public Task<Result<int>> HandleAsync(CountQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(1));
}

/// <summary>Fails every <see cref="FailCommand"/>.</summary>
internal sealed class FailCommandHandler : ICommandHandler<FailCommand>
{
    /// <summary>Returns a failed result.</summary>
    /// <param name="request">The command.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A validation failure.</returns>
    public Task<Result<Unit>> HandleAsync(FailCommand request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure<Unit>(Error.Validation("It fails.")));
}
