using QuickConsole.Abstractions;

namespace QuickConsole.Core;

/// <summary>Reads lines and hands them to the shell until the user leaves.</summary>
internal sealed class ConsoleLoop(TextReader input, ConsoleCommands commands, IConsoleShell shell)
{
    public async Task RunAsync()
    {
        while (true)
        {
            shell.ShowPrompt();
            var line = input.ReadLine();

            // only the end of the input or Exit() leaves the app
            if (line is null)
            {
                shell.ShowExit(string.Empty);
                return;
            }

            // a blank line just shows the prompt again
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                var request = commands.Parse(line);

                if (request.IsFailure)
                {
                    shell.ShowError(line, request.Error);
                }
                else if (request.Value is ExitCommand)
                {
                    shell.ShowExit(line);
                    return;
                }
                else if (request.Value is HelpCommand)
                {
                    shell.ShowHelp(line, CommandsForHelp());
                }
                else
                {
                    await shell.ExecuteAsync(line, request.Value);
                }
            }
            catch (Exception ex)
            {
                // one failing command must not end the session
                shell.ShowError(line, Error.Unexpected(ex.Message));
            }
        }
    }

    private IReadOnlyList<CommandInfo> CommandsForHelp() =>
        commands.All.OrderBy(c => c.Name is "Help" ? 1 : c.Name is "Exit" ? 2 : 0).ToList();
}
