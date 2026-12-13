using QuickConsole.Abstractions;

namespace QuickConsole;

/// <summary>
/// The host-neutral core of an app: turns a line into an outcome. It never reads input and never writes
/// to a console; a host (the console prompt loop, a form, a test) does that.
/// </summary>
public interface ICommandSession
{
    /// <summary>The app's commands by name, then the built-in ones: for help, completion and menus.</summary>
    IReadOnlyList<CommandInfo> Commands { get; }

    /// <summary>True after <c>Exit()</c>. A closed session refuses further lines.</summary>
    bool IsClosed { get; }

    /// <summary>
    /// Parses <paramref name="line"/>, answers <c>Help</c> and <c>Exit</c>, sends anything else through the
    /// dispatcher. A handler that throws, including one whose own timeout throws
    /// <see cref="OperationCanceledException"/>, gives a failed outcome; the session stays open.
    /// </summary>
    /// <param name="line">The line as typed; never null. End of input is the host's business.</param>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The session is closed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    Task<SessionOutcome> ExecuteAsync(string line, CancellationToken cancellationToken = default);
}

/// <summary>What a line led to.</summary>
public enum OutcomeKind
{
    /// <summary>
    /// The request was sent; <see cref="SessionOutcome.Result"/> is what the dispatcher returned: the handler's
    /// result, a validator's failure, or an unexpected error.
    /// </summary>
    Result,

    /// <summary><c>Help()</c>: show <see cref="ICommandSession.Commands"/>.</summary>
    Help,

    /// <summary><c>Exit()</c>: the session is now closed.</summary>
    Exit,

    /// <summary>An empty or whitespace line.</summary>
    Blank,

    /// <summary>The line did not become a request; it was not sent.</summary>
    ParseError,
}

/// <param name="Line">The line as given.</param>
/// <param name="Kind">What the line led to.</param>
/// <param name="Request">The request the line became; null for blank lines and parse errors.</param>
/// <param name="Result">The handler's result, the parse error, or a success with <see cref="Unit"/>.</param>
public sealed record SessionOutcome(string Line, OutcomeKind Kind, object? Request, Result<object> Result);
