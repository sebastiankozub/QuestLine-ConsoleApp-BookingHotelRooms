using BookingApp.Service;
using BookingData;
using BookingData.Model;
using QuickConsole.Abstractions;

namespace ConsoleBookingAppTest;

internal sealed class FakeAvailabilityService(Result<IEnumerable<RoomAvaialabilityServiceResult>> result) : IRoomAvailabilityService
{
    public (string hotelId, (DateOnly from, DateOnly to) period, string roomType, bool aggregated)? LastCall { get; private set; }

    public Task<Result<IEnumerable<RoomAvaialabilityServiceResult>>> GetRoomAvailabilityByRoomType(
        string hotelId, (DateOnly from, DateOnly to) availabilityPerdiod, string roomType, bool aggregated = false)
    {
        LastCall = (hotelId, availabilityPerdiod, roomType, aggregated);
        return Task.FromResult(result);
    }
}

internal sealed class FakeDataContext : IDataContext
{
    public IList<Hotel> Hotels { get; } = [];
    public IList<Booking> Bookings { get; } = [];
    public Task Initialization => Task.CompletedTask;
    public int SaveCalls { get; private set; }
    public Task SaveAsync() { SaveCalls++; return Task.CompletedTask; }
}
