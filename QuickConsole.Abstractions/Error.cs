namespace QuickConsole.Abstractions;

/// <summary>
/// Describes why an operation failed. <see cref="Code"/> is stable and machine readable,
/// <see cref="Message"/> is meant for the user.
/// </summary>
public sealed record Error(string Code, string Message)
{
    public const string ParseCode = "Parse";
    public const string ValidationCode = "Validation";
    public const string NotFoundCode = "NotFound";
    public const string UnexpectedCode = "Unexpected";

    public static Error Parse(string message) => new(ParseCode, message);
    public static Error Validation(string message) => new(ValidationCode, message);
    public static Error NotFound(string message) => new(NotFoundCode, message);
    public static Error Unexpected(string message) => new(UnexpectedCode, message);

    public override string ToString() => $"[{Code}] {Message}";
}
