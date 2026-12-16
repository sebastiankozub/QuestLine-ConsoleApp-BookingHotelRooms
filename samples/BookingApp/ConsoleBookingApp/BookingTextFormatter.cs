using BookingApp.Service;
using ConsoleBookingApp.Handlers;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using ConsoleBookingApp.Configuration;
using Microsoft.Extensions.Options;

namespace ConsoleBookingApp;

/// <summary>
/// The booking app's own text for each outcome, written to the console by a <see cref="TextSink"/>: <c>✓</c> and the
/// value for a success (a short value on the same line, a table or list on the lines below), <c>✗</c> and the error
/// for a failure, nothing on exit. <see cref="BookingConsole"/> attaches it and writes <see cref="Banner"/> once.
/// </summary>
/// <param name="options">The user interface settings; their command aliases are shown next to each command in help.
/// None when null.</param>
internal sealed class BookingTextFormatter(IOptions<UserInterfaceOptions>? options = null) : IOutputFormatter
{
    private const string Done = "✓";
    private const string Failed = "✗";

    private readonly IReadOnlyDictionary<string, string> _aliases =
        new Dictionary<string, string>(options?.Value.CommandsAliases ?? []);

    /// <summary>Written once, before the first prompt.</summary>
    public static readonly string Banner = Lines(
        "CONSOLE BOOKING APP",
        "-------------------",
        "Type Help() for the commands.",
        "");

    /// <summary>
    /// The text for one outcome: a failure (of any kind, an exit included) with its error, nothing for an exit, the
    /// commands with usage and alias for help, and the handler's value for a result.
    /// </summary>
    /// <param name="outcome">What a line led to.</param>
    /// <returns>The text, without a trailing newline; empty for an outcome with nothing to show.</returns>
    public string Format(SessionOutcome outcome) => outcome.Kind switch
    {
        // first, so that an output that failed to write the exit still says so
        _ when outcome.Result.IsFailure => Failure(outcome.Result.Error),
        OutcomeKind.Help => Block(Help((IReadOnlyList<CommandInfo>)outcome.Result.Value)),
        OutcomeKind.Result => Describe(outcome.Request!, outcome.Result.Value),
        _ => string.Empty,
    };

    private static string Failure(Error error) =>
        error.Code is ConsoleCommands.UnknownCommandCode or ConsoleCommands.InvalidFormatCode
            ? $"{Failed} {error.Message} Try Help()."
            : $"{Failed} {error}";

    // a short value goes after the check mark
    private static string Inline(string text) => $"{Done} {text}";

    // lines and tables go below it
    private static string Block(string text)
    {
        text = text.TrimEnd('\r', '\n');
        return text.Length == 0 ? Done : Done + Environment.NewLine + text;
    }

    private string Help(IReadOnlyList<CommandInfo> commands) => TextTable.Of(
        commands.Select(c => (IReadOnlyList<string>)[c.Usage, _aliases.TryGetValue(c.Name, out var alias) ? alias : ""])
            .Prepend(["Usage", "Alias"]));

    private static string Describe(object request, object response) => (request, response) switch
    {
        (_, SearchResponse search) => Block(Periods(search.Periods)),
        (_, AvailabilityResponse availability) =>
            Block(Lines(availability.Days.Select(a => $"{a.Day:yyyyMMdd}  {a.RoomAvailabilityCount}"))),
        (_, IReadOnlyList<HotelSummary> hotels) => Table(hotels, ["Id", "Name", "Rooms", "Types"],
            h => [h.Id, h.Name, $"{h.Rooms}", string.Join(", ", h.RoomTypes)]),
        (_, IReadOnlyList<RoomTypeSummary> types) => Table(types, ["Code", "Description", "Rooms", "Amenities", "Features"],
            t => [t.Code, t.Description, $"{t.Rooms}", string.Join(", ", t.Amenities), string.Join(", ", t.Features)]),
        (_, IReadOnlyList<BookingSummary> bookings) => Table(bookings, ["Arrival", "Departure", "Type", "Rate"],
            b => [$"{b.Arrival:yyyyMMdd}", $"{b.Departure:yyyyMMdd}", b.RoomType, b.RoomRate ?? ""]),
        (SaveCommand, _) => Inline("Saved"),
        (_, Unit) => Done,
        (_, string[] lines) => Block(Lines(lines)),
        _ => Inline(response.ToString() ?? string.Empty),
    };

    private static string Table<T>(IReadOnlyList<T> items, IReadOnlyList<string> header, Func<T, IReadOnlyList<string>> row) =>
        items.Count == 0 ? Inline("none") : Block(TextTable.Of(items.Select(row).Prepend(header)));

    private static string Lines(params string[] lines) => Lines(lines.AsEnumerable());

    private static string Lines(IEnumerable<string> lines) => string.Concat(lines.Select(line => line + Environment.NewLine));

    /// <summary>"(from - to,count)," for each period with free rooms, one blank line for each sold out gap.</summary>
    private static string Periods(IReadOnlyList<RoomAvailabilityServiceResult> roomAvailabilities)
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
