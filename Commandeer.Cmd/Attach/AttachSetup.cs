using Commandeer.Console;
using Commandeer.Console.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// What an app declared with <see cref="AttachExtensions"/>: whether attach is on, its <see cref="AttachOptions"/>
/// and what is mapped. Hooked into the app as an <see cref="ISessionHook"/>, it checks the mapping and the name before the app's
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

    /// <summary>
    /// Opens the pipe for an app name and process id: <see cref="AttachEndpoint.Listen"/>, replaced by tests that need a
    /// listener of their own.
    /// </summary>
    internal Func<string, int, AttachListener> Listen { get; set; } = AttachEndpoint.Listen;

    /// <summary>
    /// Checks what the app declared, before any <see cref="CommandeerApp.OnStart"/> action: the mapping against the app's
    /// commands, and, once <see cref="AttachExtensions.EnableAttach"/> was called, the app's name, whatever the
    /// configuration says (a bad declaration is bad in code).
    /// </summary>
    /// <param name="commands">The app's commands, the built-in ones included.</param>
    /// <exception cref="InvalidOperationException">
    /// A mapped type is not one of the app's commands, or <see cref="AttachOptions.AppName"/> is empty, white space or
    /// holds a path separator.
    /// </exception>
    public void Check(ConsoleCommands commands)
    {
        AttachMap.Create(commands, this);

        var name = Options.AppName;
        if (Enabled && (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\']) >= 0))
            throw new InvalidOperationException(
                $"AttachOptions.AppName '{name}' cannot name the attach pipe: give a name without '/' or '\\'.");
    }

    /// <inheritdoc />
    /// <exception cref="IOException">The pipe or socket exists already or cannot be created; on Linux its path is too long.</exception>
    public Task<IAsyncDisposable?> StartAsync(HostedSession hosted)
    {
        if (!Enabled || IsSwitchedOff())
            return Task.FromResult<IAsyncDisposable?>(null);

        var name = Options.AppName;
        var map = AttachMap.Create(hosted.Commands, this);
        var loggers = hosted.Services.GetService<ILoggerFactory>();
        var audit = new AttachAudit(loggers?.CreateLogger(AttachAudit.Category) ?? NullLogger.Instance);

        var listener = Listen(name, Environment.ProcessId);
        var server = new AttachServer(listener, hosted, map, audit);
        server.Start();

        return Task.FromResult<IAsyncDisposable?>(server);
    }

    // only "false" counts: configuration can switch attach off, never on (D32)
    private bool IsSwitchedOff() =>
        bool.TryParse(app.Configuration[EnabledKey], out var enabled) && !enabled;
}
