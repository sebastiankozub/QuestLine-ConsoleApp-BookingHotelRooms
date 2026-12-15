namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// Describes why an operation failed. <see cref="Code"/> is stable and machine readable,
/// <see cref="Message"/> is meant for the user.
/// </summary>
/// <remarks>
/// An <see cref="Error"/> converts implicitly to a failed <see cref="Result"/> or <see cref="Result{T}"/>, so a
/// handler can simply <c>return Error.NotFound("...")</c>. Use the factory methods for the framework's own codes
/// and the constructor for codes of your own. Every factory takes optional <see cref="ErrorDetail"/>s, one per
/// failing field: <c>Error.Validation("Dates are wrong.", new ErrorDetail("from", "must be before to"))</c>.
/// Errors compare by value: code, message and details in order.
/// </remarks>
/// <param name="Code">A stable, machine-readable kind of failure, such as <see cref="ValidationCode"/>.</param>
/// <param name="Message">A human-readable explanation, shown to the user as is.</param>
public sealed record Error(string Code, string Message)
{
    private readonly IReadOnlyList<ErrorDetail> _details = Array.Empty<ErrorDetail>();

    /// <summary>Creates an error with details, for example from a list built by a validator.</summary>
    /// <param name="code">A stable, machine-readable kind of failure, such as <see cref="ValidationCode"/>.</param>
    /// <param name="message">A human-readable summary, shown to the user as is.</param>
    /// <param name="details">The problems per field, in order; null for none. The error keeps its own copy.</param>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public Error(string code, string message, IEnumerable<ErrorDetail>? details)
        : this(code, message) => _details = Copy(details);

    /// <summary>
    /// The problems per field, in order; empty when the error has none, never null. Setting it with
    /// <c>with { Details = list }</c> keeps a copy of the list, and null means none.
    /// </summary>
    /// <exception cref="ArgumentException">The value set contains null.</exception>
    public IReadOnlyList<ErrorDetail> Details
    {
        get => _details;
        init => _details = Copy(value);
    }

    /// <summary>
    /// The input could not be read: wrong number of arguments or a value of the wrong type. Created with <see cref="Parse"/>; the argument binder returns it with the usage line.
    /// </summary>
    public const string ParseCode = "Parse";

    /// <summary>
    /// The input was read but breaks a rule, typically reported by the request's FluentValidation validators
    /// (<c>AbstractValidator&lt;T&gt;</c>), run by <c>Commandeer.Cqrs</c>. Created with <see cref="Validation"/>; its
    /// <see cref="Details"/> can name each failing field.
    /// </summary>
    public const string ValidationCode = "Validation";

    /// <summary>
    /// Something the request refers to does not exist. Created with <see cref="NotFound"/>; a handler returns it as an expected failure.
    /// </summary>
    public const string NotFoundCode = "NotFound";

    /// <summary>
    /// A fault nobody planned for, such as a request with no registered handler, or an exception from a handler or
    /// behaviour: then the message is "An unexpected error occurred (id 3f2a9c1b)." and the exception is logged under
    /// that id. Created with <see cref="Unexpected"/>.
    /// </summary>
    public const string UnexpectedCode = "Unexpected";

    /// <summary>
    /// The request clashes with the current state, such as a room that is already booked. Created with <see cref="Conflict"/>; a handler returns it as an expected failure (design D12).
    /// </summary>
    public const string ConflictCode = "Conflict";

    /// <summary>
    /// The caller may not do what the request asks. Created with <see cref="Forbidden"/>; a handler returns it as an expected failure, for example when the user lacks a right the request needs.
    /// </summary>
    public const string ForbiddenCode = "Forbidden";

    /// <summary>
    /// The caller cancelled the request before it finished. Created with <see cref="Cancelled"/>; the dispatcher
    /// returns it as "&lt;Request&gt; was cancelled." for the caller's own cancellation, never for a handler's own
    /// timeout, which is <see cref="UnexpectedCode"/>.
    /// </summary>
    public const string CancelledCode = "Cancelled";

    /// <summary>Creates an error with <see cref="ParseCode"/>.</summary>
    /// <param name="message">What could not be read, for the user.</param>
    /// <param name="details">The problems per field, in order; none by default.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public static Error Parse(string message, params ErrorDetail[] details) => new(ParseCode, message, details);

    /// <summary>
    /// Creates an error with <see cref="ValidationCode"/>. <c>Commandeer.Cqrs</c> builds one from the failures of
    /// the request's FluentValidation validators (<c>AbstractValidator&lt;T&gt;</c>), with a detail per failure.
    /// </summary>
    /// <param name="message">Which rule was broken, for the user.</param>
    /// <param name="details">The problems per field, in order; none by default.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public static Error Validation(string message, params ErrorDetail[] details) => new(ValidationCode, message, details);

    /// <summary>Creates an error with <see cref="NotFoundCode"/>.</summary>
    /// <param name="message">What was not found, for the user.</param>
    /// <param name="details">The problems per field, in order; none by default.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public static Error NotFound(string message, params ErrorDetail[] details) => new(NotFoundCode, message, details);

    /// <summary>Creates an error with <see cref="UnexpectedCode"/>.</summary>
    /// <param name="message">What went wrong, for the user.</param>
    /// <param name="details">The problems per field, in order; none by default.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public static Error Unexpected(string message, params ErrorDetail[] details) => new(UnexpectedCode, message, details);

    /// <summary>Creates an error with <see cref="ConflictCode"/>.</summary>
    /// <param name="message">What clashes, for the user.</param>
    /// <param name="details">The problems per field, in order; none by default.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public static Error Conflict(string message, params ErrorDetail[] details) => new(ConflictCode, message, details);

    /// <summary>Creates an error with <see cref="ForbiddenCode"/>.</summary>
    /// <param name="message">What the caller may not do, for the user.</param>
    /// <param name="details">The problems per field, in order; none by default.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public static Error Forbidden(string message, params ErrorDetail[] details) => new(ForbiddenCode, message, details);

    /// <summary>Creates an error with <see cref="CancelledCode"/>.</summary>
    /// <param name="message">What was cancelled, for the user.</param>
    /// <param name="details">The problems per field, in order; none by default.</param>
    /// <returns>A new <see cref="Error"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="details"/> contains null.</exception>
    public static Error Cancelled(string message, params ErrorDetail[] details) => new(CancelledCode, message, details);

    /// <summary>Compares code, message and details in order; the lists themselves need not be the same instance.</summary>
    /// <param name="other">The error to compare with.</param>
    /// <returns><see langword="true"/> when both errors have the same code, message and details.</returns>
    public bool Equals(Error? other) =>
        other is not null
        && Code == other.Code
        && Message == other.Message
        && Details.SequenceEqual(other.Details);

    /// <summary>Combines code, message and every detail, so equal errors have equal hash codes.</summary>
    /// <returns>A hash code that agrees with <see cref="Equals(Error)"/>.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Code);
        hash.Add(Message);
        foreach (var detail in Details)
            hash.Add(detail);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Formats the error as <c>[Code] Message</c>, followed by each detail on its own line, indented two spaces,
    /// as <see cref="ErrorDetail.ToString"/> gives it.
    /// </summary>
    /// <returns>The code in brackets and the message, then one line per detail.</returns>
    public override string ToString() =>
        string.Join(Environment.NewLine, Details.Select(detail => $"  {detail}").Prepend($"[{Code}] {Message}"));

    private static IReadOnlyList<ErrorDetail> Copy(IEnumerable<ErrorDetail>? details)
    {
        var copy = details?.ToArray() ?? [];
        if (Array.IndexOf(copy, null) >= 0)
            throw new ArgumentException("Details cannot contain null.", nameof(details));
        return copy.Length == 0 ? Array.Empty<ErrorDetail>() : Array.AsReadOnly(copy);
    }
}
