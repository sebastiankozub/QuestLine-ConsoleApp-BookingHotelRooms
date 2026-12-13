using BookingApp.Service;
using QuickConsole.Abstractions;
using QuickConsole.Commands;

namespace ConsoleBookingApp.Handlers;

/// <summary>Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType): free rooms per day.</summary>
[ConsoleCommand(Usage = "Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType)")]
public record AvailabilityQuery(string HotelId, DateRange Period, string RoomType)
    : IQuery<IReadOnlyList<RoomAvaialabilityServiceResult>>;

public class AvailabilityQueryValidator : IValidator<AvailabilityQuery>
{
    public Result Validate(AvailabilityQuery query) => BookingRules.Identifiers(query.HotelId, query.RoomType);
}

public class AvailabilityQueryHandler(IRoomAvailabilityService roomAvailabilityService)
    : IQueryHandler<AvailabilityQuery, IReadOnlyList<RoomAvaialabilityServiceResult>>
{
    public async Task<Result<IReadOnlyList<RoomAvaialabilityServiceResult>>> HandleAsync(
        AvailabilityQuery query, CancellationToken cancellationToken = default)
    {
        var result = await roomAvailabilityService.GetRoomAvailabilityByRoomType(
            query.HotelId, (query.Period.From, query.Period.To), query.RoomType);

        return result.Map<IReadOnlyList<RoomAvaialabilityServiceResult>>(x => x.ToList());
    }
}

public class AvailabilityResultFormatter : IResultFormatter<AvailabilityQuery, IReadOnlyList<RoomAvaialabilityServiceResult>>
{
    public string Format(AvailabilityQuery query, IReadOnlyList<RoomAvaialabilityServiceResult> roomAvailabilities) =>
        string.Concat(roomAvailabilities.Select(a => $"{a.Day:yyyyMMdd} - {a.RoomAvailabilityCount}{Environment.NewLine}"));
}
