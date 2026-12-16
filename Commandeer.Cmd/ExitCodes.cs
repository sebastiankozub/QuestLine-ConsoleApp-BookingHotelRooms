using System.Text.Json;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd;

/// <summary>
/// The exit codes of a <c>-p</c> run and of the <c>-r</c> client (design 6.3, D27): 0, 1, 2 and 70 from each
/// <see cref="SessionOutcome"/> (<see cref="From"/>) or each reply of the running app (<see cref="FromReply"/>), 64 for
/// misused switches, 130 for a run stopped with Ctrl+C. 64 and 70 come from the sysexits list, 130 from the shells'
/// convention for SIGINT (design D37).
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

    /// <summary>
    /// Ctrl+C stopped the run: a <c>-p</c> run cancelled its line and ran no more, even with <c>--continue</c>, or the
    /// <c>-r</c> client stopped waiting while the line ran on in the app (design D37).
    /// </summary>
    public const int Interrupted = 130;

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

    /// <summary>
    /// The exit code one reply of the attach pipe stands for, read from its JSON (<see cref="JsonFormatter"/>): the same
    /// mapping as <see cref="From"/>, so <c>-p</c> and <c>-r</c> give a line the same code.
    /// </summary>
    /// <param name="reply">One line of the JSON standard.</param>
    /// <returns>
    /// <see cref="ParseError"/> for <c>"kind":"parseError"</c>; for an <c>error</c>, <see cref="Unexpected"/> when its
    /// code is <see cref="Error.UnexpectedCode"/> and <see cref="Failed"/> otherwise; <see cref="Success"/> without an
    /// error. A reply that is not a JSON object is <see cref="Unexpected"/>.
    /// </returns>
    public static int FromReply(string reply)
    {
        try
        {
            using var json = JsonDocument.Parse(reply);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Unexpected;

            if (root.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "parseError")
                return ParseError;

            if (!root.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
                return Success;

            return error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
                && code.GetString() == Error.UnexpectedCode
                ? Unexpected
                : Failed;
        }
        catch (JsonException)
        {
            return Unexpected;
        }
    }
}
