using BookingApp.Service;
using ConsoleBookingApp.Configuration;
using ConsoleBookingApp.Handlers;
using QuickConsole;
using QuickConsole.Abstractions;

namespace ConsoleBookingApp;

/// <summary>The booking app's side of the console: it sends the requests and shows everything the user sees.</summary>
internal sealed class BookingShell(IDispatcher dispatcher, TextWriter output, UserInterfaceOptions userInterface) : IConsoleShell
{
    public void ShowPrompt()
    {
        output.WriteLine("CONSOLE BOOKING APP");
        output.WriteLine("-------------------");
        output.WriteLine("Type Help() for quick help or use favorite known command!");
        output.WriteLine();
        output.Write(userInterface.CommandPrompt);
    }

    public async Task ExecuteAsync(string line, object request)
    {
        var result = await dispatcher.SendAsync(request);

        if (result.IsFailure)
            ShowError(line, result.Error);
        else
            ShowSuccess(line, Describe(request, result.Value));
    }

    public void ShowHelp(string line, IReadOnlyList<CommandInfo> commands) =>
        ShowSuccess(line, "Available commands:" + Environment.NewLine + Lines(commands.Select(c => $"{c.Name}()")));

    public void ShowExit(string line)
    {
        output.WriteLine($"Command: [{line}] executed succesfully." + Environment.NewLine);
        output.WriteLine("Message: " + Environment.NewLine);
        output.WriteLine("Exit() command received. Application is closing..." + Environment.NewLine);
    }

    public void ShowError(string line, Error error)
    {
        var message = error.Code is ConsoleCommands.UnknownCommandCode or ConsoleCommands.InvalidFormatCode
            ? $"{error.Message} Try Help() to check for existing commands."
            : error.ToString();

        output.WriteLine($"Failed to execute given command  [{line}]");
        output.WriteLine($"Error message: {message}");
    }

    private void ShowSuccess(string line, string text)
    {
        output.WriteLine($"Command: [{line}] executed succesfully." + Environment.NewLine);

        if (text.Length == 0)
            return;

        output.WriteLine("Command result: " + Environment.NewLine);
        output.WriteLine(text + Environment.NewLine);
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
