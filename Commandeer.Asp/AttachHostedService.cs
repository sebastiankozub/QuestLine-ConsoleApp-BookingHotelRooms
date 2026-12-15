using System.Runtime.ExceptionServices;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Commandeer.Console.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Commandeer.Asp;

/// <summary>
/// The attach pipe of a generic host, registered by <see cref="AttachServiceCollectionExtensions.AddAttach"/> (design
/// 6.11, D35): <see cref="StartAsync"/> checks the mapping and waits for
/// <see cref="IHostApplicationLifetime.ApplicationStarted"/>, then, when the pipe is on, a session of its own starts with
/// the container's <see cref="IOutputSink"/> services and the <see cref="AttachSetup"/> starts its
/// <see cref="AttachServer"/> in front of it, so no line is taken before every hosted service has started. A pipe that
/// cannot open is logged and stops the host (<see cref="ListenFailure"/>). <see cref="StopAsync"/> stops the server as a
/// console's session does when it closes (F18), then the session, waiting no longer than the host's shutdown timeout.
/// </summary>
/// <param name="setup">What the app declared: options and mappings.</param>
/// <param name="commands">The app's commands, the built-in ones included.</param>
/// <param name="sessions">Creates the pipe's session over the host's container.</param>
/// <param name="services">The host's root services: the outputs, and the logger factory of its logs.</param>
/// <param name="lifetime">The host's lifetime, whose <c>ApplicationStarted</c> starts the pipe.</param>
/// <param name="policies">The policies the mappings require, checked before the pipe listens.</param>
internal sealed class AttachHostedService(
    AttachSetup setup,
    ConsoleCommands commands,
    CommandSessionFactory sessions,
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    AttachPolicies policies) : IHostedService
{
    private readonly object _lock = new();
    private readonly ILogger _logger =
        services.GetService<ILoggerFactory>()?.CreateLogger(AttachAudit.Category) ?? NullLogger.Instance;

    private CancellationTokenRegistration _started;
    private CommandSession? _session;
    private IAsyncDisposable? _server;
    private bool _stopped;

    /// <summary>
    /// The exception that kept the pipe from listening once the host had started, such as an <see cref="IOException"/>
    /// for a pipe that exists already or a Linux socket path that is too long; null while none happened.
    /// <see cref="CommandeerHostExtensions.RunOrProcessAsync(IHost, string[])"/> rethrows it once the host has stopped.
    /// </summary>
    public ExceptionDispatchInfo? ListenFailure { get; private set; }

    /// <summary>
    /// Locks the mappings (<see cref="AttachSetup.Seal"/>), checks them against the app's commands and the options, and
    /// that every policy a mapping requires is registered (<see cref="AttachPolicies"/>), then registers the start of the
    /// pipe on <see cref="IHostApplicationLifetime.ApplicationStarted"/>.
    /// </summary>
    /// <param name="cancellationToken">Not used: nothing waits here.</param>
    /// <returns>A task that completes once the checks passed.</returns>
    /// <exception cref="InvalidOperationException">
    /// A mapped type is not one of the app's commands, an option is bad, or a required policy is not registered.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="Commandeer.Cmd.AttachOptions.MaxLineLength"/> is out of range.
    /// </exception>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // locked first: a later MapAttach or Require throws instead of reaching the running map (F23)
        setup.Seal();
        setup.Check(commands);
        await policies.CheckAsync(services);
        _started = lifetime.ApplicationStarted.Register(Listen);
    }

    /// <summary>
    /// Stops the pipe: no new client, the open connections closed without a reply, a waiting line dropped, a running
    /// line left to end with its caller (F18); then closes the session once that line has ended. When the host's
    /// shutdown timeout passes first, logs a warning and returns; the line still ends with its caller, and the server
    /// and session finish stopping behind it.
    /// </summary>
    /// <param name="cancellationToken">The host's shutdown timeout: stops waiting for a running line.</param>
    /// <returns>A task that completes when the pipe and its session are stopped, or the shutdown timeout passed.</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        IAsyncDisposable? server;
        CommandSession? session;
        lock (_lock)
        {
            _stopped = true;
            (server, session) = (_server, _session);
            (_server, _session) = (null, null);
        }

        await _started.DisposeAsync();

        if (server is null && session is null)
            return;

        try
        {
            await StopPipeAsync(server, session).WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "The host's shutdown timeout passed while the attach pipe still ran a line: the stop no longer waits for it, the line goes on until it ends.");
        }
    }

    /// <summary>
    /// Runs on <see cref="IHostApplicationLifetime.ApplicationStarted"/>: when the pipe is on
    /// (<see cref="AttachSetup.IsOn"/>), creates the pipe's session and starts the server in front of it, unless the host
    /// is already stopping. A pipe that cannot open is logged as an error, kept as <see cref="ListenFailure"/> and stops
    /// the application.
    /// </summary>
    private void Listen()
    {
        if (!setup.IsOn)
            return;

        Exception? failure = null;
        lock (_lock)
        {
            if (_stopped)
                return;

            var session = sessions.Create([.. services.GetServices<IOutputSink>()], owned: null);

            // a host's lines run on the pool: there is no UI thread to come back to
            var hosted = new HostedSession(session, services, Context: null, commands, RunMode.Embedded,
                (run, _) => run(), session.ExecuteAsync);

            try
            {
                _server = setup.StartAsync(hosted).GetAwaiter().GetResult();
                _session = session;
            }
            catch (Exception ex)
            {
                // nothing ran in it: disposing gives its outputs nothing, not even an exit outcome (D25)
                session.DisposeAsync().AsTask().GetAwaiter().GetResult();
                ListenFailure = ExceptionDispatchInfo.Capture(ex);
                failure = ex;
            }
        }

        if (failure is null)
            return;

        // ApplicationStarted's callbacks only log what they throw: stop the host instead of running on without a pipe
        _logger.LogError(failure, "The attach pipe could not listen, so the host stops: {Message}", failure.Message);
        lifetime.StopApplication();
    }

    /// <summary>
    /// Stops the server first, as a console's session stops its hooks, then disposes the session once its running line
    /// has ended (without an exit outcome, D25).
    /// </summary>
    /// <param name="server">The started server; none when null.</param>
    /// <param name="session">The pipe's session; none when null.</param>
    /// <returns>A task that completes when both are stopped.</returns>
    private static async Task StopPipeAsync(IAsyncDisposable? server, CommandSession? session)
    {
        if (server is not null)
            await server.DisposeAsync();
        if (session is not null)
            await session.DisposeAsync();
    }
}
