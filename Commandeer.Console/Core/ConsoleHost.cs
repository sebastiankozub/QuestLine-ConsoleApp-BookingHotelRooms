using System.Diagnostics;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Core;

/// <summary>
/// The console host: reads lines, hands them to the session and lets the shell show each outcome,
/// until <c>Exit()</c> or the end of the input.
/// </summary>
/// <param name="input">Where lines are read from; see <see cref="CommandeerApp.Input"/>.</param>
/// <param name="session">Turns each line into a <see cref="SessionOutcome"/>.</param>
/// <param name="shell">Shows each outcome to the user.</param>
internal sealed class ConsoleHost(TextReader input, ICommandSession session, IConsoleShell shell)
{
    /// <summary>
    /// Runs the prompt loop. A failure in the session or in a shell method is reported through
    /// <see cref="IConsoleShell.ShowError"/> and the loop goes on.
    /// </summary>
    /// <returns>A task that completes after <c>Exit()</c> or the end of input.</returns>
    public async Task RunAsync()
    {
        while (!session.IsClosed)
        {
            shell.ShowPrompt();
            var line = input.ReadLine();

            // the end of the input leaves too; it is the host's concern, not a line for the session
            if (line is null)
            {
                shell.ShowExit(string.Empty);
                return;
            }

            try
            {
                Show(await session.ExecuteAsync(line));
            }
            catch (Exception ex)
            {
                // A failure in the session or in the shell's ShowResult, ShowHelp or ShowExit is reported
                // through ShowError and the next line is read. A ShowError that throws itself still ends the app.
                shell.ShowError(line, Error.Unexpected(ex.Message));
            }
        }
    }

    private void Show(SessionOutcome outcome)
    {
        switch (outcome.Kind)
        {
            case OutcomeKind.Blank:
                break;
            case OutcomeKind.ParseError:
                shell.ShowError(outcome.Line, outcome.Result.Error);
                break;
            case OutcomeKind.Help:
                shell.ShowHelp(outcome.Line, session.Commands);
                break;
            case OutcomeKind.Exit:
                shell.ShowExit(outcome.Line);
                break;
            case OutcomeKind.Result:
                shell.ShowResult(outcome.Line, outcome.Request!, outcome.Result);
                break;
            default:
                // a kind added to OutcomeKind without a case here: say so instead of showing nothing
                throw new UnreachableException($"The console host cannot show an outcome of kind '{outcome.Kind}'.");
        }
    }
}
