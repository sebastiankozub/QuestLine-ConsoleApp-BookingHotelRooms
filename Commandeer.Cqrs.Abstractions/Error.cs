namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// Describes why an operation failed. <see cref="Code"/> is stable and machine readable,
/// <see cref="Message"/> is meant for the user.
/// </summary>
/// <remarks>
/// An <see cref="Error"/> converts implicitly to a failed <see cref="Result"/> or <see cref="Result{T}"/>, so a
/// handler can simply <c>return Error.NotFound("...")</c>. Use the factory methods for the framework's own codes
/// and the constructor for codes of your own.
/// </remarks>
/// <param name="Code">A stable, machine-readable kind of failure, such as <see cref="ValidationCode"/>.</param>
/// <param name="Message">A human-readable explanation, shown to the user as is.</param>
public sealed record Error(string Code, string Message)
{
    /// <summary>The input could not be read: wrong number of arguments or a value of the wrong type.</summary>
    public const string ParseCode = "Parse";

    /// <summary>The input was read but breaks a rule, typically reported by an <see cref="IValidator{TRequest}"/>.</summary>
    public const string ValidationCode = "Validation";

    /// <summary>Something the request refers to does not exist.</summary>
    public const string NotFoundCode = "NotFound";

    /// <summary>
    /// A fault nobody planned for, such as an exception the dispatcher caught from a handler or a request with
    /// no registered handler.
    /// </summary>
    public const string UnexpectedCode = "Unexpected";

    /// <summary>Creates an error with <see cref="ParseCode"/>.</summary>
    /// <param name="message">What could not be read, for the user.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    public static Error Parse(string message) => new(ParseCode, message);

    /// <summary>
    /// Creates an error with <see cref="ValidationCode"/>; the usual return value of a failing
    /// <see cref="IValidator{TRequest}.Validate"/>.
    /// </summary>
    /// <param name="message">Which rule was broken, for the user.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    public static Error Validation(string message) => new(ValidationCode, message);

    /// <summary>Creates an error with <see cref="NotFoundCode"/>.</summary>
    /// <param name="message">What was not found, for the user.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    public static Error NotFound(string message) => new(NotFoundCode, message);

    /// <summary>Creates an error with <see cref="UnexpectedCode"/>.</summary>
    /// <param name="message">What went wrong, usually an exception's message.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    public static Error Unexpected(string message) => new(UnexpectedCode, message);

    /// <summary>Formats the error as <c>[Code] Message</c>.</summary>
    /// <returns>The code in brackets followed by the message.</returns>
    public override string ToString() => $"[{Code}] {Message}";
}
