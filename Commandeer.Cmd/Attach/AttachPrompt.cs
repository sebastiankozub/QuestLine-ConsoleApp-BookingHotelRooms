namespace Commandeer.Cmd.Attach;

/// <summary>
/// The prompt of <c>-r</c> alone (R3, design D26, D31): writes <c>&lt;app&gt;[&lt;pid&gt;]&gt; </c>, reads a line,
/// sends it to the running instance over one <see cref="AttachConnection"/> and writes the reply, one JSON line, until
/// <c>Exit()</c> (also <c>exit</c>, in any case, sent as <c>Exit()</c>) or the end of input. A blank line is not sent. A
/// failed line does not end it. The instance is picked as for lines (<see cref="AttachClient.OpenAsync"/>).
/// </summary>
/// <remarks>
/// While it waits for input, a read of the connection stays pending, so the prompt learns that the running app closed
/// an idle connection (its <c>IdleTimeout</c>, R8) and reconnects to the same pid quietly before the next line; an exit
/// line then ends the prompt with 0 at once, with no reconnect and no message, also when the close is still in flight
/// and only the write of the line fails (F13). When that reconnect fails, or the connection closes after a line was
/// sent, it writes <see cref="AttachClient.ClosedMessage"/> and exits with 70. The wait for each line's reply is
/// bounded by <see cref="ClientArguments.ReplyTimeout"/> (<c>--timeout</c>, D34): when it expires the prompt writes
/// <see cref="AttachClient.TimeoutMessage"/>, closes the connection and exits with 70. The wait for input between
/// lines is not bounded.
/// </remarks>
internal static class AttachPrompt
{
    /// <summary>The line an exit line is sent as: the server ends the connection on <c>Exit()</c> (D31).</summary>
    private const string ExitLine = "Exit()";

    /// <summary>
    /// For tests (F22): called with each read of the next reply as the prompt's link starts it, in the async flow that
    /// set it (and no other), so a test can wait for an idle close to reach the prompt's pending read instead of
    /// sleeping. Null, as in every app, calls nothing.
    /// </summary>
    internal static readonly AsyncLocal<Action<Task<string?>>?> ReadStarted = new();

    /// <summary>Runs the prompt and returns the exit code.</summary>
    /// <param name="arguments">The client's switches, without misuse, with <see cref="ClientArguments.IsPrompt"/>.</param>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>) the instance is found by.</param>
    /// <param name="appAccount">The app account trusted besides the user (R11); none when null.</param>
    /// <param name="input">Where the lines are read from (stdin, or the parent console's input).</param>
    /// <param name="output">Where the prompt and each reply go (stdout).</param>
    /// <param name="error">Where the client's own messages go (stderr).</param>
    /// <param name="cancellationToken">Cancels the connection, the read of input and the wait for a reply.</param>
    /// <returns>
    /// 0 after <c>Exit()</c> (also after an idle close) or the end of input, whatever the lines did; 70 when no instance
    /// listens or it is busy, or the connection is lost or a reply does not come within
    /// <see cref="ClientArguments.ReplyTimeout"/>; 64 when several instances listen and no <c>--pid</c> chooses one. No
    /// instance, busy and several come before any prompt.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled (Ctrl+C), also while the prompt waited for input or a reply; the
    /// caller turns it into <see cref="ExitCodes.Interrupted"/>.
    /// </exception>
    public static async Task<int> RunAsync(
        ClientArguments arguments, string appName, AttachAccount? appAccount, TextReader input, TextWriter output,
        TextWriter error, CancellationToken cancellationToken = default)
    {
        var (connection, instance, code) =
            await AttachClient.OpenAsync(arguments, appName, appAccount, error, cancellationToken);
        if (connection is null)
            return code;

        var prompt = $"{appName}[{instance!.ProcessId}]> ";
        var link = new Link(connection, cancellationToken);

        try
        {
            while (true)
            {
                await output.WriteAsync(prompt);
                await output.FlushAsync();

                // a console read does not watch the token once it started: Ctrl+C stops the wait instead
                var line = await input.ReadLineAsync(cancellationToken).AsTask().WaitAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (line is null)
                    return ExitCodes.Success;

                // a blank line is no request (the pipe would refuse it): the prompt again
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                // exit, in any spelling IsExit knows, goes as the Exit() the server ends the connection on
                var exit = AttachClient.IsExit(line);
                if (exit)
                    line = ExitLine;

                // the app closed the connection while the prompt waited, or closed it as the line was written (an idle
                // close still in flight): an exit line has nothing left to end, so 0 at once, with no reconnect (F13)
                if (link.ClosedWhileIdle || !await link.Connection.WriteAsync(line, cancellationToken))
                {
                    if (exit)
                        return ExitCodes.Success;

                    var reopened = await ReconnectAsync(link, instance, appAccount, cancellationToken);
                    if (reopened is null || !await reopened.Connection.WriteAsync(line, cancellationToken))
                    {
                        if (reopened is not null)
                            link = reopened;
                        return await AttachClient.FailAsync(error, AttachClient.ClosedMessage, ExitCodes.Unexpected);
                    }

                    link = reopened;
                }

                string? reply;
                try
                {
                    reply = await link.ReplyAsync(arguments.ReplyTimeout);
                }
                catch (TimeoutException)
                {
                    // no reply within --timeout: the prompt ends, and the finally below closes the connection (D34)
                    return await AttachClient.FailAsync(
                        error, AttachClient.TimeoutMessage(arguments.ReplyTimeout), ExitCodes.Unexpected);
                }

                // a cancelled read can end as a closed connection rather than throw
                cancellationToken.ThrowIfCancellationRequested();

                if (reply is null)
                {
                    // the server answers Exit() by closing the connection without a reply (D31)
                    return exit
                        ? ExitCodes.Success
                        : await AttachClient.FailAsync(error, AttachClient.ClosedMessage, ExitCodes.Unexpected);
                }

                await output.WriteLineAsync(reply);
                await output.FlushAsync();

                if (exit)
                    return ExitCodes.Success;
            }
        }
        finally
        {
            await link.DisposeAsync();
        }
    }

    /// <summary>
    /// Replaces a link the app closed: disposes <paramref name="old"/> and connects to the same instance again, at the
    /// endpoint it was found at. Writes no message; the caller writes <see cref="AttachClient.ClosedMessage"/> when this
    /// gives null.
    /// </summary>
    /// <param name="old">The closed link.</param>
    /// <param name="instance">The instance and its endpoint.</param>
    /// <param name="appAccount">The app account trusted besides the user; none when null.</param>
    /// <param name="cancellationToken">Cancels the connection.</param>
    /// <returns>The new link; null when the app is gone or does not accept the connection.</returns>
    private static async Task<Link?> ReconnectAsync(
        Link old, AttachInstance instance, AttachAccount? appAccount, CancellationToken cancellationToken)
    {
        await old.DisposeAsync();

        if (!AttachEndpoint.Exists(instance))
            return null;

        var connection = await AttachClient.TryConnectAsync(instance, appAccount, cancellationToken);
        return connection is null ? null : new Link(connection, cancellationToken);
    }

    /// <summary>
    /// One <see cref="AttachConnection"/> with the read of its next reply always pending, so the prompt sees that the app
    /// closed the connection while it waited for input (<see cref="ClosedWhileIdle"/>).
    /// </summary>
    private sealed class Link : IAsyncDisposable
    {
        /// <summary>Stops the pending read when the link is disposed, or with the prompt's token.</summary>
        private readonly CancellationTokenSource _stop;

        /// <summary>The read of the next reply, started as soon as the previous reply came.</summary>
        private Task<string?> _pending;

        /// <summary>Whether <see cref="DisposeAsync"/> ran already.</summary>
        private bool _disposed;

        /// <summary>Wraps <paramref name="connection"/> and starts the read of its first reply.</summary>
        /// <param name="connection">The open connection; the link owns it from now on.</param>
        /// <param name="cancellationToken">The prompt's token, which also stops the pending read.</param>
        public Link(AttachConnection connection, CancellationToken cancellationToken)
        {
            Connection = connection;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _pending = Started(connection.ReadReplyAsync(_stop.Token));
        }

        /// <summary>The connection lines are written to.</summary>
        public AttachConnection Connection { get; }

        /// <summary>
        /// Whether the pending read ended with the connection closed before a line was sent: the app closed the idle
        /// connection. A close still in flight (the read not completed yet) is not seen here; it is caught by the failed
        /// write of the next line, which pipes and Unix sockets give at once, and the prompt treats both alike.
        /// </summary>
        public bool ClosedWhileIdle => _pending.IsCompletedSuccessfully && _pending.Result is null;

        /// <summary>The reply to the line just written; the read of the next reply starts at once.</summary>
        /// <param name="timeout">How long to wait (<see cref="ClientArguments.ReplyTimeout"/>).</param>
        /// <returns>The reply line; null when the connection closed without one.</returns>
        /// <exception cref="TimeoutException">No reply came within <paramref name="timeout"/>.</exception>
        public async Task<string?> ReplyAsync(TimeSpan timeout)
        {
            var reply = await _pending.WaitAsync(timeout, _stop.Token);
            if (reply is not null)
                _pending = Started(Connection.ReadReplyAsync(_stop.Token));
            return reply;
        }

        /// <summary>Hands a read that just started to <see cref="ReadStarted"/>, if a test set it.</summary>
        /// <param name="read">The read of the next reply.</param>
        /// <returns><paramref name="read"/>.</returns>
        private static Task<string?> Started(Task<string?> read)
        {
            ReadStarted.Value?.Invoke(read);
            return read;
        }

        /// <summary>Stops the pending read and closes the connection; a second call does nothing.</summary>
        /// <returns>A task that completes once the connection is closed.</returns>
        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;
            _disposed = true;

            await _stop.CancelAsync();
            try
            {
                await _pending;
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                // the read stopped with the prompt
            }

            await Connection.DisposeAsync();
            _stop.Dispose();
        }
    }
}
