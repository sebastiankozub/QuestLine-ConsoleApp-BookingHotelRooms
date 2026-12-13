using QuickConsole.Abstractions;

namespace QuickConsole.Core;

/// <summary>
/// The console host: reads lines, hands them to the session and lets the shell show each outcome,
/// until <c>Exit()</c> or the end of the input.
/// </summary>
internal sealed class ConsoleHost(TextReader input, ICommandSession session, IConsoleShell shell)
{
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

            var outcome = await session.ExecuteAsync(line);

            try
            {
                Show(outcome);
            }
            catch (Exception ex)
            {
                // a shell that fails to show one outcome must not end the session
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
        }
    }
}
