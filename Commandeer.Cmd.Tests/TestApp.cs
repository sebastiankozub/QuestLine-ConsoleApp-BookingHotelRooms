using System.Collections.Concurrent;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Tests;

// This assembly is scanned as the app by ProcessRunTests and AttachTests: its public requests become the commands
// Note(text), Fail(), Boom(), Count() and Secret().

/// <summary>A command that succeeds; its handler can be held with <see cref="HandlerLog.BeforeNote"/>.</summary>
public record NoteCommand(string Text) : ICommand;

/// <summary>A command whose handler returns a failed result.</summary>
public record FailCommand : ICommand;

/// <summary>A command whose handler throws.</summary>
public record BoomCommand : ICommand;

/// <summary>A query that returns 1.</summary>
public record CountQuery : IQuery<int>;

/// <summary>A command that no attach test maps.</summary>
public record SecretCommand : ICommand;

/// <summary>
/// What the handlers did, when a test registers one in the app's services: each handler writes <c>start ...</c> and
/// <c>end ...</c>, and a <see cref="NoteCommand"/> waits for <see cref="BeforeNote"/> in between.
/// </summary>
internal sealed class HandlerLog
{
    public ConcurrentQueue<string> Entries { get; } = new();

    public Func<NoteCommand, Task> BeforeNote { get; set; } = _ => Task.CompletedTask;
}

internal sealed class NoteCommandHandler(HandlerLog? log = null) : ICommandHandler<NoteCommand>
{
    public async Task<Result<Unit>> HandleAsync(NoteCommand request, CancellationToken cancellationToken)
    {
        log?.Entries.Enqueue($"start {request.Text}");
        if (log is not null)
            await log.BeforeNote(request);
        log?.Entries.Enqueue($"end {request.Text}");

        return Result.Success(Unit.Value);
    }
}

internal sealed class FailCommandHandler : ICommandHandler<FailCommand>
{
    public Task<Result<Unit>> HandleAsync(FailCommand request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure<Unit>(Error.Validation("It fails.")));
}

internal sealed class BoomCommandHandler : ICommandHandler<BoomCommand>
{
    public Task<Result<Unit>> HandleAsync(BoomCommand request, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("boom");
}

internal sealed class CountQueryHandler : IQueryHandler<CountQuery, int>
{
    public Task<Result<int>> HandleAsync(CountQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(1));
}

internal sealed class SecretCommandHandler(HandlerLog? log = null) : ICommandHandler<SecretCommand>
{
    public Task<Result<Unit>> HandleAsync(SecretCommand request, CancellationToken cancellationToken)
    {
        log?.Entries.Enqueue("start secret");
        return Task.FromResult(Result.Success(Unit.Value));
    }
}
