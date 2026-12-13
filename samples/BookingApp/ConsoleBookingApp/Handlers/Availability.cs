using BookingApp.Service;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Commands;

namespace ConsoleBookingApp.Handlers;

/// <summary>Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType): free rooms per day.</summary>
[ConsoleCommand(Usage = "Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType)")]
public record AvailabilityQuery(string HotelId, DateRange Period, string RoomType) : IQuery<AvailabilityResponse>;

public record AvailabilityResponse(IReadOnlyList<RoomAvaialabilityServiceResult> Days);

public class AvailabilityQueryValidator : IValidator<AvailabilityQuery>
{
    public Result Validate(AvailabilityQuery query) => BookingRules.Identifiers(query.HotelId, query.RoomType);
}

public class AvailabilityQueryHandler(IRoomAvailabilityService roomAvailabilityService)
    : IQueryHandler<AvailabilityQuery, AvailabilityResponse>
{
    public async Task<Result<AvailabilityResponse>> HandleAsync(
        AvailabilityQuery query, CancellationToken cancellationToken = default)
    {
        var result = await roomAvailabilityService.GetRoomAvailabilityByRoomType(
            query.HotelId, (query.Period.From, query.Period.To), query.RoomType);

        return result.Map(x => new AvailabilityResponse(x.ToList()));
    }
}
