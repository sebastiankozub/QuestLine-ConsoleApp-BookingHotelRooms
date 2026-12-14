using System.Net.Sockets;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The <c>-r</c> client (design D26, D27, D31): picks the running instance of an app, sends each line of
/// <see cref="ClientArguments"/> over one <see cref="AttachConnection"/>, writes each reply line as it came, and returns
/// A3's exit code (<see cref="ExitCodes.FromReply"/>). Lines stop at the first failure unless <c>--continue</c> is given;
/// a line named <c>Exit</c> ends the run, as in a <c>-p</c> script (<see cref="ProcessRunner"/>).
/// </summary>
internal static class AttachClient
{
    /// <summary>The message when the server closes the connection before a line's reply.</summary>
    internal const string ClosedMessage = "The running app closed the connection.";

    /// <summary>Sends the lines to the running instance and returns the exit code.</summary>
    /// <param name="arguments">The client's switches, without misuse.</param>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>) the instance is found by.</param>
    /// <param name="output">Where each reply line goes (stdout).</param>
    /// <param name="error">Where the client's own messages go (stderr).</param>
    /// <param name="cancellationToken">Cancels the connection and the wait for a reply.</param>
    /// <returns>
    /// The first failing line's code (1, 2 or 70) or 0; 70 when no instance listens (or not the one <c>--pid</c> names)
    /// or the connection closes before a reply; 64 when several instances listen and no <c>--pid</c> chooses one.
    /// </returns>
    public static async Task<int> RunAsync(
        ClientArguments arguments, string appName, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        var instances = AttachEndpoint.Instances(appName);
        var notListening = arguments.ProcessId is { } chosen
            ? $"No {appName} with pid {chosen} accepts -r."
            : $"No running {appName} accepts -r. Start it with attach enabled, or use -p to run the line in a new process.";

        int processId;
        if (arguments.ProcessId is { } given)
        {
            if (!instances.Contains(given))
                return await FailAsync(error, notListening, ExitCodes.Unexpected);
            processId = given;
        }
        else if (instances.Count == 0)
            return await FailAsync(error, notListening, ExitCodes.Unexpected);
        else if (instances.Count > 1)
            return await FailAsync(error,
                $"{instances.Count} instances of {appName} are running (pids: {string.Join(", ", instances)}). Choose one with --pid.",
                ExitCodes.Usage);
        else
            processId = instances[0];

        AttachConnection connection;
        try
        {
            connection = await AttachConnection.ConnectAsync(appName, processId, cancellationToken);
        }
        catch (Exception ex) when (IsNotListening(ex))
        {
            return await FailAsync(error, notListening, ExitCodes.Unexpected);
        }

        await using (connection)
            return await SendAsync(connection, arguments, output, error, cancellationToken);
    }

    private static async Task<int> SendAsync(
        AttachConnection connection, ClientArguments arguments, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var code = ExitCodes.Success;

        foreach (var line in arguments.Items.SelectMany(item => item.Lines()))
        {
            var reply = await connection.SendAsync(line, cancellationToken);

            if (reply is null)
            {
                // the server answers a remote Exit() by closing the connection without a reply (D31)
                if (IsExit(line))
                    break;
                return await FailAsync(error, ClosedMessage, ExitCodes.Unexpected);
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
    /// <param name="exception">What <see cref="AttachConnection.ConnectAsync"/> threw.</param>
    /// <returns>True for those exceptions; false for anything else, which goes on as a fault.</returns>
    internal static bool IsNotListening(Exception exception) =>
        exception is TimeoutException or IOException or SocketException or UnauthorizedAccessException;

    // Exit(), in any case, with or without its parentheses
    private static bool IsExit(string line)
    {
        var name = line.Trim();
        var open = name.IndexOf('(');
        if (open >= 0)
            name = name[..open].TrimEnd();
        return string.Equals(name, "Exit", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<int> FailAsync(TextWriter error, string message, int code)
    {
        await error.WriteLineAsync(message);
        await error.FlushAsync();
        return code;
    }
}
