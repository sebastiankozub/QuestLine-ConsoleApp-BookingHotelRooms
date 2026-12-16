using Commandeer.Cmd;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Commandeer.Asp.Tests;

// This assembly is the app the tests host (lesson "Test assemblies are scanned as apps"): its public requests become
// the commands Count(), City(), Fail(), Boom(), Hold(text), Secret(), WhoAmI() and Note(text).

/// <summary>A query that answers the value of the host's <see cref="HostCounter"/> singleton.</summary>
public sealed record CountQuery : IQuery<int>;

/// <summary>A query that answers <c>IConfiguration["city"]</c> of the host.</summary>
public sealed record CityQuery : IQuery<string>;

/// <summary>A command whose handler returns a failed result.</summary>
public sealed record FailCommand : ICommand;

/// <summary>A command whose handler throws.</summary>
public sealed record BoomCommand : ICommand;

/// <summary>A command whose handler waits on the host's <see cref="HoldGate"/> until the test releases it.</summary>
public sealed record HoldCommand(string Text) : ICommand;

/// <summary>A command that no test maps for the attach pipe.</summary>
public sealed record SecretCommand : ICommand;

/// <summary>A command that succeeds at once, for mappings a test guards or maps late.</summary>
/// <param name="Text">Any text.</param>
public sealed record NoteCommand(string Text) : ICommand;

/// <summary>A query whose handler takes <see cref="ICaller"/> in its constructor and answers who it is.</summary>
public sealed record WhoAmIQuery : IQuery<WhoAmIAnswer>;

/// <summary>What <see cref="WhoAmIQuery"/> answers.</summary>
/// <param name="Name">The caller's name.</param>
/// <param name="IsRemote">True for a caller read from the attach pipe.</param>
public sealed record WhoAmIAnswer(string? Name, bool IsRemote);

/// <summary>The counter <see cref="CountQuery"/> answers, a singleton of the host.</summary>
internal sealed class HostCounter
{
    public int Value { get; set; }
}

/// <summary>
/// Holds <see cref="HoldCommand"/>'s handler: it marks <see cref="Started"/>, records its <see cref="ICaller"/> and waits
/// until the test calls <see cref="Release"/> (or, with <see cref="HonourToken"/>, its token is cancelled), then records
/// the caller once more.
/// </summary>
internal sealed class HoldGate
{
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => _started.Task;

    public Task Ended => _ended.Task;

    public Task Released => _released.Task;

    public bool? RemoteAtStart { get; set; }

    public bool? RemoteAtEnd { get; set; }

    public string? NameAtEnd { get; set; }

    /// <summary>True to let the handler's cancellation token end its wait too; false (the default) to ignore it.</summary>
    public bool HonourToken { get; set; }

    public void Start() => _started.TrySetResult();

    public void End() => _ended.TrySetResult();

    public void Release() => _released.TrySetResult();
}

internal sealed class CountQueryHandler(HostCounter counter) : IQueryHandler<CountQuery, int>
{
    public Task<Result<int>> HandleAsync(CountQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(counter.Value));
}

internal sealed class CityQueryHandler(IConfiguration configuration) : IQueryHandler<CityQuery, string>
{
    public Task<Result<string>> HandleAsync(CityQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(configuration["city"] ?? "(none)"));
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

internal sealed class HoldCommandHandler(HoldGate gate, IServiceProvider services) : ICommandHandler<HoldCommand>
{
    public async Task<Result<Unit>> HandleAsync(HoldCommand request, CancellationToken cancellationToken)
    {
        gate.RemoteAtStart = services.GetRequiredService<ICaller>().IsRemote;
        gate.Start();

        // not cancelled by the stop: the line keeps running until the test lets it go (F18), unless it honours its token
        if (gate.HonourToken)
            await gate.Released.WaitAsync(cancellationToken);
        else
            await gate.Released;

        // resolved again: the caller of this line, still there after the host began to stop
        var caller = services.GetRequiredService<ICaller>();
        gate.RemoteAtEnd = caller.IsRemote;
        gate.NameAtEnd = caller.Principal.Identity?.Name;
        gate.End();
        return Result.Success(Unit.Value);
    }
}

/// <summary>Answers the <see cref="ICaller"/> it was created with: it needs one registered.</summary>
/// <param name="caller">The caller of the line.</param>
internal sealed class WhoAmIQueryHandler(ICaller caller) : IQueryHandler<WhoAmIQuery, WhoAmIAnswer>
{
    /// <summary>Answers the caller's name and whether it is remote.</summary>
    /// <param name="request">Not used.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>The caller.</returns>
    public Task<Result<WhoAmIAnswer>> HandleAsync(WhoAmIQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(new WhoAmIAnswer(caller.Principal.Identity?.Name, caller.IsRemote)));
}

/// <summary>Handles <see cref="NoteCommand"/>: succeeds at once.</summary>
internal sealed class NoteCommandHandler : ICommandHandler<NoteCommand>
{
    /// <summary>Succeeds at once.</summary>
    /// <param name="request">Not used.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>Success.</returns>
    public Task<Result<Unit>> HandleAsync(NoteCommand request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(Unit.Value));
}

/// <summary>Handles the <see cref="SecretCommand"/> that no test maps, so a remote line naming it is refused.</summary>
internal sealed class SecretCommandHandler : ICommandHandler<SecretCommand>
{
    /// <summary>Succeeds at once.</summary>
    /// <param name="request">Not used.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>Success.</returns>
    public Task<Result<Unit>> HandleAsync(SecretCommand request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(Unit.Value));
}

/// <summary>
/// The generic host the tests run: <c>Host.CreateApplicationBuilder(CommandeerAttach.WithoutOwnArguments(args))</c> with
/// <c>AddCommandeer(this assembly).AddAttach()</c> under a test's own app name, the <see cref="HostCounter"/> and
/// <see cref="HoldGate"/> singletons, and no logging providers (the test reads what it needs through its own logger
/// factory).
/// </summary>
internal static class HostTestApp
{
    /// <summary>Builds the host, not started.</summary>
    /// <param name="args">The process's arguments, Commandeer's switches included.</param>
    /// <param name="appName">The attach pipe's app name, unique per test.</param>
    /// <param name="configure">Registers more services, before <c>AddCommandeer</c>; none when null.</param>
    /// <param name="attach">Whether to call <c>AddAttach()</c>.</param>
    /// <param name="afterAttach">Registers more services after <c>AddAttach()</c>; none when null.</param>
    /// <returns>The built host.</returns>
    public static IHost Build(
        string[] args, string appName, Action<HostApplicationBuilder>? configure = null, bool attach = true,
        Action<HostApplicationBuilder>? afterAttach = null)
    {
        var builder = Host.CreateApplicationBuilder(CommandeerAttach.WithoutOwnArguments(args));
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<HostCounter>();
        builder.Services.AddSingleton<HoldGate>();
        configure?.Invoke(builder);

        builder.Services.AddCommandeer(typeof(HostTestApp).Assembly);
        if (attach)
            builder.Services.AddAttach(o => o.AppName = appName);
        afterAttach?.Invoke(builder);

        return builder.Build();
    }
}
