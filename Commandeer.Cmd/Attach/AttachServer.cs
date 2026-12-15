using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Commandeer.Console;
using Commandeer.Console.Core;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The server behind an app's attach pipe (design 6.10, 6.13, D30-D32, D34). Each client gets its own connection, whose
/// caller is read from the pipe once and released when it ends; each request on it is one JSON line
/// <c>{"line":"..."}</c> within the limits of <see cref="AttachOptions"/> and gets one line of the JSON standard
/// (<see cref="JsonFormatter"/>) back. A line whose type's checks the caller passes when it arrives, within what is
/// left of <see cref="AttachOptions.LineTimeout"/> (<see cref="AttachMap.CheckLineAsync"/>, D36), runs through the host's
/// own session, as that caller (<see cref="ICaller"/>), on the <see cref="SynchronizationContext"/> captured when it
/// was built, so the app's outputs see it and lines run one at a time; an anonymous caller, a caller failing a check
/// and a line whose check did not finish in time get <c>Forbidden</c>, anything not mapped is refused like an unknown
/// command, all without reaching the session. <c>Exit()</c> ends that
/// client's connection only. Every request is audited (<see cref="AttachAudit"/>). Disposing stops the server: no new
/// client, open connections closed.
/// </summary>
internal sealed class AttachServer : IAsyncDisposable
{
    /// <summary>The message of a request that is not one JSON object with a string <c>line</c>.</summary>
    internal const string MalformedMessage = "The request must be one JSON line of the form {\"line\":\"...\"}.";

    /// <summary>The message of a request whose <c>line</c> is empty or only white space.</summary>
    internal const string EmptyLineMessage = "The request's line is empty.";

    /// <summary>The message of a request with a <c>token</c> field, reserved until tokens are supported (R10).</summary>
    internal const string TokenMessage = "Tokens are not supported yet.";

    /// <summary>The message for a caller that could not be identified.</summary>
    internal const string AnonymousMessage = "The caller could not be identified.";

    /// <summary>The message of a line whose check was still running when its line timeout ran out (design D36).</summary>
    internal const string UnfinishedCheckMessage = "The check for {0} did not finish within LineTimeout.";

    /// <summary>How many failures of the listener in a row stop accepting clients.</summary>
    internal const int MaxAcceptFailures = 10;

    // a client such as Windows PowerShell 5's StreamWriter starts the connection with one
    private const char ByteOrderMark = '﻿';

    // the longest wait between two tries of a failing listener
    private static readonly TimeSpan MaxBackOff = TimeSpan.FromSeconds(1);

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly AttachListener _listener;
    private readonly HostedSession _hosted;
    private readonly AttachMap _map;
    private readonly AttachAudit _audit;
    private readonly AttachOptions _options;
    private readonly Func<Stream, ClaimsPrincipal?> _readCaller;
    private readonly TimeSpan _backOff;
    private readonly TimeSpan _stopWait;
    private readonly JsonFormatter _json = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<Stream, Task> _connections = new();
    private Task _accepting = Task.CompletedTask;
    private int _stopped;

    /// <summary>Creates the server; nothing is accepted until <see cref="Start"/>.</summary>
    /// <param name="listener">The open pipe, owned by the server from now on.</param>
    /// <param name="hosted">The host's session and where its lines run.</param>
    /// <param name="map">What may be reached, and with which checks.</param>
    /// <param name="audit">Where each request is audited.</param>
    /// <param name="options">The limits of each connection.</param>
    /// <param name="readCaller">Reads the caller of an accepted connection; null or an exception means anonymous.</param>
    /// <param name="backOff">The first wait after the listener failed twice in a row; it doubles up to a second.</param>
    /// <param name="stopWait">How long <see cref="DisposeAsync"/> waits at most for the connections to end.</param>
    public AttachServer(
        AttachListener listener, HostedSession hosted, AttachMap map, AttachAudit audit, AttachOptions options,
        Func<Stream, ClaimsPrincipal?> readCaller, TimeSpan backOff, TimeSpan stopWait)
    {
        _listener = listener;
        _hosted = hosted;
        _map = map;
        _audit = audit;
        _options = options;
        _readCaller = readCaller;
        _backOff = backOff;
        _stopWait = stopWait;
    }

    /// <summary>Starts accepting clients in the background.</summary>
    public void Start() => _accepting = Task.Run(() => AcceptAsync(_stopping.Token));

    /// <summary>
    /// Stops the server: no new client is accepted, the connections are closed without a reply, and the pipe is closed,
    /// its socket file removed. A line still waiting for its turn is dropped and its caller released at once; a line
    /// already running finishes or is cancelled (its token is the stop's) and keeps its connection's caller until it
    /// ends. Safe to call more than once.
    /// </summary>
    /// <returns>
    /// A task that completes when the pipe is closed and the connections ended, after the stop wait at the latest; a line
    /// still running then goes on, and its caller is released when it ends.
    /// </returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
            return;

        _stopping.Cancel();

        // a client that is waiting for its reply sees the connection closed
        foreach (var stream in _connections.Keys)
            await stream.DisposeAsync();

        try
        {
            // the accept loop ends on any fault of the listener: awaited only to let it finish, never rethrown
            await _accepting.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        finally
        {
            await _listener.DisposeAsync();
        }

        await Task.WhenAny(Task.WhenAll(_connections.Values), Task.Delay(_stopWait));
    }

    private async Task AcceptAsync(CancellationToken stopping)
    {
        var failures = 0;
        while (!stopping.IsCancellationRequested)
        {
            Stream stream;
            try
            {
                stream = await _listener.AcceptAsync(stopping);
                failures = 0;
            }
            catch (IOException) when (!stopping.IsCancellationRequested)
            {
                // a client that broke off while connecting: the listener has a fresh instance for the next one. A fault
                // that stays (a broken socket) would loop without end, so the tries slow down and stop after a few.
                if (++failures >= MaxAcceptFailures)
                    return;

                if (failures > 1 && !await WaitAsync(BackOff(failures), stopping))
                    return;

                continue;
            }
            catch (Exception)
            {
                // stopped (cancelled, disposed) or a fault of the listener, such as a pipe the system refuses to
                // create: no new client is accepted; the open connections and the session go on until it closes
                return;
            }

            // registered before it runs, so a connection that ends at once is still removed
            var registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _connections[stream] = Task.Run(async () =>
            {
                await registered.Task;
                await ServeAsync(stream, stopping);
            }, CancellationToken.None);
            registered.SetResult();
        }
    }

    // 1x, 2x, 4x ... the first back-off from the second failure in a row, never more than a second
    private TimeSpan BackOff(int failures)
    {
        var factor = Math.Pow(2, Math.Min(failures - 2, 20));
        var wait = TimeSpan.FromTicks((long)Math.Min(_backOff.Ticks * factor, MaxBackOff.Ticks));
        return wait;
    }

    // false when the server stopped during the wait
    private static async Task<bool> WaitAsync(TimeSpan wait, CancellationToken stopping)
    {
        try
        {
            await Task.Delay(wait, stopping);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // one client: requests in, one reply each, until it leaves, sends Exit(), breaks a limit, sends a bad request or the
    // server stops
    private async Task ServeAsync(Stream stream, CancellationToken stopping)
    {
        // read once the first bytes are in: Windows lets a pipe server impersonate its client only after a read
        Client? known = null;
        try
        {
            Client Who() => known ??= new Client(ReadCaller(stream));

            var reader = new AttachLineReader(stream, _options.MaxLineLength, _options.LineTimeout, _options.IdleTimeout);
            await using var writer = new StreamWriter(stream, Utf8, leaveOpen: true) { NewLine = "\n", AutoFlush = true };

            var first = true;
            while (!stopping.IsCancellationRequested)
            {
                var read = await reader.ReadAsync(stopping);
                switch (read.Status)
                {
                    case LineReadStatus.End or LineReadStatus.Idle:
                        // the client left, or said nothing for too long: no line, nothing to audit
                        return;

                    case LineReadStatus.TooLong:
                        await RefuseTooLongAsync(Who(), read, writer);
                        return;

                    case LineReadStatus.TimedOut:
                        _audit.Write(Who().Name, read.Text, null, AttachOutcome.TimedOut, Stopwatch.GetElapsedTime(read.Started));
                        return;
                }

                // only the connection's first request may start with a UTF-8 BOM (D31)
                var request = read.Text;
                if (first && request.Length > 0 && request[0] == ByteOrderMark)
                    request = request[1..];
                first = false;

                if (!await AnswerAsync(Who(), request, read.Started, writer, stopping))
                    return;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // the server stopped or the client left
        }
        finally
        {
            _connections.TryRemove(stream, out _);
            await stream.DisposeAsync();

            // the caller's token (a WindowsIdentity) is released with its connection
            Release(known?.Caller);
        }
    }

    /// <summary>
    /// Reads the connection's caller: an authenticated principal, or <see langword="null"/> for an anonymous one. A
    /// principal that is not authenticated is released at once, and a reader that throws counts as anonymous.
    /// </summary>
    /// <param name="stream">The connection, after its first bytes were read.</param>
    /// <returns>The authenticated caller, or <see langword="null"/>.</returns>
    private ClaimsPrincipal? ReadCaller(Stream stream)
    {
        try
        {
            var caller = _readCaller(stream);
            if (caller is { Identity.IsAuthenticated: true })
                return caller;

            Release(caller);
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Disposes what a caller holds, such as the <see cref="System.Security.Principal.WindowsIdentity"/> behind a
    /// <see cref="System.Security.Principal.WindowsPrincipal"/>.
    /// </summary>
    /// <param name="caller">The caller, or <see langword="null"/> for an anonymous one (nothing to release).</param>
    private static void Release(ClaimsPrincipal? caller)
    {
        if (caller is null)
            return;

        foreach (var identity in caller.Identities)
            (identity as IDisposable)?.Dispose();
    }

    private async Task RefuseTooLongAsync(Client client, LineRead read, StreamWriter writer)
    {
        var message = $"The request is longer than {_options.MaxLineLength} bytes.";
        var refused = new SessionOutcome(read.Text, OutcomeKind.ParseError, null, Result.Failure<object>(Error.Validation(message)));
        _audit.Write(client.Name, read.Text, null, AttachOutcome.TooLong, Stopwatch.GetElapsedTime(read.Started));
        await writer.WriteLineAsync(_json.Format(refused));
    }

    // answers one request, audit first; false when the connection ends with it
    private async Task<bool> AnswerAsync(Client client, string request, long started, StreamWriter writer, CancellationToken stopping)
    {
        var (line, token) = ReadRequest(request);

        if (line is null)
            return await RefuseAsync(client, request, started, writer, OutcomeKind.ParseError, Error.Validation(MalformedMessage),
                AttachOutcome.Refused, keepOpen: false);

        // a token is a protocol the server does not speak yet (R10): nothing of the request runs
        if (token)
            return await RefuseAsync(client, line, started, writer, OutcomeKind.ParseError, Error.Validation(TokenMessage),
                AttachOutcome.Refused, keepOpen: false);

        // an empty line is no request: refused, without reaching the session; the client spoke the protocol, so it stays
        if (string.IsNullOrWhiteSpace(line))
            return await RefuseAsync(client, line, started, writer, OutcomeKind.ParseError, Error.Validation(EmptyLineMessage),
                AttachOutcome.Refused, keepOpen: true);

        // nobody is named: nothing runs, not even Help() (D32)
        if (client.Caller is null)
            return await RefuseAsync(client, line, started, writer, OutcomeKind.Result, Error.Forbidden(AnonymousMessage),
                AttachOutcome.Anonymous, keepOpen: true);

        // parsed against what is mapped; anything else never reaches the session (D32)
        var parsed = _map.Commands.Parse(line);

        if (parsed.IsFailure && parsed.Error.Code == ConsoleCommands.UnknownCommandCode)
        {
            // unknown, with "did you mean" only among what this caller passes now
            var listing = await ListAsync(client.Caller, stopping);
            if (listing is null)
            {
                // the server stopped while the listing waited: no reply, and the line never ran (F18)
                _audit.Write(client.Name, line, null, AttachOutcome.Refused, Stopwatch.GetElapsedTime(started));
                return false;
            }

            var own = listing.Value.Commands.Parse(line);
            return await RefuseAsync(client, line, started, writer, OutcomeKind.ParseError, own.IsFailure ? own.Error : parsed.Error,
                AttachOutcome.Unmapped, keepOpen: true);
        }

        // the checks of this line's type only, run for each line (D34): mapped, but not for this caller, is refused by name
        var type = parsed.IsSuccess ? parsed.Value.GetType() : _map.TypeOf(line);
        if (type is not null)
        {
            LineCheck check;
            try
            {
                // within the line's timeout, from its first byte; what is left bounds the wait for its turn (D36)
                check = await _map.CheckLineAsync(type, client.Caller, _options.LineTimeout - Stopwatch.GetElapsedTime(started),
                    stopping);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                // the server stopped while the check ran: no reply, and the line never ran (F18, F23)
                _audit.Write(client.Name, line, null, AttachOutcome.Refused, Stopwatch.GetElapsedTime(started));
                return false;
            }

            if (check != LineCheck.Passed)
            {
                var message = check == LineCheck.Unfinished
                    ? string.Format(UnfinishedCheckMessage, _map.NameOf(type))
                    : $"{_map.NameOf(type)} is not allowed for {client.Name}.";
                return await RefuseAsync(client, line, started, writer, OutcomeKind.Result, Error.Forbidden(message),
                    AttachOutcome.Refused, keepOpen: true, type);
            }
        }

        // a remote Exit() ends this client only: no reply, the session stays open (D29, D31)
        if (parsed.IsSuccess && parsed.Value is ExitCommand)
        {
            _audit.Write(client.Name, line, typeof(ExitCommand), AttachOutcome.Succeeded, Stopwatch.GetElapsedTime(started));
            return false;
        }

        return await RunAsync(client, line, type, started, writer, stopping);
    }

    // runs a line the caller may run through the host's session; false when the connection ends with it. A line that
    // started keeps the connection, and so its caller, until it ends, also when the server stops (D34, F18).
    private async Task<bool> RunAsync(
        Client client, string line, Type? type, long started, StreamWriter writer, CancellationToken stopping)
    {
        var turn = new Turn();
        var remote = new Caller(client.Caller!, IsRemote: true);

        // the line timeout runs from the first byte until the line starts: a line waiting behind a slow typed command, a
        // blocked UI thread or a line still running in the session (an embedded host's own, a form's async handler) is
        // dropped; a line that runs is never cut off (D31, D34)
        var left = _options.LineTimeout - Stopwatch.GetElapsedTime(started);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        waiting.CancelAfter(left > TimeSpan.Zero ? left : TimeSpan.Zero);

        // the caller is set inside this async method, so it holds for the line's handlers and ends with it; the session
        // asks the turn once the line's turn has come, so a line whose time ran out meanwhile is dropped there
        async Task<SessionOutcome> Run()
        {
            Caller.Current = remote;
            return await _hosted.ExecuteInTurn(line, turn.TryStart, waiting.Token, stopping);
        }

        SessionOutcome outcome;
        try
        {

            // the host runs it between its own lines' outputs and prompts
            var running = _hosted.RunElsewhere(() => RunOnHostAsync(Run), waiting.Token);
            SessionOutcome? done = null;
            try
            {
                done = await running.WaitAsync(waiting.Token);
            }
            catch (OperationCanceledException)
            {
                // the time to start is over or the server stops: a line that has not started is dropped (timed out, or
                // refused at stop) and its connection, with its caller, is let go at once
                if (turn.TryDrop())
                {
                    var dropped = stopping.IsCancellationRequested ? AttachOutcome.Refused : AttachOutcome.TimedOut;
                    _audit.Write(client.Name, line, null, dropped, Stopwatch.GetElapsedTime(started));
                    return false;
                }
            }

            // it started first: it runs to its end, also when the server stops meanwhile, so the caller is released
            // only after it (the stop does not wait for it longer than its stop wait)
            outcome = done ?? await running;
        }
        catch (Exception)
        {
            // the line ended without an outcome: dropped while it waited for its turn (the session closed, the server
            // stopped), or, once it started, cancelled by the stop or faulted while it ran. No reply, but the attempt is
            // audited (R8): refused when it never ran, failed when it ran.
            turn.TryDrop();
            var ran = turn.Started;
            _audit.Write(client.Name, line, ran ? type : null, ran ? AttachOutcome.Failed : AttachOutcome.Refused,
                Stopwatch.GetElapsedTime(started));
            return false;
        }

        // the session closed or the server stopped while the line ran: the connection goes with it, without a reply
        if (_hosted.Session.IsClosed || stopping.IsCancellationRequested)
        {
            _audit.Write(client.Name, line, outcome.Request?.GetType() ?? type, AttachOutcome.Failed,
                Stopwatch.GetElapsedTime(started));
            return false;
        }

        // the app's outputs saw the whole list; the client sees only what it can reach (D31)
        var reply = outcome;
        if (outcome.Kind == OutcomeKind.Help)
        {
            var listing = await ListAsync(client.Caller!, stopping);
            if (listing is null)
            {
                // the server stopped while the listing waited: as for a line the stop ended, no reply (F18)
                _audit.Write(client.Name, line, outcome.Request?.GetType() ?? type, AttachOutcome.Failed,
                    Stopwatch.GetElapsedTime(started));
                return false;
            }

            reply = outcome with { Result = Result.Success<object>(listing.Value.Help) };
        }

        // audited before the reply, so a client that has its reply finds the event written
        _audit.Write(client.Name, line, outcome.Request?.GetType(),
            outcome.Result.IsSuccess ? AttachOutcome.Succeeded : AttachOutcome.Failed, Stopwatch.GetElapsedTime(started));
        await writer.WriteLineAsync(Format(reply));
        return true;
    }

    /// <summary>
    /// What <paramref name="caller"/> may run now, for a remote <c>Help()</c> and an unknown line's "did you mean"
    /// (<see cref="AttachMap.ForAsync"/>): the checks are waited for at most <see cref="AttachOptions.LineTimeout"/>,
    /// counted from now, and a check still running then leaves its request out (F23).
    /// </summary>
    /// <param name="caller">The connection's caller.</param>
    /// <param name="stopping">The server's stop.</param>
    /// <returns>A task that completes with the listing, or null when the server stopped while it waited.</returns>
    private async Task<(ConsoleCommands Commands, IReadOnlyList<CommandInfo> Help)?> ListAsync(
        ClaimsPrincipal caller, CancellationToken stopping)
    {
        try
        {
            return await _map.ForAsync(caller, _options.LineTimeout, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return null;
        }
    }

    // a refusal: audited first, then answered; false when the connection ends with it
    private async Task<bool> RefuseAsync(
        Client client, string line, long started, StreamWriter writer, OutcomeKind kind, Error error, AttachOutcome outcome,
        bool keepOpen, Type? requestType = null)
    {
        var refused = new SessionOutcome(line, kind, null, Result.Failure<object>(error));
        _audit.Write(client.Name, line, requestType, outcome, Stopwatch.GetElapsedTime(started));
        await writer.WriteLineAsync(_json.Format(refused));
        return keepOpen;
    }

    // as the session does for an output that cannot write an outcome: Unexpected, without the request
    private string Format(SessionOutcome outcome)
    {
        try
        {
            return _json.Format(outcome);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return _json.Format(outcome with { Request = null, Result = Result.Failure<object>(Error.Unexpected(ex.Message)) });
        }
    }

    // the line and its outputs run where the host runs its own lines: the captured context (a form's UI thread), if any (D30)
    private Task<SessionOutcome> RunOnHostAsync(Func<Task<SessionOutcome>> run)
    {
        var context = _hosted.Context;
        if (context is null)
            return run();

        var done = new TaskCompletionSource<SessionOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(async _ =>
        {
            try
            {
                done.SetResult(await run());
            }
            catch (OperationCanceledException ex)
            {
                done.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                // handed back to the connection, which ends on it
                done.SetException(ex);
            }
        }, null);

        return done.Task;
    }

    // the request's "line" (null when it is not one JSON object with a string "line") and whether it carries a "token"
    private static (string? Line, bool Token) ReadRequest(string request)
    {
        try
        {
            using var json = JsonDocument.Parse(request);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("line", out var line)
                || line.ValueKind != JsonValueKind.String)
                return (null, false);

            return (line.GetString(), root.TryGetProperty("token", out _));
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }

    /// <summary>
    /// One connection's caller, read once from the pipe with its first request. What it may run is not kept: the checks
    /// run for each line (<see cref="AttachMap.CheckLineAsync"/>, design D34).
    /// </summary>
    private sealed class Client
    {
        /// <summary>Keeps <paramref name="caller"/> and its name.</summary>
        /// <param name="caller">The caller; null when anonymous.</param>
        public Client(ClaimsPrincipal? caller)
        {
            Caller = caller;
            Name = caller?.Identity?.Name;
        }

        /// <summary>The caller; null when anonymous.</summary>
        public ClaimsPrincipal? Caller { get; }

        /// <summary>The caller's name, as the audit and the refusals give it; null when anonymous.</summary>
        public string? Name { get; }
    }

    /// <summary>Whether a line started running or was dropped while it waited for its turn; the first to decide wins.</summary>
    private sealed class Turn
    {
        private const int Waiting = 0;
        private const int Running = 1;
        private const int Dropped = 2;

        private int _state;

        /// <summary>True once the line started running; it then runs to its end.</summary>
        public bool Started => Volatile.Read(ref _state) == Running;

        /// <summary>Starts the line, called by the session once the line's turn has come.</summary>
        /// <returns>True when it may run; false when the server dropped it first.</returns>
        public bool TryStart() => Interlocked.CompareExchange(ref _state, Running, Waiting) == Waiting;

        /// <summary>Drops the line, called by the server when its time to start is over or the server stops.</summary>
        /// <returns>True when it never ran and never will; false when it started first.</returns>
        public bool TryDrop() => Interlocked.CompareExchange(ref _state, Dropped, Waiting) == Waiting;
    }
}
