using System.Net.Sockets;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The <c>-r</c> client (design D26, D27, D31): picks the running instance of an app, sends each line of
/// <see cref="ClientArguments"/> over one <see cref="AttachConnection"/>, writes each reply line as it came, and returns
/// A3's exit code (<see cref="ExitCodes.FromReply"/>). Lines stop at the first failure unless <c>--continue</c> is given;
/// a line named <c>Exit</c> ends the run, as in a <c>-p</c> script (<see cref="ProcessRunner"/>). The prompt of <c>-r</c>
/// alone (<see cref="AttachPrompt"/>) picks the instance the same way (<see cref="OpenAsync"/>).
/// </summary>
internal static class AttachClient
{
    /// <summary>The message when the server closes the connection before a line's reply.</summary>
    internal const string ClosedMessage = "The running app closed the connection.";

    /// <summary>
    /// The message when an instance that is listed (its pipe is open) did not accept the connection within the connect's
    /// five seconds: it is running but busy with other clients (design D34).
    /// </summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">The instance's process id.</param>
    /// <returns>The message, for stderr with exit code 70.</returns>
    internal static string BusyMessage(string appName, int processId) =>
        $"{appName} (pid {processId}) is running but did not accept the connection within 5 s. Try again.";

    /// <summary>The message when a reply did not come within <see cref="ClientArguments.ReplyTimeout"/> (design D34).</summary>
    /// <param name="timeout">The reply timeout that expired.</param>
    /// <returns>The message, for stderr with exit code 70.</returns>
    internal static string TimeoutMessage(TimeSpan timeout) =>
        $"The running app did not reply within {(int)timeout.TotalSeconds} s.";

    /// <summary>Sends the lines to the running instance and returns the exit code.</summary>
    /// <param name="arguments">The client's switches, without misuse.</param>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>) the instance is found by.</param>
    /// <param name="appAccount">The app account trusted besides the user (R11); none when null.</param>
    /// <param name="output">Where each reply line goes (stdout).</param>
    /// <param name="error">Where the client's own messages go (stderr).</param>
    /// <param name="cancellationToken">Cancels the connection and the wait for a reply (Ctrl+C).</param>
    /// <returns>
    /// The first failing line's code (1, 2 or 70) or 0; 70 when no instance listens (or not the one <c>--pid</c> names),
    /// the instance is busy (<see cref="BusyMessage"/>), a reply does not come within
    /// <see cref="ClientArguments.ReplyTimeout"/> (<see cref="TimeoutMessage"/>), or the connection closes before a reply
    /// (with <c>--continue</c> after a failed line, that line's code); 64 when several instances listen and no
    /// <c>--pid</c> chooses one.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled; the caller turns it into <see cref="ExitCodes.Interrupted"/>.
    /// </exception>
    public static async Task<int> RunAsync(
        ClientArguments arguments, string appName, AttachAccount? appAccount, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        var (connection, _, code) = await OpenAsync(arguments, appName, appAccount, error, cancellationToken);
        if (connection is null)
            return code;

        await using (connection)
            return await SendAsync(connection, arguments, output, error, cancellationToken);
    }

    /// <summary>
    /// Picks the running instance and connects to it, for the lines and for the prompt (<see cref="AttachPrompt"/>): the
    /// one <c>--pid</c> names, else the only one that listens. With an app account (R11) its instances count too (on
    /// Linux those in its socket folder), and a pipe it owns is trusted. When that fails the message is written to
    /// <paramref name="error"/> and no connection is returned.
    /// </summary>
    /// <param name="arguments">The client's switches, without misuse.</param>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>) the instance is found by.</param>
    /// <param name="appAccount">The app account trusted besides the user; none when null.</param>
    /// <param name="error">Where the message goes when no instance is chosen.</param>
    /// <param name="cancellationToken">Cancels the connection.</param>
    /// <returns>
    /// The open connection and the instance it was found at (<see cref="AttachEndpoint.Find"/>), which a reconnect
    /// uses again; or no connection and the exit code: 70 when no instance
    /// listens (or not the one <c>--pid</c> names; on Linux with the app account's folder named when it cannot be
    /// opened, design D35), its pipe is not that process's for this user or the app account, or it is listed but did
    /// not accept within the connect's five seconds (<see cref="BusyMessage"/>), 64 when several listen and no
    /// <c>--pid</c> chooses one.
    /// </returns>
    internal static async Task<(AttachConnection? Connection, AttachInstance? Instance, int Code)> OpenAsync(
        ClientArguments arguments, string appName, AttachAccount? appAccount, TextWriter error,
        CancellationToken cancellationToken)
    {
        var instances = AttachEndpoint.Find(appName, appAccount, out var unreadable);
        var notListening = unreadable is not null
            ? $"No running {appName} found for this user or for {appAccount!.Name} ({unreadable})."
            : arguments.ProcessId is { } chosen
                ? $"No {appName} with pid {chosen} accepts -r."
                : $"No running {appName} accepts -r. Start it with attach enabled, or use -p to run the line in a new process.";

        AttachInstance instance;
        if (arguments.ProcessId is { } given)
        {
            // looked up by name when the listing missed it (F22)
            if (AttachEndpoint.Chosen(instances, appName, given) is not { } chosenInstance)
                return (null, null, await FailAsync(error, notListening, ExitCodes.Unexpected));
            instance = chosenInstance;
        }
        else if (instances.Count == 0)
            return (null, null, await FailAsync(error, notListening, ExitCodes.Unexpected));
        else if (instances.Count > 1)
        {
            var pids = string.Join(", ", instances.Select(found => found.ProcessId));
            return (null, null, await FailAsync(error,
                $"{instances.Count} instances of {appName} are running (pids: {pids}). Choose one with --pid.",
                ExitCodes.Usage));
        }
        else
            instance = instances[0];

        try
        {
            // the endpoint the listing found: a stale file of the same pid elsewhere never stands in for it (F21)
            var connection = await AttachConnection.ConnectAsync(instance, appAccount, cancellationToken);
            return (connection, instance, ExitCodes.Success);
        }
        catch (UntrustedPipeException untrusted)
        {
            // a pipe by the app's name that its process does not hold for this user: not one line goes to it (R8)
            return (null, instance, await FailAsync(error, untrusted.Message, ExitCodes.Unexpected));
        }
        catch (TimeoutException) when (AttachEndpoint.Exists(instance))
        {
            // its pipe is still listed, so the instance runs: every server instance of the pipe was taken (D34)
            return (null, instance,
                await FailAsync(error, BusyMessage(appName, instance.ProcessId), ExitCodes.Unexpected));
        }
        catch (Exception ex) when (IsNotListening(ex))
        {
            return (null, instance, await FailAsync(error, notListening, ExitCodes.Unexpected));
        }
    }

    /// <summary>
    /// Connects to an instance's attach pipe at the endpoint it was found at; null when it does not accept this user
    /// (<see cref="IsNotListening"/>) or is not that instance's pipe for this user (<see cref="UntrustedPipeException"/>).
    /// </summary>
    /// <param name="instance">The instance and its endpoint (<see cref="OpenAsync"/>).</param>
    /// <param name="appAccount">The app account trusted besides the user (R11); none when null.</param>
    /// <param name="cancellationToken">Cancels the connection.</param>
    /// <returns>The open connection, or null.</returns>
    internal static async Task<AttachConnection?> TryConnectAsync(
        AttachInstance instance, AttachAccount? appAccount, CancellationToken cancellationToken)
    {
        try
        {
            return await AttachConnection.ConnectAsync(instance, appAccount, cancellationToken);
        }
        catch (Exception ex) when (IsNotListening(ex) || ex is UntrustedPipeException)
        {
            return null;
        }
    }

    private static async Task<int> SendAsync(
        AttachConnection connection, ClientArguments arguments, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var code = ExitCodes.Success;

        foreach (var line in arguments.Items.SelectMany(item => item.Lines()))
        {
            // the reply timeout is a token of its own: only its expiry is the timeout, the caller's cancellation throws
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            wait.CancelAfter(arguments.ReplyTimeout);

            string? reply;
            try
            {
                reply = await connection.SendAsync(line, wait.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return await FailAsync(error, TimeoutMessage(arguments.ReplyTimeout), ExitCodes.Unexpected);
            }

            if (reply is null)
            {
                // the server answers a remote Exit() by closing the connection without a reply (D31)
                if (IsExit(line))
                    break;

                // a cancelled pipe read can end as a closed stream rather than throw: the caller's cancellation (Ctrl+C)
                // is the caller's, the reply timeout's is the timeout
                cancellationToken.ThrowIfCancellationRequested();
                if (wait.IsCancellationRequested)
                    return await FailAsync(error, TimeoutMessage(arguments.ReplyTimeout), ExitCodes.Unexpected);

                // with --continue after a failed line, that line's code stays the run's (D27, D34)
                await FailAsync(error, ClosedMessage, ExitCodes.Unexpected);
                return code != ExitCodes.Success ? code : ExitCodes.Unexpected;
            }

            await output.WriteLineAsync(reply);
            await output.FlushAsync();

            var lineCode = ExitCodes.FromReply(reply);
            if (lineCode == ExitCodes.Success)
                continue;

            if (code == ExitCodes.Success)
                code = lineCode;
            if (!arguments.ContinueOnFailure)
                break;
        }

        return code;
    }

    /// <summary>
    /// Whether a failed connect means the instance does not accept <c>-r</c> from this user (the 70 message), rather
    /// than a fault: it closed between the listing and the connect (<see cref="TimeoutException"/>,
    /// <see cref="IOException"/>, <see cref="SocketException"/>), or its pipe belongs to another user, whose ACL refuses
    /// this one (<see cref="UnauthorizedAccessException"/>, Windows, where pipe names are machine-wide).
    /// </summary>
    /// <param name="exception">What
    /// <see cref="AttachConnection.ConnectAsync(AttachInstance, AttachAccount?, CancellationToken)"/> threw.</param>
    /// <returns>True for those exceptions; false for anything else, which goes on as a fault.</returns>
    internal static bool IsNotListening(Exception exception) =>
        exception is TimeoutException or IOException or SocketException or UnauthorizedAccessException;

    /// <summary>Whether <paramref name="line"/> is <c>Exit()</c>, in any case, with or without its parentheses.</summary>
    /// <param name="line">The line sent.</param>
    /// <returns>True for an exit line, which the server answers by closing the connection (D31).</returns>
    internal static bool IsExit(string line)
    {
        var name = line.Trim();
        var open = name.IndexOf('(');
        if (open >= 0)
            name = name[..open].TrimEnd();
        return string.Equals(name, "Exit", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Writes <paramref name="message"/> to <paramref name="error"/> and returns <paramref name="code"/>.</summary>
    /// <param name="error">The client's error writer.</param>
    /// <param name="message">The message.</param>
    /// <param name="code">The exit code.</param>
    /// <returns><paramref name="code"/>.</returns>
    internal static async Task<int> FailAsync(TextWriter error, string message, int code)
    {
        await error.WriteLineAsync(message);
        await error.FlushAsync();
        return code;
    }
}
