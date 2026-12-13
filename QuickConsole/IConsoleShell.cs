using QuickConsole.Abstractions;

namespace QuickConsole;

/// <summary>
/// The application's side of the console: what happens with a request and what the user sees.
/// QuickConsole reads the lines and calls these methods; it never writes anything itself.
/// </summary>
public interface IConsoleShell
{
    /// <summary>Called before each line is read.</summary>
    void ShowPrompt();

    /// <summary>A line became a request. Send it through <see cref="IDispatcher"/> and show the outcome.</summary>
    Task ExecuteAsync(string line, object request);

    /// <summary>A line could not be turned into a request, or <see cref="ExecuteAsync"/> threw.</summary>
    void ShowError(string line, Error error);

    /// <param name="line">The line that asked for help.</param>
    /// <param name="commands">The app's commands by name, then the built-in ones.</param>
    void ShowHelp(string line, IReadOnlyList<CommandInfo> commands);

    /// <summary>The app is closing. <paramref name="line"/> is empty after a blank line or the end of input.</summary>
    void ShowExit(string line);
}
