using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.TestApp;

/// <summary>Waits <paramref name="Milliseconds"/> on its token, so Ctrl+C cancels it.</summary>
/// <param name="Milliseconds">How long to sleep.</param>
public sealed record SleepCommand(int Milliseconds) : ICommand;

/// <summary>Answers 1 at once.</summary>
public sealed record CountQuery : IQuery<int>;

/// <summary>Sleeps on the line's token; writes "Sleep started." to stderr first, so a test knows when to press.</summary>
internal sealed class SleepCommandHandler : ICommandHandler<SleepCommand>
{
    /// <summary>Sleeps until the time is up or the caller cancels.</summary>
    /// <param name="request">How long to sleep.</param>
    /// <param name="cancellationToken">The line's token, cancelled by Ctrl+C.</param>
    /// <returns>Success once the time is up.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<Result<Unit>> HandleAsync(SleepCommand request, CancellationToken cancellationToken)
    {
        await System.Console.Error.WriteLineAsync("Sleep started.");
        await System.Console.Error.FlushAsync();
        await Task.Delay(request.Milliseconds, cancellationToken);
        return Result.Success(Unit.Value);
    }
}

/// <summary>Answers <see cref="CountQuery"/>.</summary>
internal sealed class CountQueryHandler : IQueryHandler<CountQuery, int>
{
    /// <summary>Answers 1.</summary>
    /// <param name="request">The query.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>1.</returns>
    public Task<Result<int>> HandleAsync(CountQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(1));
}
