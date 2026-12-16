using System.Security.Claims;
using Commandeer.Console;
using Commandeer.Console.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// What an app declared with <see cref="AttachExtensions"/>: whether attach is on, its <see cref="AttachOptions"/>
/// and what is mapped with which checks (<see cref="AttachRequestBuilder"/>). Hooked into the app as an
/// <see cref="ISessionHook"/>, it checks the mapping, the name, the operators group and the limits before the app's
/// <see cref="CommandeerApp.OnStart"/> actions and starts an <see cref="AttachServer"/> with each prompt or embedded
/// session (design D26, D30-D32). <c>Commandeer.Asp</c> registers one in a generic host's container instead
/// (<c>AddAttach()</c>, mapped through <c>IHost</c>), whose hosted service checks it and starts it (design 6.11).
/// </summary>
internal sealed class AttachSetup : ISessionHook
{
    /// <summary>The configuration key that switches attach off with <c>false</c>; <c>true</c> never switches it on.</summary>
    internal const string EnabledKey = "Commandeer:Attach:Enabled";

    /// <summary>The largest <see cref="AttachOptions.MaxLineLength"/>: 16 MiB (design D34).</summary>
    internal const int MaxLineLengthLimit = 16 * 1024 * 1024;

    private readonly Func<IConfiguration?> _configuration;
    private readonly object _sealLock = new();

    /// <summary>Set by <see cref="Seal"/>: from then on both <c>AddBeforeSeal</c> overloads throw.</summary>
    private bool _sealed;

    /// <summary>Creates a setup with nothing mapped and attach off.</summary>
    /// <param name="configuration">
    /// The configuration of the app this setup belongs to, read when a session starts, whose <see cref="EnabledKey"/>
    /// can switch attach off: <see cref="Commandeer.App.AppBuilder.Configuration"/>, or a host's
    /// <see cref="IConfiguration"/>; null when there is none.
    /// </param>
    public AttachSetup(Func<IConfiguration?> configuration)
    {
        _configuration = configuration;
        Listen = (name, processId) => AttachEndpoint.Listen(name, processId, Options.OperatorsGroup);
    }

    /// <summary>
    /// True for a generic host's setup (<c>Commandeer.Asp</c>'s <c>AddAttach()</c>), false for a console app's: the
    /// message of a call after <see cref="Seal"/> names the host's start or the app's <c>RunAsync</c> (design D36).
    /// </summary>
    internal bool IsHost { get; init; }

    /// <summary>True once the app's code called <see cref="AttachExtensions.EnableAttach"/>.</summary>
    public bool Enabled { get; set; }

    /// <summary>The options the app's code set.</summary>
    public AttachOptions Options { get; } = new();

    /// <summary>The request types mapped one by one with <see cref="AttachExtensions.MapAttach{T}"/>, each with its mapping.</summary>
    public List<(Type Type, AttachRequestBuilder Builder)> Mapped { get; } = [];

    /// <summary>The mappings of <see cref="AttachExtensions.MapAttachQueries"/>, one per call.</summary>
    public List<AttachRequestBuilder> Queries { get; } = [];

    /// <summary>The mappings of <see cref="AttachExtensions.MapAttachAll"/>, one per call.</summary>
    public List<AttachRequestBuilder> All { get; } = [];

    /// <summary>
    /// Opens the pipe for an app name and process id: <see cref="AttachEndpoint.Listen(string, int, string?)"/> with the
    /// operators group, replaced by tests that need a listener of their own.
    /// </summary>
    internal Func<string, int, AttachListener> Listen { get; set; }

    /// <summary>
    /// Reads the caller of an accepted connection: <see cref="AttachCaller.Read"/>, replaced by tests that give an
    /// anonymous or foreign caller on any system. Null means anonymous; an exception counts as null.
    /// </summary>
    internal Func<Stream, ClaimsPrincipal?> ReadCaller { get; set; } = AttachCaller.Read;

    /// <summary>The first wait after the listener failed twice in a row; it doubles with each failure, up to a second.</summary>
    internal TimeSpan AcceptBackOff { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// How long stopping the <see cref="AttachServer"/> waits for its connections, a line still running on one among
    /// them, before <see cref="AttachServer.DisposeAsync"/> returns: 5 seconds, shortened by tests. A test seam; the line
    /// itself is not cut off and keeps its caller until it ends.
    /// </summary>
    internal TimeSpan StopWait { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The <see cref="AttachServer"/> that <see cref="StartAsync"/> started last, or null before. A test seam, so a test
    /// can stop the server while a line runs: the session's own dispose waits for the running line first.
    /// </summary>
    internal AttachServer? Server { get; private set; }

    /// <summary>
    /// Locks the mappings before the startup check (F23, D36), so the running map reads mappings and checks that no
    /// longer change, and a later <c>MapAttach</c> or <c>Require</c> throws at the call
    /// (<see cref="AddBeforeSeal(string, string, Action)"/>).
    /// <c>Commandeer.Asp</c> calls it where <c>RunOrProcessAsync</c> and the host's start check the mapping; a console
    /// app's <see cref="Check"/> calls it as the app starts, which happens once since an app builds one session.
    /// </summary>
    internal void Seal()
    {
        lock (_sealLock)
            _sealed = true;
    }

    /// <summary>
    /// Runs <paramref name="add"/>, which adds a mapping or a check, unless <see cref="Seal"/> has been called; under
    /// the same lock, so nothing is added once <see cref="Seal"/> has returned.
    /// </summary>
    /// <param name="method">The call the app made, such as <c>MapAttach</c> or <c>Require</c>, for the message.</param>
    /// <param name="declaration">The call as the app wrote it, such as <c>MapAttach&lt;CountQuery&gt;().Require</c>.</param>
    /// <param name="add">What the call adds.</param>
    /// <exception cref="InvalidOperationException">
    /// The setup is sealed; nothing is added. A host's: "&lt;method&gt; must be called before the host runs: the
    /// mappings are checked when RunOrProcessAsync or the host's start begins (&lt;declaration&gt;)." A console app's:
    /// "&lt;method&gt; must be called before the app runs: the mappings are checked when RunAsync or RunOrProcessAsync
    /// begins (&lt;declaration&gt;)." (design D36)
    /// </exception>
    internal void AddBeforeSeal(string method, string declaration, Action add) =>
        AddBeforeSeal(
            () => IsHost
                ? $"{method} must be called before the host runs: the mappings are checked when RunOrProcessAsync or "
                  + $"the host's start begins ({declaration})."
                : $"{method} must be called before the app runs: the mappings are checked when RunAsync or "
                  + $"RunOrProcessAsync begins ({declaration}).",
            add);

    /// <summary>
    /// Runs <paramref name="add"/> unless <see cref="Seal"/> has been called, as the other overload does, with a message
    /// of the caller's own: <c>Commandeer.Asp</c>'s <c>RequireAuthorization</c> records its policy names and adds its
    /// check in this one step, so a call racing the start adds neither and is told about its policy names.
    /// </summary>
    /// <param name="sealedMessage">Gives the message of the exception when the setup is sealed.</param>
    /// <param name="add">What the call adds.</param>
    /// <exception cref="InvalidOperationException">The setup is sealed; nothing is added.</exception>
    internal void AddBeforeSeal(Func<string> sealedMessage, Action add)
    {
        lock (_sealLock)
        {
            if (_sealed)
                throw new InvalidOperationException(sealedMessage());

            add();
        }
    }

    /// <summary>
    /// Seals the setup (<see cref="Seal"/>) and checks what the app declared, before any
    /// <see cref="CommandeerApp.OnStart"/> action: the mapping against the app's commands, and, once
    /// <see cref="AttachExtensions.EnableAttach"/> was called, the app's name, the operators group and the limits,
    /// whatever the configuration says (a bad declaration is bad in code).
    /// </summary>
    /// <param name="commands">The app's commands, the built-in ones included.</param>
    /// <exception cref="InvalidOperationException">
    /// A mapped type is not one of the app's commands; <see cref="AttachOptions.AppName"/> is empty, white space or holds
    /// a path separator; <see cref="AttachOptions.OperatorsGroup"/> names no group the system knows; or a timeout is not
    /// positive.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="AttachOptions.MaxLineLength"/> is not from 1 byte to 16 MiB (<see cref="MaxLineLengthLimit"/>), design D34.
    /// </exception>
    public void Check(ConsoleCommands commands)
    {
        // a console app starts here; a host has sealed already
        Seal();
        AttachMap.Create(commands, this);

        if (!Enabled)
            return;

        var name = Options.AppName;
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\']) >= 0)
            throw new InvalidOperationException(
                $"AttachOptions.AppName '{name}' cannot name the attach pipe: give a name without '/' or '\\'.");

        if (Options.MaxLineLength is < 1 or > MaxLineLengthLimit)
            throw new ArgumentOutOfRangeException(
                "AttachOptions.MaxLineLength", Options.MaxLineLength,
                $"AttachOptions.MaxLineLength must be from 1 byte to 16 MiB ({MaxLineLengthLimit} bytes); it is {Options.MaxLineLength}.");
        if (Options.LineTimeout <= TimeSpan.Zero)
            throw new InvalidOperationException($"AttachOptions.LineTimeout must be positive; it is {Options.LineTimeout}.");
        if (Options.IdleTimeout <= TimeSpan.Zero)
            throw new InvalidOperationException($"AttachOptions.IdleTimeout must be positive; it is {Options.IdleTimeout}.");

        if (Options.OperatorsGroup is { } group)
            AttachEndpoint.ResolveGroup(group);
    }

    /// <summary>
    /// True when <see cref="StartAsync"/> would open the pipe: attach is <see cref="Enabled"/> and the configuration does
    /// not switch it off with <c>false</c> under <see cref="EnabledKey"/>. Read when asked, as a session starts.
    /// </summary>
    internal bool IsOn => Enabled && !IsSwitchedOff();

    /// <inheritdoc />
    /// <exception cref="IOException">The pipe or socket exists already or cannot be created; on Linux its path is too long.</exception>
    public Task<IAsyncDisposable?> StartAsync(HostedSession hosted)
    {
        if (!IsOn)
            return Task.FromResult<IAsyncDisposable?>(null);

        var name = Options.AppName;
        var map = AttachMap.Create(hosted.Commands, this);
        var loggers = hosted.Services.GetService<ILoggerFactory>();
        var audit = new AttachAudit(loggers?.CreateLogger(AttachAudit.Category) ?? NullLogger.Instance);

        var listener = Listen(name, Environment.ProcessId);
        var server = new AttachServer(listener, hosted, map, audit, Options, ReadCaller, AcceptBackOff, StopWait);
        Server = server;
        server.Start();

        return Task.FromResult<IAsyncDisposable?>(server);
    }

    // only "false" counts: configuration can switch attach off, never on (D32)
    private bool IsSwitchedOff() =>
        bool.TryParse(_configuration()?[EnabledKey], out var enabled) && !enabled;
}
