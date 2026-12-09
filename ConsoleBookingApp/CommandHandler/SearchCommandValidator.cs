using QuickConsole.Abstractions;

namespace ConsoleBookingApp.CommandHandler;

public class SearchCommandValidator
{
    public const string Usage = "Usage: Search(hotelId, daysAhead, roomType)";

    public static Result Validate(string hotelId, (DateOnly from, DateOnly to) availabilityPerdiod, string roomType)
    {
        var identifiers = CommandInputRules.ValidateIdentifiers(hotelId, roomType);
        if (identifiers.IsFailure)
            return identifiers;

        if (availabilityPerdiod.to < availabilityPerdiod.from)
            return Error.Validation("The end of the period cannot be before its start.");

        if (availabilityPerdiod.from < GetTommorowUtcDateOnly())
            return Error.Validation("Search can only start from tomorrow (UTC) onwards.");

        return Result.Success();
    }

    public static Result<(string hotelId, (DateOnly from, DateOnly to) availabitlityPeriod, string roomType)> Parse(string[] parameters)
    {
        parameters = parameters.Select(p => p.Trim()).ToArray();

        if (parameters.Length != 3 || parameters.Any(p => string.IsNullOrEmpty(p)))
            return Error.Parse($"Expected 3 non-empty parameters. {Usage}");

        var hotelId = parameters[0];
        var roomType = parameters[2];
        var days = parameters[1];

        if (days.Length >= 5 || !int.TryParse(days, out var numberOfDaysAhead))
            return Error.Parse($"daysAhead must be a whole number between 1 and 9999. {Usage}");

        if (numberOfDaysAhead < 1)
            return Error.Parse("You cannot search for a room availability in the past. Use a positive number of days ahead or use the Availability command.");

        DateOnly from = GetTommorowUtcDateOnly();
        DateOnly to = from.AddDays(numberOfDaysAhead - 1);

        if (from > to)
            (from, to) = (to, from);

        return (hotelId, (from, to), roomType);
    }

    public static DateOnly GetTommorowUtcDateOnly()
    {
        return DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));
    }
}
