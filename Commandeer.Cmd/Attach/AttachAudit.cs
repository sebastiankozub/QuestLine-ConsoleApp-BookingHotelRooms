using Microsoft.Extensions.Logging;

namespace Commandeer.Cmd.Attach;

/// <summary>How a line that came through the attach pipe ended, as the audit event names it (design D32).</summary>
internal enum AttachOutcome
{
    /// <summary>The line ran and its result is a success (<c>Help()</c> and <c>Exit()</c> included).</summary>
    Succeeded,

    /// <summary>The line ran through the session and failed: a failed result, a parse error of a mapped command, an unexpected error.</summary>
    Failed,

    /// <summary>The line named a command that is not mapped (or does not exist); it never reached the session.</summary>
    Unmapped,

    /// <summary>
    /// The request was not one JSON object with a string <c>line</c> (the connection was closed), or its line was empty
    /// or only white space (the connection stays open); it never reached the session.
    /// </summary>
    Refused,
}

/// <summary>
/// The audit of the attach pipe: one structured event per request received, on logger category
/// <see cref="Category"/>, with the fields <c>Line</c>, <c>RequestType</c>, <c>Outcome</c> and <c>DurationMs</c>
/// (design D32). Lines typed into the session directly are not audited. R8 adds the caller.
/// </summary>
/// <param name="logger">The app's logger for <see cref="Category"/>, or a null logger when the app registered no <see cref="ILoggerFactory"/>.</param>
internal sealed class AttachAudit(ILogger logger)
{
    /// <summary>The logger category of the audit events.</summary>
    public const string Category = "Commandeer.Attach";

    private static readonly Action<ILogger, string, string?, string, long, Exception?> Received =
        LoggerMessage.Define<string, string?, string, long>(
            LogLevel.Information,
            new EventId(1, "AttachLine"),
            "Attach line {Line} as {RequestType}: {Outcome} in {DurationMs} ms");

    /// <summary>Writes the event for one request.</summary>
    /// <param name="line">The line received, or the raw request when it was not one.</param>
    /// <param name="requestType">The type the line became; null when it became none.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="duration">From reading the request to answering it.</param>
    public void Write(string line, Type? requestType, AttachOutcome outcome, TimeSpan duration) =>
        Received(logger, line, requestType?.Name, outcome.ToString(), (long)duration.TotalMilliseconds, null);
}
