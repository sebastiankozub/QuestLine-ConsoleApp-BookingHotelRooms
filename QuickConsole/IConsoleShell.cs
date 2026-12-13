using QuickConsole.Abstractions;

namespace QuickConsole;

/// <summary>
/// The application's side of the console: what the user sees. The console host reads the lines, the
/// session sends the requests, and the host calls these methods; QuickConsole never writes anything itself.
/// </summary>
public interface IConsoleShell
{
    /// <summary>Called before each line is read.</summary>
    void ShowPrompt();

    /// <summary>A line became a request and was sent: show its result, a success or a failure.</summary>
    void ShowResult(string line, object request, Result<object> result);

    /// <summary>A line could not be turned into a request, or <see cref="ShowResult"/> threw.</summary>
    void ShowError(string line, Error error);

    /// <param name="line">The line that asked for help.</param>
    /// <param name="commands">The app's commands by name, then the built-in ones.</param>
    void ShowHelp(string line, IReadOnlyList<CommandInfo> commands);

    /// <summary>The app is closing. <paramref name="line"/> is empty at the end of input.</summary>
    void ShowExit(string line);
}
