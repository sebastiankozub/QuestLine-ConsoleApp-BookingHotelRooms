using BookingApp.Service;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingApp.Handlers;

/// <summary>Search(hotelId, daysAhead, roomType): room availability for the next days, as aggregated periods.</summary>
public record SearchQuery(string HotelId, int DaysAhead, string RoomType) : IQuery<SearchResponse>;

public record SearchResponse(IReadOnlyList<RoomAvailabilityServiceResult> Periods);

public class SearchQueryValidator : IValidator<SearchQuery>
{
    public Result Validate(SearchQuery query)
    {
        if (query.DaysAhead is < 1 or > 9999)
            return Error.Validation("daysAhead must be a whole number between 1 and 9999. Use the Availability command for past dates.");

        return BookingRules.Identifiers(query.HotelId, query.RoomType);
    }
}

/// <summary>Searches from tomorrow in the user's local date, as <paramref name="time"/> gives it.</summary>
public class SearchQueryHandler(IRoomAvailabilityService roomAvailabilityService, TimeProvider time)
    : IQueryHandler<SearchQuery, SearchResponse>
{
    public async Task<Result<SearchResponse>> HandleAsync(
        SearchQuery query, CancellationToken cancellationToken = default)
    {
        var tomorrow = DateOnly.FromDateTime(time.GetLocalNow().DateTime).AddDays(1);

        var result = await roomAvailabilityService.GetRoomAvailabilityByRoomType(
            query.HotelId, (tomorrow, tomorrow.AddDays(query.DaysAhead - 1)), query.RoomType, aggregated: true);

        return result.Map(x => new SearchResponse(x.ToList()));
    }
}
