using QuickConsole.Abstractions;

namespace ConsoleBookingApp.CommandHandler;

public class AvailabilityCommandValidator
{
    public const string Usage = "Usage: Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType)";

    public static Result<(string hotelId, (DateOnly from, DateOnly to) availabitlityPeriod, string roomType)> Parse(string[] parameters)
    {
        parameters = parameters.Select(p => p.Trim()).ToArray();

        if (parameters.Length != 3 || parameters.Any(p => string.IsNullOrEmpty(p)))
            return Error.Parse($"Expected 3 non-empty parameters. {Usage}");

        var hotelId = parameters[0];
        var roomType = parameters[2];
        var date = parameters[1];

        DateOnly from;
        DateOnly to;

        if (date.Length == 8)
        {
            if (!DateOnly.TryParseExact(date, "yyyyMMdd", out var singleDate))
                return Error.Parse($"'{date}' is not a valid date. {Usage}");

            from = to = singleDate;
        }
        else if (date.Length >= 17)
        {
            var dateRange = date.Split('-').Select(x => x.Trim()).ToArray();

            if (dateRange.Length != 2 || dateRange.Any(d => d.Length != 8))
                return Error.Parse($"'{date}' is not a valid date range. {Usage}");

            if (!DateOnly.TryParseExact(dateRange[0], "yyyyMMdd", out from)
                || !DateOnly.TryParseExact(dateRange[1], "yyyyMMdd", out to))
                return Error.Parse($"'{date}' is not a valid date range. {Usage}");
        }
        else
            return Error.Parse($"'{date}' is not a valid date or date range. {Usage}");

        if (from > to)
            (from, to) = (to, from);

        return (hotelId, (from, to), roomType);
    }

    public static Result Validate(string hotelId, (DateOnly from, DateOnly to) availabilityPerdiod, string roomType)
    {
        var identifiers = CommandInputRules.ValidateIdentifiers(hotelId, roomType);
        if (identifiers.IsFailure)
            return identifiers;

        //if (availabilityPerdiod.from < DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1) || let search for historical data
        if (availabilityPerdiod.to < availabilityPerdiod.from)
            return Error.Validation("The end of the period cannot be before its start.");

        return Result.Success();
    }
}
