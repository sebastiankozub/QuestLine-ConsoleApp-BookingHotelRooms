using BookingApp.Service;
using BookingData;
using BookingData.Model;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingAppTest;

internal sealed class FakeAvailabilityService(Result<IEnumerable<RoomAvailabilityServiceResult>> result) : IRoomAvailabilityService
{
    public (string hotelId, (DateOnly from, DateOnly to) period, string roomType, bool aggregated)? LastCall { get; private set; }

    public Task<Result<IEnumerable<RoomAvailabilityServiceResult>>> GetRoomAvailabilityByRoomType(
        string hotelId, (DateOnly from, DateOnly to) availabilityPeriod, string roomType, bool aggregated = false)
    {
        LastCall = (hotelId, availabilityPeriod, roomType, aggregated);
        return Task.FromResult(result);
    }
}

/// <summary>A fixed time in a fixed local offset.</summary>
internal sealed class FakeTimeProvider(DateTimeOffset utcNow, TimeSpan localOffset) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;

    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("Test", localOffset, "Test", "Test");
}

internal sealed class FakeDataContext : IDataContext
{
    public IList<Hotel> Hotels { get; } = [];
    public IList<Booking> Bookings { get; } = [];
    public Task Initialization => Task.CompletedTask;
    public int SaveCalls { get; private set; }
    public Task SaveAsync() { SaveCalls++; return Task.CompletedTask; }
}

/// <summary>A small hotel and bookings to read and change in tests.</summary>
internal static class TestData
{
    public static Hotel HotelCalifornia() => new()
    {
        Id = "H1",
        Name = "HotelCalifornia",
        RoomTypes =
        [
            new RoomType { Code = "SGL", Description = "Single Room", Amenities = ["WiFi", "TV"], Features = ["Non-smoking"] },
            new RoomType { Code = "DBL", Description = "Double Room", Amenities = ["WiFi", "TV", "Minibar"], Features = ["Non-smoking", "Sea View"] },
        ],
        Rooms =
        [
            new Room { RoomId = "101", RoomType = "SGL" },
            new Room { RoomId = "102", RoomType = "SGL" },
            new Room { RoomId = "201", RoomType = "DBL" },
            new Room { RoomId = "202", RoomType = "DBL" },
        ],
    };

    public static Hotel Ritz() => new()
    {
        Id = "H22",
        Name = "Ritz",
        RoomTypes = [new RoomType { Code = "SGL", Description = "Single Room", Amenities = ["WiFi"], Features = [] }],
        Rooms = [new Room { RoomId = "1", RoomType = "SGL" }],
    };

    public static Booking Booking(string hotelId, string roomType, DateOnly arrival, int nights, string? rate = null) => new()
    {
        HotelId = hotelId,
        RoomType = roomType,
        Arrival = arrival,
        Departure = arrival.AddDays(nights),
        RoomRate = rate,
    };

    public static FakeDataContext WithHotelCalifornia()
    {
        var data = new FakeDataContext();
        data.Hotels.Add(HotelCalifornia());
        return data;
    }
}
