using Microsoft.Extensions.Logging;

namespace Commandeer.Cmd.Attach;

/// <summary>How a line that came through the attach pipe ended, as the audit event names it (design D32).</summary>
internal enum AttachOutcome
{
    /// <summary>The line ran and its result is a success (<c>Help()</c> and <c>Exit()</c> included).</summary>
    Succeeded,

    /// <summary>
    /// The line ran through the session and failed: a failed result, a parse error of a mapped command, an unexpected
    /// error; or it was running when the session closed, so its client got no reply.
    /// </summary>
    Failed,

    /// <summary>The line named a command that is not mapped (or does not exist); it never reached the session.</summary>
    Unmapped,

    /// <summary>The caller could not be identified; the line never reached the session.</summary>
    Anonymous,

    /// <summary>
    /// The line never ran: the request was not one JSON object with a string <c>line</c>, carried a <c>token</c>, had an
    /// empty line, its caller failed a check of the mapping (<see cref="AttachRequestBuilder.Require"/>), or the session
    /// closed while it waited for its turn.
    /// </summary>
    Refused,

    /// <summary>The request was longer than <see cref="AttachOptions.MaxLineLength"/>; the connection was closed.</summary>
    TooLong,

    /// <summary>
    /// The request did not arrive, or its line did not start running, within <see cref="AttachOptions.LineTimeout"/>; the
    /// connection was closed.
    /// </summary>
    TimedOut,
}

/// <summary>
/// The audit of the attach pipe: one structured event per request received, refused ones included, on logger category
/// <see cref="Category"/>, with the fields <c>Caller</c>, <c>Line</c>, <c>RequestType</c>, <c>Outcome</c> and
/// <c>DurationMs</c> (design D32). Lines typed into the session directly are not audited.
/// </summary>
/// <param name="logger">The app's logger for <see cref="Category"/>, or a null logger when the app registered no <see cref="ILoggerFactory"/>.</param>
internal sealed class AttachAudit(ILogger logger)
{
    /// <summary>The logger category of the audit events.</summary>
    public const string Category = "Commandeer.Attach";

    private static readonly Action<ILogger, string?, string, string?, string, long, Exception?> Received =
        LoggerMessage.Define<string?, string, string?, string, long>(
            LogLevel.Information,
            new EventId(1, "AttachLine"),
            "Attach line from {Caller}: {Line} as {RequestType}: {Outcome} in {DurationMs} ms");

    /// <summary>Writes the event for one request.</summary>
    /// <param name="caller">The caller's name; null when it could not be identified.</param>
    /// <param name="line">The line received, or the raw request when it was not one (cut to the limit when too long).</param>
    /// <param name="requestType">The type the line became; null when it became none.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="duration">From reading the request to answering it.</param>
    public void Write(string? caller, string line, Type? requestType, AttachOutcome outcome, TimeSpan duration) =>
        Received(logger, caller, line, requestType?.Name, outcome.ToString(), (long)duration.TotalMilliseconds, null);
}
