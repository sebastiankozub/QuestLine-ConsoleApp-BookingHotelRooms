using BookingApp.Service;
using QuickConsole.Abstractions;
using QuickConsole.Commands;

namespace ConsoleBookingApp.Handlers;

/// <summary>Search(hotelId, daysAhead, roomType): room availability for the next days, as aggregated periods.</summary>
public record SearchQuery(string HotelId, int DaysAhead, string RoomType)
    : IQuery<IReadOnlyList<RoomAvaialabilityServiceResult>>;

public class SearchQueryValidator : IValidator<SearchQuery>
{
    public Result Validate(SearchQuery query)
    {
        if (query.DaysAhead is < 1 or > 9999)
            return Error.Validation("daysAhead must be a whole number between 1 and 9999. Use the Availability command for past dates.");

        return BookingRules.Identifiers(query.HotelId, query.RoomType);
    }
}

public class SearchQueryHandler(IRoomAvailabilityService roomAvailabilityService)
    : IQueryHandler<SearchQuery, IReadOnlyList<RoomAvaialabilityServiceResult>>
{
    public async Task<Result<IReadOnlyList<RoomAvaialabilityServiceResult>>> HandleAsync(
        SearchQuery query, CancellationToken cancellationToken = default)
    {
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));

        var result = await roomAvailabilityService.GetRoomAvailabilityByRoomType(
            query.HotelId, (tomorrow, tomorrow.AddDays(query.DaysAhead - 1)), query.RoomType, aggregated: true);

        return result.Map<IReadOnlyList<RoomAvaialabilityServiceResult>>(x => x.ToList());
    }
}

public class SearchResultFormatter : IResultFormatter<SearchQuery, IReadOnlyList<RoomAvaialabilityServiceResult>>
{
    public string Format(SearchQuery query, IReadOnlyList<RoomAvaialabilityServiceResult> roomAvailabilities)
    {
        var lines = new List<string>();
        var emptyLineAdded = false;

        for (int i = 0; i < roomAvailabilities.Count;)
        {
            var roomAvailability = roomAvailabilities[i];

            if (roomAvailability.RoomAvailabilityCount > 0)
            {
                if (roomAvailability.SameCountPeriod == 1)
                {
                    lines.Add($"({roomAvailability.Day:yyyyMMdd},{roomAvailability.RoomAvailabilityCount}),");
                    i += 1;
                }
                else
                {
                    lines.Add($"({roomAvailability.Day:yyyyMMdd} - {roomAvailability.Day.AddDays((int)roomAvailability.SameCountPeriod - 1):yyyyMMdd},{roomAvailability.RoomAvailabilityCount}),");
                    i += (int)roomAvailability.SameCountPeriod;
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

        return string.Concat(lines.Select(line => line + Environment.NewLine));
    }
}
