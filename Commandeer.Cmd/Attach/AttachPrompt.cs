namespace Commandeer.Cmd.Attach;

/// <summary>
/// The prompt of <c>-r</c> alone (R3, design D26, D31): writes <c>&lt;app&gt;[&lt;pid&gt;]&gt; </c>, reads a line, sends it
/// to the running instance over one <see cref="AttachConnection"/> and writes the reply, one JSON line, until
/// <c>Exit()</c> (also <c>exit</c>, in any case, sent as <c>Exit()</c>) or the end of input. A blank line is not sent. A failed line does not end it. The instance is picked as for lines
/// (<see cref="AttachClient.OpenAsync"/>).
/// </summary>
/// <remarks>
/// While it waits for input, a read of the connection stays pending, so the prompt learns that the running app closed an
/// idle connection (its <c>IdleTimeout</c>, R8) and reconnects to the same pid quietly before the next line. When that
/// reconnect fails, or the connection closes after a line was sent, it writes <see cref="AttachClient.ClosedMessage"/> and
/// exits with 70. The wait for each line's reply is bounded by <see cref="ClientArguments.ReplyTimeout"/> (<c>--timeout</c>,
/// D34): when it expires the prompt writes <see cref="AttachClient.TimeoutMessage"/>, closes the connection and exits with
/// 70. The wait for input between lines is not bounded.
/// </remarks>
internal static class AttachPrompt
{
    /// <summary>The line an exit line is sent as: the server ends the connection on <c>Exit()</c> (D31).</summary>
    private const string ExitLine = "Exit()";

    /// <summary>Runs the prompt and returns the exit code.</summary>
    /// <param name="arguments">The client's switches, without misuse, with <see cref="ClientArguments.IsPrompt"/>.</param>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>) the instance is found by.</param>
    /// <param name="input">Where the lines are read from (stdin, or the parent console's input).</param>
    /// <param name="output">Where the prompt and each reply go (stdout).</param>
    /// <param name="error">Where the client's own messages go (stderr).</param>
    /// <param name="cancellationToken">Cancels the connection, the read of input and the wait for a reply.</param>
    /// <returns>
    /// 0 after <c>Exit()</c> or the end of input, whatever the lines did; 70 when no instance listens or it is busy, or
    /// the connection is lost or a reply does not come within <see cref="ClientArguments.ReplyTimeout"/>; 64 when several
    /// instances listen and no <c>--pid</c> chooses one. No instance, busy and several come before any prompt.
    /// </returns>
    public static async Task<int> RunAsync(
        ClientArguments arguments, string appName, TextReader input, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        var (connection, processId, code) = await AttachClient.OpenAsync(arguments, appName, error, cancellationToken);
        if (connection is null)
            return code;

        var prompt = $"{appName}[{processId}]> ";
        var link = new Link(connection, cancellationToken);

        try
        {
            while (true)
            {
                await output.WriteAsync(prompt);
                await output.FlushAsync();

                var line = await input.ReadLineAsync(cancellationToken);
                if (line is null)
                    return ExitCodes.Success;

                // a blank line is no request (the pipe would refuse it): the prompt again
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                // exit, in any spelling IsExit knows, goes as the Exit() the server ends the connection on
                var exit = AttachClient.IsExit(line);
                if (exit)
                    line = ExitLine;

                // the app closed the connection while the prompt waited, or closed it as the line was written
                if (link.ClosedWhileIdle || !await link.Connection.WriteAsync(line, cancellationToken))
                {
                    var reopened = await ReconnectAsync(link, appName, processId, cancellationToken);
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

    // the old link closed; a new one to the same pid, or null when the app is gone (no message: the caller writes it)
    private static async Task<Link?> ReconnectAsync(Link old, string appName, int processId, CancellationToken cancellationToken)
    {
        await old.DisposeAsync();

        if (!AttachEndpoint.Exists(appName, processId))
            return null;

        var connection = await AttachClient.TryConnectAsync(appName, processId, cancellationToken);
        return connection is null ? null : new Link(connection, cancellationToken);
    }

    /// <summary>One connection with the read of its next reply always pending, so a close is seen while idle.</summary>
    private sealed class Link : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop;
        private Task<string?> _pending;
        private bool _disposed;

        public Link(AttachConnection connection, CancellationToken cancellationToken)
        {
            Connection = connection;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _pending = connection.ReadReplyAsync(_stop.Token);
        }

        public AttachConnection Connection { get; }

        // the pending read ended with the connection closed before a line was sent
        public bool ClosedWhileIdle => _pending.IsCompletedSuccessfully && _pending.Result is null;

        // the reply to the line just written, within the timeout (TimeoutException after it); the next read starts at once
        public async Task<string?> ReplyAsync(TimeSpan timeout)
        {
            var reply = await _pending.WaitAsync(timeout, _stop.Token);
            if (reply is not null)
                _pending = Connection.ReadReplyAsync(_stop.Token);
            return reply;
        }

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
