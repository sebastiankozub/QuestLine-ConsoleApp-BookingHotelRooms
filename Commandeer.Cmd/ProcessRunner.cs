using Commandeer.Console;

namespace Commandeer.Cmd;

/// <summary>
/// The one runner of lines from the command line: each line goes through the session (whose sinks show it), the
/// run stops at the first failure unless it continues, <c>Exit()</c> ends it, and the exit code comes out (design 6.3,
/// D27). Serves <c>-p</c>; the <c>-r</c> client (<see cref="Attach.AttachClient"/>) follows the same rules over the
/// attach pipe, with its codes from the replies (<see cref="ExitCodes.FromReply"/>).
/// </summary>
internal static class ProcessRunner
{
    /// <summary>
    /// Runs <paramref name="lines"/> in order, then closes the session (<see cref="ICommandSession.CloseAsync"/>), so
    /// every sink gets the exit outcome unless <c>Exit()</c> already closed it. When <paramref name="cancellationToken"/>
    /// is cancelled (Ctrl+C, design D37), the running line ends as cancelled, no further line runs, even with
    /// <paramref name="continueOnFailure"/>, and the session is still closed.
    /// </summary>
    /// <param name="session">The session the lines run in.</param>
    /// <param name="lines">The lines, read as they run.</param>
    /// <param name="continueOnFailure">True to run every line; the code is still the first failure's.</param>
    /// <param name="cancellationToken">Passed on to each line; cancelled, it stops the run.</param>
    /// <returns>
    /// <see cref="ExitCodes.Interrupted"/> when <paramref name="cancellationToken"/> stopped the run; otherwise the first
    /// failing line's <see cref="ExitCodes"/> code, or <see cref="ExitCodes.Success"/>.
    /// </returns>
    public static async Task<int> RunAsync(
        ICommandSession session, IEnumerable<string> lines, bool continueOnFailure, CancellationToken cancellationToken = default)
    {
        var code = ExitCodes.Success;

        foreach (var line in lines)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            SessionOutcome outcome;
            try
            {
                outcome = await session.ExecuteAsync(line, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // cancelled while it waited for its turn, so it never ran and reached no sink
                break;
            }

            if (outcome.Kind == OutcomeKind.Exit)
                break;

            var lineCode = ExitCodes.From(outcome);
            if (lineCode == ExitCodes.Success)
                continue;

            if (code == ExitCodes.Success)
                code = lineCode;
            if (!continueOnFailure)
                break;
        }

        // the outputs get the exit outcome after Ctrl+C too, so the token that stopped the run does not stop the close
        var interrupted = cancellationToken.IsCancellationRequested;
        await session.CloseAsync(interrupted ? CancellationToken.None : cancellationToken);
        return interrupted ? ExitCodes.Interrupted : code;
    }
}
