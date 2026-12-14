using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Commandeer.Console;
using Commandeer.Console.Core;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The server behind an app's attach pipe (design 6.10, D30-D32). Each client gets its own connection; each request
/// on it is one JSON line <c>{"line":"..."}</c> and gets one line of the JSON standard (<see cref="JsonFormatter"/>)
/// back. A mapped line runs through the host's own session, on the <see cref="SynchronizationContext"/> captured when
/// it was built, so the app's outputs see it and lines run one at a time; anything not mapped is refused like an
/// unknown command without reaching the session. <c>Exit()</c> ends that client's connection only. Every request is
/// audited (<see cref="AttachAudit"/>). Disposing stops the server: no new client, open connections closed.
/// </summary>
internal sealed class AttachServer : IAsyncDisposable
{
    /// <summary>The message of a request that is not one JSON object with a string <c>line</c>.</summary>
    internal const string MalformedMessage = "The request must be one JSON line of the form {\"line\":\"...\"}.";

    /// <summary>The message of a request whose <c>line</c> is empty or only white space.</summary>
    internal const string EmptyLineMessage = "The request's line is empty.";

    // a client such as Windows PowerShell 5's StreamWriter starts the connection with one
    private const char ByteOrderMark = '\uFEFF';

    // how long stopping waits for connections that are still running a line
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(5);

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly AttachListener _listener;
    private readonly HostedSession _hosted;
    private readonly AttachMap _map;
    private readonly AttachAudit _audit;
    private readonly JsonFormatter _json = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<Stream, Task> _connections = new();
    private Task _accepting = Task.CompletedTask;
    private int _stopped;

    /// <summary>Creates the server; nothing is accepted until <see cref="Start"/>.</summary>
    /// <param name="listener">The open pipe, owned by the server from now on.</param>
    /// <param name="hosted">The host's session and where its lines run.</param>
    /// <param name="map">What may be reached.</param>
    /// <param name="audit">Where each request is audited.</param>
    public AttachServer(AttachListener listener, HostedSession hosted, AttachMap map, AttachAudit audit)
    {
        _listener = listener;
        _hosted = hosted;
        _map = map;
        _audit = audit;
    }

    /// <summary>Starts accepting clients in the background.</summary>
    public void Start() => _accepting = Task.Run(() => AcceptAsync(_stopping.Token));

    /// <summary>
    /// Stops the server: no new client is accepted, the connections are closed (a line that is running finishes or is
    /// cancelled), and the pipe is closed, its socket file removed. Safe to call more than once.
    /// </summary>
    /// <returns>A task that completes when the pipe is closed.</returns>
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

        await Task.WhenAny(Task.WhenAll(_connections.Values), Task.Delay(StopWait));
    }

    private async Task AcceptAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            Stream stream;
            try
            {
                stream = await _listener.AcceptAsync(stopping);
            }
            catch (IOException) when (!stopping.IsCancellationRequested)
            {
                // a client that broke off while connecting; the listener has a fresh instance for the next one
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

    // one client: requests in, one reply each, until it leaves, sends Exit(), sends a bad request or the server stops
    private async Task ServeAsync(Stream stream, CancellationToken stopping)
    {
        try
        {
            using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            await using var writer = new StreamWriter(stream, Utf8, leaveOpen: true) { NewLine = "\n", AutoFlush = true };

            var first = true;
            while (!stopping.IsCancellationRequested)
            {
                var request = await reader.ReadLineAsync(stopping);
                if (request is null)
                    return;

                // only the connection's first request may start with a UTF-8 BOM (D31)
                if (first && request.Length > 0 && request[0] == ByteOrderMark)
                    request = request[1..];
                first = false;

                if (!await AnswerAsync(request, writer, stopping))
                    return;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // the server stopped or the client left
        }
        catch (InvalidOperationException) when (_hosted.Session.IsClosed)
        {
            // the session closed while the line waited for its turn
        }
        finally
        {
            _connections.TryRemove(stream, out _);
            await stream.DisposeAsync();
        }
    }

    // answers one request, audit first; false when the connection ends with it
    private async Task<bool> AnswerAsync(string request, StreamWriter writer, CancellationToken stopping)
    {
        var started = Stopwatch.GetTimestamp();

        if (ReadLine(request) is not { } line)
        {
            var refused = new SessionOutcome(request, OutcomeKind.ParseError, null, Result.Failure<object>(Error.Validation(MalformedMessage)));
            _audit.Write(request, null, AttachOutcome.Refused, Stopwatch.GetElapsedTime(started));
            await writer.WriteLineAsync(_json.Format(refused));
            return false;
        }

        // an empty line is no request: refused, without reaching the session; the client spoke the protocol, so it stays
        if (string.IsNullOrWhiteSpace(line))
        {
            var empty = new SessionOutcome(line, OutcomeKind.ParseError, null, Result.Failure<object>(Error.Validation(EmptyLineMessage)));
            _audit.Write(line, null, AttachOutcome.Refused, Stopwatch.GetElapsedTime(started));
            await writer.WriteLineAsync(_json.Format(empty));
            return true;
        }

        // parsed against the mapped commands only: anything else is unknown here and never reaches the session (D32)
        var parsed = _map.Commands.Parse(line);

        if (parsed.IsFailure && parsed.Error.Code == ConsoleCommands.UnknownCommandCode)
        {
            var unmapped = new SessionOutcome(line, OutcomeKind.ParseError, null, Result.Failure<object>(parsed.Error));
            _audit.Write(line, null, AttachOutcome.Unmapped, Stopwatch.GetElapsedTime(started));
            await writer.WriteLineAsync(_json.Format(unmapped));
            return true;
        }

        // a remote Exit() ends this client only: no reply, the session stays open (D29, D31)
        if (parsed.IsSuccess && parsed.Value is ExitCommand)
        {
            _audit.Write(line, typeof(ExitCommand), AttachOutcome.Succeeded, Stopwatch.GetElapsedTime(started));
            return false;
        }

        // the host runs it between its own lines' outputs and prompts; stopping the server cancels the wait for that
        var outcome = await _hosted.RunElsewhere(() => RunOnHostAsync(() => _hosted.Session.ExecuteAsync(line, stopping)), stopping);

        // the app's outputs saw the whole list; the client sees only what it can reach (D31)
        var reply = outcome.Kind == OutcomeKind.Help
            ? outcome with { Result = Result.Success<object>(_map.Help) }
            : outcome;

        // audited before the reply, so a client that has its reply finds the event written
        _audit.Write(line, outcome.Request?.GetType(),
            outcome.Result.IsSuccess ? AttachOutcome.Succeeded : AttachOutcome.Failed, Stopwatch.GetElapsedTime(started));
        await writer.WriteLineAsync(Format(reply));
        return true;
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
            catch (Exception ex)
            {
                // handed back to the connection, which ends on it
                done.SetException(ex);
            }
        }, null);

        return done.Task;
    }

    // the request's "line", or null when it is not one JSON object with a string "line"
    private static string? ReadLine(string request)
    {
        try
        {
            using var json = JsonDocument.Parse(request);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("line", out var line)
                && line.ValueKind == JsonValueKind.String
                    ? line.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
