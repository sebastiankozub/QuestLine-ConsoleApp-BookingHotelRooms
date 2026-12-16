using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Core;

/// <summary>
/// The <see cref="ICommandSession"/> used by <see cref="CommandeerApp"/>: parses lines with
/// <see cref="ConsoleCommands"/>, answers <see cref="HelpCommand"/> and <see cref="ExitCommand"/>, and sends the
/// rest through <see cref="IDispatcher"/>. Every outcome but a blank line goes to each <see cref="IOutputSink"/>, in order.
/// </summary>
/// <param name="commands">Parses lines into requests; must include the built-in commands.</param>
/// <param name="dispatcher">Sends every request other than Help and Exit.</param>
/// <param name="sinks">Where outcomes go, in this order; none when null.</param>
/// <param name="owned">Disposed with the session, such as the service provider built for it; none when null.</param>
internal sealed class CommandSession(
    ConsoleCommands commands, IDispatcher dispatcher, IReadOnlyList<IOutputSink>? sinks = null, IAsyncDisposable? owned = null)
    : ICommandSession
{
    private static readonly Result<object> Done = Result.Success<object>(Unit.Value);

    private readonly IReadOnlyList<IOutputSink> _sinks = sinks ?? [];

    // one line at a time (design 6.1): a second ExecuteAsync, CloseAsync or DisposeAsync waits for the running line
    private readonly SemaphoreSlim _gate = new(1, 1);

    // what hooks started with the session (the attach pipe), stopped once when it closes or is disposed
    private readonly List<IAsyncDisposable> _stoppers = [];

    /// <inheritdoc />
    public IReadOnlyList<CommandInfo> Commands { get; } =
        commands.All.OrderBy(c => c.Name is "Help" ? 1 : c.Name is "Exit" ? 2 : 0).ToList().AsReadOnly();

    // volatile: DisposeAsync may close the session from another thread while a UI thread checks IsClosed
    private volatile bool _closed;

    /// <inheritdoc />
    public bool IsClosed
    {
        get => _closed;
        private set => _closed = value;
    }

    /// <inheritdoc />
    public Task<SessionOutcome> ExecuteAsync(string line, CancellationToken cancellationToken = default) =>
        ExecuteAsync(line, start: null, CancellationToken.None, cancellationToken);

    /// <summary>
    /// Runs <paramref name="line"/> as <see cref="ExecuteAsync(string, CancellationToken)"/> does, for a server in front
    /// of the session whose line may wait only so long for its turn, such as the attach pipe's (design D31, D34):
    /// <paramref name="wait"/> bounds only the wait for the running line, and once the turn is the line's,
    /// <paramref name="start"/> decides whether it still runs. A line it refuses lets the turn go and ends as cancelled,
    /// without running or reaching a sink; a line that runs is never cut off by <paramref name="wait"/>.
    /// </summary>
    /// <param name="line">One command line.</param>
    /// <param name="start">Called once the turn is the line's: false drops it; null always runs it.</param>
    /// <param name="wait">Cancels the wait for the turn, for example when the line's time to start is over.</param>
    /// <param name="cancellationToken">
    /// Cancels the wait and the running line, as for <see cref="ExecuteAsync(string, CancellationToken)"/>.
    /// </param>
    /// <returns>The line's outcome.</returns>
    /// <exception cref="OperationCanceledException">
    /// A token was cancelled while the line waited, or <paramref name="start"/> refused it.
    /// </exception>
    /// <exception cref="InvalidOperationException">The session is closed.</exception>
    internal async Task<SessionOutcome> ExecuteAsync(
        string line, Func<bool>? start, CancellationToken wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        ThrowIfClosed();

        // a blank line sends nothing and reaches no sink: no turn to wait for, nothing to cancel
        if (string.IsNullOrWhiteSpace(line))
        {
            if (start is not null && !start())
                throw new OperationCanceledException(wait);
            return new SessionOutcome(line, OutcomeKind.Blank, null, Done);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // No ConfigureAwait(false) here either: after the wait the line and its sinks go on on the caller's context.
        if (wait.CanBeCanceled)
        {
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(wait, cancellationToken);
            await _gate.WaitAsync(waiting.Token);
        }
        else
        {
            await _gate.WaitAsync(cancellationToken);
        }

        SessionOutcome outcome;
        try
        {
            // SemaphoreSlim removes a cancelled waiter on the thread pool, so a Release() in between can still hand it
            // the gate: a line whose token was cancelled while it waited goes without running
            wait.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();

            // a line that waited may find the session closed by the one before it
            ThrowIfClosed();

            // its time to start may be over by now: it goes without running
            if (start is not null && !start())
                throw new OperationCanceledException(wait);

            outcome = await RunAsync(line, cancellationToken);
            await DeliverAsync(outcome, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }

        // Exit() closed the session: what the hooks started stops, outside the gate, so lines waiting for it are let go
        if (outcome.Kind == OutcomeKind.Exit)
            await StopAsync();

        return outcome;
    }

    /// <inheritdoc />
    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (IsClosed)
            return;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (IsClosed)
                return;

            IsClosed = true;
            await DeliverAsync(new SessionOutcome(string.Empty, OutcomeKind.Exit, null, Done), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }

        await StopAsync();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // closed at once, so lines still waiting are refused; the running one finishes before the services go
        IsClosed = true;

        await _gate.WaitAsync();
        _gate.Release();

        await StopAsync();

        var disposing = owned;
        owned = null;

        if (disposing is not null)
            await disposing.DisposeAsync();
    }

    /// <summary>
    /// Stops <paramref name="stopper"/> when the session closes (<c>Exit()</c>, <see cref="CloseAsync"/>) or is
    /// disposed, before the services it owns go: what a session hook started, such as the attach pipe.
    /// </summary>
    /// <param name="stopper">Disposed once, in the reverse order of the calls.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stopper"/> is null.</exception>
    internal void StopWith(IAsyncDisposable stopper)
    {
        ArgumentNullException.ThrowIfNull(stopper);
        lock (_stoppers)
            _stoppers.Add(stopper);
    }

    // every stopper once, whichever of Exit(), CloseAsync and DisposeAsync comes first
    private async Task StopAsync()
    {
        IAsyncDisposable[] stopping;
        lock (_stoppers)
        {
            stopping = [.. _stoppers];
            _stoppers.Clear();
        }

        for (var i = stopping.Length - 1; i >= 0; i--)
            await stopping[i].DisposeAsync();
    }

    private void ThrowIfClosed()
    {
        if (IsClosed)
            throw new InvalidOperationException("The session is closed: Exit() was executed, the input ended or the session was disposed.");
    }

    private async Task<SessionOutcome> RunAsync(string line, CancellationToken cancellationToken)
    {
        var parsed = commands.Parse(line);

        if (parsed.IsFailure)
            return new SessionOutcome(line, OutcomeKind.ParseError, null, Result.Failure<object>(parsed.Error));

        var request = parsed.Value;

        switch (request)
        {
            case HelpCommand:
                return new SessionOutcome(line, OutcomeKind.Help, request, Result.Success<object>(Commands));

            case ExitCommand:
                IsClosed = true;
                return new SessionOutcome(line, OutcomeKind.Exit, request, Done);
        }

        Result<object> result;
        try
        {
            result = await dispatcher.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // The dispatcher's exception behaviour already turns faults into failures; this guards an IDispatcher
            // without it: the outer message. A handler's own timeout is a fault; the caller's cancellation is not.
            result = Result.Failure<object>(Error.Unexpected(ex.Message));
        }
        catch (OperationCanceledException)
        {
            // an IDispatcher without the exception behaviour let the caller's own cancellation through while the line
            // ran: it is still the line's outcome, re-worded below, so every sink gets it like any other
            result = Result.Failure<object>(Error.Cancelled(string.Empty));
        }

        // the caller's own cancellation names the command as the user typed it, not its request type (D37); a handler's
        // own Cancelled failure keeps its message
        if (result is { IsFailure: true, Error.Code: Error.CancelledCode } && cancellationToken.IsCancellationRequested)
            result = Result.Failure<object>(Error.Cancelled($"{NameOf(request)} was cancelled."));

        return new SessionOutcome(line, OutcomeKind.Result, request, result);
    }

    /// <summary>
    /// The command name the parser knows for the request's type; the type's name for a request it does not know.
    /// </summary>
    private string NameOf(object request)
    {
        var type = request.GetType();
        return commands.Descriptors.FirstOrDefault(d => d.RequestType == type)?.Name ?? type.Name;
    }

    // No ConfigureAwait(false): sinks run on the caller's context (design 6.1, H3).
    // The line has already run, so its outcome reaches every sink and the caller even when the caller cancels now:
    // a sink may stop its own write on the token, but what it throws, cancellation included, stays with it.
    // A sink that throws gets the outcome again as Unexpected, with the same message rule as the dispatcher and no
    // request, since the request may be what it failed on (a JSON output that can't write it); a second throw has
    // nowhere left to go and is dropped. The other sinks and the caller get the original.
    private async Task DeliverAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        foreach (var sink in _sinks)
        {
            try
            {
                await sink.WriteAsync(outcome, cancellationToken);
            }
            catch (Exception ex)
            {
                try
                {
                    await sink.WriteAsync(outcome with { Request = null, Result = Result.Failure<object>(Error.Unexpected(ex.Message)) }, cancellationToken);
                }
                catch (Exception)
                {
                    // nothing else can report it
                }
            }
        }
    }
}
