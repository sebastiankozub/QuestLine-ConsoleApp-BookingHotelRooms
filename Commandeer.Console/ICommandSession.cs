using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console;

/// <summary>
/// The host-neutral core of an app: turns a line into an outcome. It never reads input and never writes
/// to a console; a host (the console prompt loop, a form, a test) does that.
/// </summary>
/// <remarks>
/// The session parses with <see cref="ConsoleCommands"/>, answers the built-in <c>Help()</c> and <c>Exit()</c>
/// itself and sends every other request through <see cref="IDispatcher"/>. Every outcome but a blank line also goes to
/// each attached <see cref="IOutputSink"/>, in the order attached. Each call returns a
/// <see cref="SessionOutcome"/> whose <see cref="SessionOutcome.Kind"/> tells what it was.
/// </remarks>
public interface ICommandSession
{
    /// <summary>The app's commands by name, then the built-in ones: for help, completion and menus.</summary>
    IReadOnlyList<CommandInfo> Commands { get; }

    /// <summary>True after <c>Exit()</c> or <see cref="CloseAsync"/>. A closed session refuses further lines.</summary>
    bool IsClosed { get; }

    /// <summary>
    /// Parses <paramref name="line"/>, answers <c>Help</c> and <c>Exit</c>, sends anything else through the
    /// dispatcher, then passes the outcome to every attached <see cref="IOutputSink"/> (not for blank lines). A
    /// handler that throws, including one whose own timeout throws <see cref="OperationCanceledException"/>, gives a
    /// failed outcome. A sink that throws gets the outcome again as <see cref="Error.Unexpected"/>, without the request; the other sinks
    /// and the caller get it unchanged. Once the request has run, its outcome reaches every sink and the caller even
    /// if <paramref name="cancellationToken"/> is cancelled meanwhile. The session stays open.
    /// </summary>
    /// <param name="line">The line as typed; never null. End of input is the host's business.</param>
    /// <param name="cancellationToken">Cancels the request the line became; passed on to the handler and the sinks.</param>
    /// <returns>What the line led to; see <see cref="OutcomeKind"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The session is closed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled before the request finished.</exception>
    Task<SessionOutcome> ExecuteAsync(string line, CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes the session at the end of input: the sinks get one exit outcome with an empty line, and
    /// <see cref="IsClosed"/> becomes true. Does nothing on a session that is already closed.
    /// </summary>
    /// <param name="cancellationToken">Passed on to the sinks.</param>
    /// <returns>A task that completes when every sink has the exit outcome.</returns>
    Task CloseAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// What a line led to: the <see cref="SessionOutcome.Kind"/> returned by
/// <see cref="ICommandSession.ExecuteAsync"/>. Sinks and formatters branch on it.
/// </summary>
public enum OutcomeKind
{
    /// <summary>
    /// The request was sent; <see cref="SessionOutcome.Result"/> is what the dispatcher returned: the handler's
    /// result, a validator's failure, or an unexpected error.
    /// </summary>
    Result,

    /// <summary><c>Help()</c>: the result's value is <see cref="ICommandSession.Commands"/>.</summary>
    Help,

    /// <summary><c>Exit()</c>, or the end of input (<see cref="ICommandSession.CloseAsync"/>, empty line): the session is now closed.</summary>
    Exit,

    /// <summary>An empty or whitespace line.</summary>
    Blank,

    /// <summary>The line did not become a request; it was not sent.</summary>
    ParseError,
}

/// <summary>
/// The answer of <see cref="ICommandSession.ExecuteAsync"/> for one line: what it was, what it became and how it
/// ended. Branch on <see cref="Kind"/> before reading <see cref="Request"/>.
/// </summary>
/// <param name="Line">The line as given.</param>
/// <param name="Kind">What the line led to.</param>
/// <param name="Request">The request the line became; null for blank lines and parse errors.</param>
/// <param name="Result">The handler's result, the parse error, or a success with <see cref="Unit"/>.</param>
public sealed record SessionOutcome(string Line, OutcomeKind Kind, object? Request, Result<object> Result);
