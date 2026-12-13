using BookingData;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingApp.Handlers;

/// <summary>Hotels(): every hotel with its number of rooms and its room types.</summary>
public readonly record struct HotelsQuery : IQuery<IReadOnlyList<HotelSummary>>;

public readonly record struct HotelSummary(string Id, string Name, int Rooms, IReadOnlyList<string> RoomTypes);

internal static class HotelErrors
{
    public static Error NotFound(string hotelId) => Error.NotFound($"Hotel {hotelId} not found.");
}

public class HotelsQueryHandler(IDataContext data) : IQueryHandler<HotelsQuery, IReadOnlyList<HotelSummary>>
{
    public Task<Result<IReadOnlyList<HotelSummary>>> HandleAsync(HotelsQuery query, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<HotelSummary> hotels = data.Hotels
            .Select(h => new HotelSummary(h.Id, h.Name, h.Rooms.Count, h.RoomTypes.Select(t => t.Code).ToList()))
            .ToList();

        return Task.FromResult(Result.Success(hotels));
    }
}

/// <summary>RoomTypes(hotelId): the hotel's room types with their rooms, amenities and features.</summary>
public readonly record struct RoomTypesQuery(string HotelId) : IQuery<IReadOnlyList<RoomTypeSummary>>;

public readonly record struct RoomTypeSummary(
    string Code, string Description, int Rooms, IReadOnlyList<string> Amenities, IReadOnlyList<string> Features);

public class RoomTypesQueryHandler(IDataContext data) : IQueryHandler<RoomTypesQuery, IReadOnlyList<RoomTypeSummary>>
{
    public Task<Result<IReadOnlyList<RoomTypeSummary>>> HandleAsync(RoomTypesQuery query, CancellationToken cancellationToken = default)
    {
        var hotel = data.Hotels.FirstOrDefault(h => h.Id == query.HotelId);
        if (hotel is null)
            return Task.FromResult(Result.Failure<IReadOnlyList<RoomTypeSummary>>(HotelErrors.NotFound(query.HotelId)));

        IReadOnlyList<RoomTypeSummary> types = hotel.RoomTypes
            .Select(t => new RoomTypeSummary(t.Code, t.Description, hotel.Rooms.Count(r => r.RoomType == t.Code), t.Amenities, t.Features))
            .ToList();

        return Task.FromResult(Result.Success(types));
    }
}
