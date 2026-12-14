using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Commandeer.Console.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commandeer.Asp;

/// <summary>
/// The attach pipe of a generic host, registered by <see cref="AttachServiceCollectionExtensions.AddAttach"/> (design
/// 6.11, D35): <see cref="StartAsync"/> checks the mapping and waits for
/// <see cref="IHostApplicationLifetime.ApplicationStarted"/>, then a session of its own starts with the container's
/// <see cref="IOutputSink"/> services and the <see cref="AttachSetup"/> starts its <see cref="AttachServer"/> in
/// front of it, so no line is taken before every hosted service has started. <see cref="StopAsync"/> stops the server
/// as a console's session does when it closes (F18), then the session.
/// </summary>
/// <param name="setup">What the app declared: options and mappings.</param>
/// <param name="commands">The app's commands, the built-in ones included.</param>
/// <param name="sessions">Creates the pipe's session over the host's container.</param>
/// <param name="services">The host's root services: the outputs, and the logger factory of the audit.</param>
/// <param name="lifetime">The host's lifetime, whose <c>ApplicationStarted</c> starts the pipe.</param>
internal sealed class AttachHostedService(
    AttachSetup setup,
    ConsoleCommands commands,
    CommandSessionFactory sessions,
    IServiceProvider services,
    IHostApplicationLifetime lifetime) : IHostedService
{
    private readonly object _lock = new();
    private CancellationTokenRegistration _started;
    private CommandSession? _session;
    private IAsyncDisposable? _server;
    private bool _stopped;

    /// <summary>
    /// Checks the mapping against the app's commands and the options, then registers the start of the pipe on
    /// <see cref="IHostApplicationLifetime.ApplicationStarted"/>.
    /// </summary>
    /// <param name="cancellationToken">Not used: nothing waits here.</param>
    /// <returns>A completed task.</returns>
    /// <exception cref="InvalidOperationException">
    /// A mapped type is not one of the app's commands, or an option is bad.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="Commandeer.Cmd.AttachOptions.MaxLineLength"/> is out of range.
    /// </exception>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        setup.Check(commands);
        _started = lifetime.ApplicationStarted.Register(Listen);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops the pipe: no new client, the open connections closed without a reply, a waiting line dropped, a running
    /// line left to end with its caller (F18); then closes the session once that line has ended.
    /// </summary>
    /// <param name="cancellationToken">The host's shutdown timeout: stops waiting for a running line.</param>
    /// <returns>A task that completes when the pipe and its session are stopped.</returns>
    /// <exception cref="OperationCanceledException">The shutdown timeout passed while a line still ran.</exception>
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

        if (server is not null)
            await server.DisposeAsync();
        if (session is not null)
            await session.DisposeAsync().AsTask().WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Runs on <see cref="IHostApplicationLifetime.ApplicationStarted"/>: creates the pipe's session and starts the
    /// server in front of it, unless the host is already stopping.
    /// </summary>
    /// <exception cref="IOException">The pipe or socket exists already or cannot be created.</exception>
    private void Listen()
    {
        lock (_lock)
        {
            if (_stopped)
                return;

            var session = sessions.Create([.. services.GetServices<IOutputSink>()], owned: null);
            _session = session;

            // a host's lines run on the pool: there is no UI thread to come back to
            var hosted = new HostedSession(session, services, Context: null, commands, RunMode.Embedded,
                (run, _) => run(), session.ExecuteAsync);

            _server = setup.StartAsync(hosted).GetAwaiter().GetResult();
        }
    }
}
