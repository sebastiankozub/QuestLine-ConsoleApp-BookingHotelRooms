using BookingApp.Service;
using Commandeer.Cqrs.Abstractions;
using FluentValidation;

namespace ConsoleBookingApp.Handlers;

/// <summary>Search(hotelId, daysAhead, roomType): room availability for the next days, as aggregated periods.</summary>
public record SearchQuery(string HotelId, int DaysAhead, string RoomType) : IQuery<SearchResponse>;

public record SearchResponse(IReadOnlyList<RoomAvailabilityServiceResult> Periods);

/// <summary>Search's rules: a day count from 1 to 9999 and the shared <see cref="BookingRules{T}"/>.</summary>
public sealed class SearchQueryValidator : AbstractValidator<SearchQuery>
{
    /// <summary>Declares the day-count rule and includes the shared identifier rules.</summary>
    public SearchQueryValidator()
    {
        RuleFor(q => q.DaysAhead).InclusiveBetween(1, 9999)
            .WithMessage("daysAhead must be a whole number between 1 and 9999. Use the Availability command for past dates.");
        Include(new BookingRules<SearchQuery>(q => q.HotelId, q => q.RoomType));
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
