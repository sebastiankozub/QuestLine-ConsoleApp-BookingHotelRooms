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
    /// every sink gets the exit outcome unless <c>Exit()</c> already closed it.
    /// </summary>
    /// <param name="session">The session the lines run in.</param>
    /// <param name="lines">The lines, read as they run.</param>
    /// <param name="continueOnFailure">True to run every line; the code is still the first failure's.</param>
    /// <param name="cancellationToken">Passed on to each line and to the close.</param>
    /// <returns>The first failing line's <see cref="ExitCodes"/> code, or <see cref="ExitCodes.Success"/>.</returns>
    public static async Task<int> RunAsync(
        ICommandSession session, IEnumerable<string> lines, bool continueOnFailure, CancellationToken cancellationToken = default)
    {
        var code = ExitCodes.Success;

        foreach (var line in lines)
        {
            var outcome = await session.ExecuteAsync(line, cancellationToken);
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

        await session.CloseAsync(cancellationToken);
        return code;
    }
}
