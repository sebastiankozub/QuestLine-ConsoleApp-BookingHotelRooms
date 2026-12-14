using Commandeer.Console;
using Commandeer.Console.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// What an app declared with <see cref="AttachExtensions"/>: whether attach is on, its <see cref="AttachOptions"/>
/// and what is mapped. Hooked into the app as an <see cref="ISessionHook"/>, it checks the mapping before the app's
/// <see cref="CommandeerApp.OnStart"/> actions and starts an <see cref="AttachServer"/> with each prompt or embedded
/// session (design D26, D30, D32).
/// </summary>
/// <param name="app">The app this setup belongs to; its configuration can switch attach off.</param>
internal sealed class AttachSetup(CommandeerApp app) : ISessionHook
{
    /// <summary>The configuration key that switches attach off with <c>false</c>; <c>true</c> never switches it on.</summary>
    internal const string EnabledKey = "Commandeer:Attach:Enabled";

    /// <summary>True once the app's code called <see cref="AttachExtensions.EnableAttach"/>.</summary>
    public bool Enabled { get; set; }

    /// <summary>The options the app's code set.</summary>
    public AttachOptions Options { get; } = new();

    /// <summary>The request types mapped one by one with <see cref="AttachExtensions.MapAttach{T}"/>.</summary>
    public List<Type> Mapped { get; } = [];

    /// <summary>True after <see cref="AttachExtensions.MapAttachQueries"/>.</summary>
    public bool AllQueries { get; set; }

    /// <summary>True after <see cref="AttachExtensions.MapAttachAll"/>.</summary>
    public bool AllRequests { get; set; }

    /// <inheritdoc />
    public void Check(ConsoleCommands commands) => AttachMap.Create(commands, this);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException"><see cref="AttachOptions.AppName"/> is empty or holds a path separator.</exception>
    public Task<IAsyncDisposable?> StartAsync(HostedSession hosted)
    {
        if (!Enabled || IsSwitchedOff())
            return Task.FromResult<IAsyncDisposable?>(null);

        var name = Options.AppName;
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\']) >= 0)
            throw new InvalidOperationException(
                $"AttachOptions.AppName '{name}' cannot name the attach pipe: give a name without '/' or '\\'.");

        var map = AttachMap.Create(hosted.Commands, this);
        var loggers = hosted.Services.GetService<ILoggerFactory>();
        var audit = new AttachAudit(loggers?.CreateLogger(AttachAudit.Category) ?? NullLogger.Instance);

        var listener = AttachEndpoint.Listen(name, Environment.ProcessId);
        var server = new AttachServer(listener, hosted, map, audit);
        server.Start();

        return Task.FromResult<IAsyncDisposable?>(server);
    }

    // only "false" counts: configuration can switch attach off, never on (D32)
    private bool IsSwitchedOff() =>
        bool.TryParse(app.Configuration[EnabledKey], out var enabled) && !enabled;
}
