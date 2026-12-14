using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd;

/// <summary>
/// The exit codes of a <c>-p</c> run (design 6.3, D27): 0, 1, 2 and 70 from each <see cref="SessionOutcome"/>, 64 for
/// misused switches. 64 and 70 come from the sysexits list.
/// </summary>
internal static class ExitCodes
{
    /// <summary>Every line succeeded, or was <c>Help()</c>, <c>Exit()</c> or blank.</summary>
    public const int Success = 0;

    /// <summary>A handler or validator returned a failed result other than <see cref="Error.UnexpectedCode"/>.</summary>
    public const int Failed = 1;

    /// <summary>A line did not become a request.</summary>
    public const int ParseError = 2;

    /// <summary>Commandeer's own switches were misused; nothing was built.</summary>
    public const int Usage = 64;

    /// <summary>An unexpected failure, such as a handler that threw (<see cref="Error.UnexpectedCode"/>).</summary>
    public const int Unexpected = 70;

    /// <summary>The exit code one line's outcome stands for.</summary>
    /// <param name="outcome">What the line led to.</param>
    /// <returns><see cref="ParseError"/>, <see cref="Unexpected"/>, <see cref="Failed"/> or <see cref="Success"/>.</returns>
    public static int From(SessionOutcome outcome) => outcome switch
    {
        { Kind: OutcomeKind.ParseError } => ParseError,
        { Result.IsSuccess: true } => Success,
        { Result.Error.Code: Error.UnexpectedCode } => Unexpected,
        _ => Failed,
    };
}
