using BookingApp.Service;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Commands;
using FluentValidation;

namespace ConsoleBookingApp.Handlers;

/// <summary>Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType): free rooms per day.</summary>
[ConsoleCommand(Usage = "Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType)")]
public record AvailabilityQuery(string HotelId, DateRange Period, string RoomType) : IQuery<AvailabilityResponse>;

public record AvailabilityResponse(IReadOnlyList<RoomAvailabilityServiceResult> Days);

/// <summary>Availability's rules: only the shared <see cref="BookingRules{T}"/>; past periods are allowed.</summary>
public sealed class AvailabilityQueryValidator : AbstractValidator<AvailabilityQuery>
{
    /// <summary>Includes the shared identifier rules; there is no rule of its own.</summary>
    public AvailabilityQueryValidator() =>
        Include(new BookingRules<AvailabilityQuery>(q => q.HotelId, q => q.RoomType));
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
