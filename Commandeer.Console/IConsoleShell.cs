using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console;

/// <summary>
/// The application's side of the console: what the user sees. The console host reads the lines, the
/// session sends the requests, and the host calls these methods; Commandeer never writes anything itself.
/// </summary>
/// <remarks>
/// Implement it in the app and pass the type to <see cref="CommandeerApp.RunAsync{TShell}"/>; it is resolved
/// from DI as a singleton, so it can take services in its constructor. Each <see cref="OutcomeKind"/> of a
/// <see cref="SessionOutcome"/> maps to one of these methods.
/// </remarks>
public interface IConsoleShell
{
    /// <summary>Called before each line is read.</summary>
    void ShowPrompt();

    /// <summary>
    /// A line became a request and was sent: show its result, a success or a failure. Failures here come from
    /// an <see cref="IValidator{TRequest}"/> or the handler; <see cref="Result{T}.Value"/> holds the handler's
    /// response on success.
    /// </summary>
    /// <param name="line">The line as typed.</param>
    /// <param name="request">The request the line became.</param>
    /// <param name="result">What the dispatcher returned for <paramref name="request"/>.</param>
    void ShowResult(string line, object request, Result<object> result);

    /// <summary>
    /// A line failed before it reached a handler (it could not be parsed, or its arguments were rejected), or
    /// something failed on the way to showing it: the session threw, or <see cref="ShowResult"/>,
    /// <see cref="ShowHelp"/> or <see cref="ShowExit"/> threw. A handler's own failure goes to <see cref="ShowResult"/>.
    /// </summary>
    /// <param name="line">The line as typed.</param>
    /// <param name="error">
    /// What went wrong; its <see cref="Error.Code"/> may be <see cref="ConsoleCommands.InvalidFormatCode"/>,
    /// <see cref="ConsoleCommands.UnknownCommandCode"/> or one of the <see cref="Error"/> codes.
    /// </param>
    void ShowError(string line, Error error);

    /// <summary><c>Help()</c> was typed: list the commands, for example with their <see cref="CommandInfo.Usage"/>.</summary>
    /// <param name="line">The line that asked for help.</param>
    /// <param name="commands">The app's commands by name, then the built-in ones.</param>
    void ShowHelp(string line, IReadOnlyList<CommandInfo> commands);

    /// <summary>The app is closing, after <c>Exit()</c> or at the end of input. No method is called afterwards.</summary>
    /// <param name="line">The line that asked to exit; empty at the end of input.</param>
    void ShowExit(string line);
}
