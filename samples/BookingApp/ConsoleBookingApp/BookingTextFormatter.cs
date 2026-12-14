using BookingApp.Service;
using ConsoleBookingApp.Handlers;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingApp;

/// <summary>
/// The booking app's own text for each outcome, written to the console by a <see cref="TextSink"/>. The banner
/// and prompt before each line are the console host's (<see cref="ConsoleHostOptions.Prompt"/>), see <see cref="Banner"/>.
/// </summary>
internal sealed class BookingTextFormatter : IOutputFormatter
{
    /// <summary>Shown before every prompt.</summary>
    public static readonly string Banner = Lines(
        "CONSOLE BOOKING APP",
        "-------------------",
        "Type Help() for quick help or use favorite known command!",
        "");

    /// <summary>
    /// The text for one outcome: a failure (of any kind, an exit included) with its error, the closing message
    /// for an exit, the command names for help, and the handler's value for a result.
    /// </summary>
    /// <param name="outcome">What a line led to.</param>
    /// <returns>The text, without a trailing newline; empty for an outcome with nothing to show.</returns>
    public string Format(SessionOutcome outcome) => outcome.Kind switch
    {
        // first, so that an output that failed to write the exit still says so
        _ when outcome.Result.IsFailure => Failure(outcome.Line, outcome.Result.Error),
        OutcomeKind.Exit => string.Join(Environment.NewLine,
            $"Command: [{outcome.Line}] executed succesfully.", "", "Message: ", "",
            "Exit() command received. Application is closing...", ""),
        OutcomeKind.Help => Success(outcome.Line,
            "Available commands:" + Environment.NewLine + Lines(((IReadOnlyList<CommandInfo>)outcome.Result.Value).Select(c => $"{c.Name}()"))),
        OutcomeKind.Result => Success(outcome.Line, Describe(outcome.Request!, outcome.Result.Value)),
        _ => string.Empty,
    };

    private static string Failure(string line, Error error)
    {
        var message = error.Code is ConsoleCommands.UnknownCommandCode or ConsoleCommands.InvalidFormatCode
            ? $"{error.Message} Try Help() to check for existing commands."
            : error.ToString();

        return $"Failed to execute given command  [{line}]" + Environment.NewLine + $"Error message: {message}";
    }

    // the text goes out with one more newline (TextSink): a blank line after the header and after the result
    private static string Success(string line, string text)
    {
        var done = $"Command: [{line}] executed succesfully." + Environment.NewLine;

        return text.Length == 0
            ? done
            : done + Environment.NewLine + "Command result: " + Environment.NewLine + Environment.NewLine + text + Environment.NewLine;
    }

    private static string Describe(object request, object response) => (request, response) switch
    {
        (_, SearchResponse search) => Periods(search.Periods),
        (_, AvailabilityResponse availability) =>
            Lines(availability.Days.Select(a => $"{a.Day:yyyyMMdd} - {a.RoomAvailabilityCount}")),
        (_, IReadOnlyList<HotelSummary> hotels) =>
            Lines(hotels.Select(h => $"{h.Id} {h.Name}: {h.Rooms} rooms ({string.Join(", ", h.RoomTypes)})")),
        (_, IReadOnlyList<RoomTypeSummary> types) =>
            Lines(types.Select(t => $"{t.Code} {t.Description}: {t.Rooms} rooms; {string.Join(", ", t.Amenities)}; {string.Join(", ", t.Features)}")),
        (_, IReadOnlyList<BookingSummary> bookings) =>
            Lines(bookings.Select(b => $"{b.Arrival:yyyyMMdd} - {b.Departure:yyyyMMdd} {b.RoomType} {b.RoomRate}".TrimEnd())),
        (SaveCommand, _) => "Saved",
        (_, Unit) => "OK",
        (_, string[] lines) => Lines(lines),
        _ => response.ToString() ?? string.Empty,
    };

    private static string Lines(params string[] lines) => Lines(lines.AsEnumerable());

    private static string Lines(IEnumerable<string> lines) => string.Concat(lines.Select(line => line + Environment.NewLine));

    /// <summary>"(from - to,count)," for each period with free rooms, one blank line for each sold out gap.</summary>
    private static string Periods(IReadOnlyList<RoomAvaialabilityServiceResult> roomAvailabilities)
    {
        var lines = new List<string>();
        var emptyLineAdded = false;

        for (var i = 0; i < roomAvailabilities.Count;)
        {
            var period = roomAvailabilities[i];

            if (period.RoomAvailabilityCount > 0)
            {
                if (period.SameCountPeriod == 1)
                {
                    lines.Add($"({period.Day:yyyyMMdd},{period.RoomAvailabilityCount}),");
                    i += 1;
                }
                else
                {
                    var lastDay = period.Day.AddDays((int)period.SameCountPeriod - 1);
                    lines.Add($"({period.Day:yyyyMMdd} - {lastDay:yyyyMMdd},{period.RoomAvailabilityCount}),");
                    i += (int)period.SameCountPeriod;
                }

                emptyLineAdded = false;
            }
            else
            {
                if (!emptyLineAdded)
                {
                    lines.Add("");
                    emptyLineAdded = true;
                }

                i += 1;
            }
        }

        return Lines(lines);
    }
}
