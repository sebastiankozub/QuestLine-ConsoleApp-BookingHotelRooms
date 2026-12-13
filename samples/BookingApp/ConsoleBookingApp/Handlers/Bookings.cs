using BookingData;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingApp.Handlers;

/// <summary>Bookings(hotelId, roomType?): the hotel's bookings by arrival, optionally of one room type.</summary>
public readonly record struct BookingsQuery(string HotelId, string? RoomType = null) : IQuery<IReadOnlyList<BookingSummary>>;

public readonly record struct BookingSummary(DateOnly Arrival, DateOnly Departure, string RoomType, string? RoomRate);

public class BookingsQueryHandler(IDataContext data) : IQueryHandler<BookingsQuery, IReadOnlyList<BookingSummary>>
{
    public Task<Result<IReadOnlyList<BookingSummary>>> HandleAsync(BookingsQuery query, CancellationToken cancellationToken = default)
    {
        if (data.Hotels.All(h => h.Id != query.HotelId))
            return Task.FromResult(Result.Failure<IReadOnlyList<BookingSummary>>(HotelErrors.NotFound(query.HotelId)));

        var roomType = query.RoomType;
        IReadOnlyList<BookingSummary> bookings = data.Bookings
            .Where(b => b.HotelId == query.HotelId && (roomType is null || b.RoomType == roomType))
            .OrderBy(b => b.Arrival)
            .Select(b => new BookingSummary(b.Arrival, b.Departure, b.RoomType, b.RoomRate))
            .ToList();

        return Task.FromResult(Result.Success(bookings));
    }
}
