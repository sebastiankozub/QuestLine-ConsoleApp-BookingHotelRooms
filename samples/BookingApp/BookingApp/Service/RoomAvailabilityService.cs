using BookingData;
using Commandeer.Cqrs.Abstractions;
using System.Collections.ObjectModel;

namespace BookingApp.Service;

public class RoomAvailabilityService(IDataContext dataContext) : BookingAppService(dataContext), IRoomAvailabilityService
{
    public async Task<Result<IEnumerable<RoomAvailabilityServiceResult>>> GetRoomAvailabilityByRoomType(string hotelId, (DateOnly from, DateOnly to) availabilityPeriod, string roomType, bool aggregated = false)
    {
        var bookings = _dataContext.Bookings;
        var hotels = _dataContext.Hotels;

        return await Task.Run<Result<IEnumerable<RoomAvailabilityServiceResult>>>(() =>
        {
            var hotel = hotels.SingleOrDefault(hotel => hotel.Id == hotelId);
            if (hotel is null)
                return Error.NotFound($"Hotel with given id {hotelId} not found");

            var roomsOfGivenType = hotel.Rooms.Count(room => room.RoomType == roomType);
            if (roomsOfGivenType == 0)
                return Error.NotFound($"Hotel with given id {hotelId} does not offer any room of type {roomType}");

            var dates = ListOfDates(availabilityPeriod.from, availabilityPeriod.to);

            var bookingsByDay = dates.Select(date => new
            {
                Date = date,
                BookingCount = bookings
                    .Where(b => b.RoomType == roomType && b.HotelId == hotelId && b.Arrival <= date && b.Departure >= date)
                    .Count()
            });

            var hotelAvailabilityPerDay = Enumerable.Repeat(roomsOfGivenType, dates.Count);

            var roomAvailability = hotelAvailabilityPerDay
                .Zip(bookingsByDay, (a, b) => new RoomAvailabilityServiceResult(b.Date, 1, a - b.BookingCount));

            return Result.Success<IEnumerable<RoomAvailabilityServiceResult>>(
                aggregated ? AggregateAvailabilityByDate(roomAvailability) : roomAvailability);
        });
    }

    public static ReadOnlyCollection<DateOnly> ListOfDates(DateOnly from, DateOnly to)
    {
        var days = new List<DateOnly>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            days.Add(day);
        }
        return new ReadOnlyCollection<DateOnly>(days);
    }

    public static ReadOnlyCollection<DateOnly> ListOfDates(DateOnly from, int daysCount)
    {
        return new ReadOnlyCollection<DateOnly>(Enumerable.Range(0, daysCount)
            .Select(offset => from.AddDays(offset))
            .ToList());
    }

    private static List<RoomAvailabilityServiceResult> AggregateAvailabilityByDate(IEnumerable<RoomAvailabilityServiceResult> roomAvailability)
    {
        return roomAvailability.Aggregate(new List<RoomAvailabilityServiceResult>(), (acc, current) =>
        {
            if (acc.Count == 0 || acc.Last().RoomAvailabilityCount != current.RoomAvailabilityCount)
            {
                acc.Add(current);
            }
            else
            {
                var lastAdded = acc.Last();
                var sameCountPeriod = lastAdded.SameCountPeriod;
                sameCountPeriod++;

                RoomAvailabilityServiceResult roomAvailabilityServiceResult = new ();

                for (int i = (int)(sameCountPeriod - 1); i > 0; i--)
                {
                    var sameCountGroupItem = acc[acc.Count - i];
                    roomAvailabilityServiceResult = new RoomAvailabilityServiceResult(sameCountGroupItem.Day, sameCountPeriod, sameCountGroupItem.RoomAvailabilityCount);
                    acc[acc.Count - i] = roomAvailabilityServiceResult;
                }

                acc.Add(new RoomAvailabilityServiceResult(
                    current.Day,
                    roomAvailabilityServiceResult.SameCountPeriod, 
                    current.RoomAvailabilityCount ));
            }
            return acc;
        });
    }
}

public interface IRoomAvailabilityService
{
    Task<Result<IEnumerable<RoomAvailabilityServiceResult>>> GetRoomAvailabilityByRoomType(
        string hotelId, (DateOnly from, DateOnly to) availabilityPeriod, string roomType, bool aggregated = false);
}

public struct RoomAvailabilityServiceResult(DateOnly day, uint sameCountPeriod, int roomAvailabilityCount)
{
    public DateOnly Day = day;
    public uint SameCountPeriod = sameCountPeriod;
    public int RoomAvailabilityCount = roomAvailabilityCount;
}
