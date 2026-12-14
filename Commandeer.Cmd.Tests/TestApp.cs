using System.Collections.Concurrent;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Tests;

// This assembly is scanned as the app by ProcessRunTests and AttachTests: its public requests become the commands
// Note(text), Fail(), Boom(), Count(), Secret() and WhoAmI().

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

/// <summary>A query whose handler answers with the caller's name and whether it is remote: <c>name|True</c>.</summary>
public record WhoAmIQuery : IQuery<string>;

/// <summary>
/// What the handlers did, when a test registers one in the app's services: each handler writes <c>start ...</c> and
/// <c>end ...</c>, and a <see cref="NoteCommand"/> waits for <see cref="BeforeNote"/> in between.
/// </summary>
internal sealed class HandlerLog
{
    public ConcurrentQueue<string> Entries { get; } = new();

    public Func<NoteCommand, Task> BeforeNote { get; set; } = _ => Task.CompletedTask;

    /// <summary>The cancellation token the last <see cref="NoteCommand"/> handler got, set before <see cref="BeforeNote"/>.</summary>
    public CancellationToken NoteToken { get; set; }
}

internal sealed class NoteCommandHandler(HandlerLog? log = null) : ICommandHandler<NoteCommand>
{
    public async Task<Result<Unit>> HandleAsync(NoteCommand request, CancellationToken cancellationToken)
    {
        log?.Entries.Enqueue($"start {request.Text}");
        if (log is not null)
        {
            log.NoteToken = cancellationToken;
            await log.BeforeNote(request);
        }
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

/// <summary>The last <see cref="ICaller"/> a <see cref="WhoAmIQuery"/> handler got, when a test registers one.</summary>
internal sealed class CallerProbe
{
    public ICaller? Caller { get; set; }
}

internal sealed class WhoAmIQueryHandler(ICaller caller, CallerProbe? probe = null) : IQueryHandler<WhoAmIQuery, string>
{
    public Task<Result<string>> HandleAsync(WhoAmIQuery request, CancellationToken cancellationToken)
    {
        if (probe is not null)
            probe.Caller = caller;
        return Task.FromResult(Result.Success($"{caller.Principal.Identity?.Name}|{caller.IsRemote}"));
    }
}