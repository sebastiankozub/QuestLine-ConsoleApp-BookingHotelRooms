using BookingApp.Service;
using BookingData;
using BookingData.Model;
using ConsoleBookingApp.Handlers;
using QuickConsole.Abstractions;

namespace ConsoleBookingAppTest;

public class BookingHandlersTests
{
    private static DateOnly Tomorrow => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));

    private sealed class FakeAvailabilityService(Result<IEnumerable<RoomAvaialabilityServiceResult>> result) : IRoomAvailabilityService
    {
        public (string hotelId, (DateOnly from, DateOnly to) period, string roomType, bool aggregated)? LastCall { get; private set; }

        public Task<Result<IEnumerable<RoomAvaialabilityServiceResult>>> GetRoomAvailabilityByRoomType(
            string hotelId, (DateOnly from, DateOnly to) availabilityPerdiod, string roomType, bool aggregated = false)
        {
            LastCall = (hotelId, availabilityPerdiod, roomType, aggregated);
            return Task.FromResult(result);
        }
    }

    private sealed class FakeDataContext : IDataContext
    {
        public IList<Hotel> Hotels { get; } = [];
        public IList<Booking> Bookings { get; } = [];
        public Task Initialization => Task.CompletedTask;
        public int SaveCalls { get; private set; }
        public Task SaveAsync() { SaveCalls++; return Task.CompletedTask; }
    }

    private static Result<IEnumerable<RoomAvaialabilityServiceResult>> Ok(params RoomAvaialabilityServiceResult[] items)
        => Result.Success<IEnumerable<RoomAvaialabilityServiceResult>>(items);

    // ---- Search ----------------------------------------------------------------

    [Test]
    public async Task Search_AsksForTheNextDays_AndFormatsAggregatedPeriodsAndGaps()
    {
        var day = new DateOnly(2027, 1, 1);
        var service = new FakeAvailabilityService(Ok(
            new RoomAvaialabilityServiceResult(day, 2, 3),                 // 2 days with 3 free
            new RoomAvaialabilityServiceResult(day.AddDays(1), 2, 3),
            new RoomAvaialabilityServiceResult(day.AddDays(2), 1, 0),      // sold out gap -> one blank line
            new RoomAvaialabilityServiceResult(day.AddDays(3), 1, 0),
            new RoomAvaialabilityServiceResult(day.AddDays(4), 1, 1)));    // single day

        var query = new SearchQuery("H1", 5, "SGL");
        var result = await new SearchQueryHandler(service).HandleAsync(query);
        var text = new SearchResultFormatter().Format(query, result.Value);

        Assert.Multiple(() =>
        {
            Assert.That(text, Is.EqualTo(Lines("(20270101 - 20270102,3),", "", "(20270105,1),")));
            Assert.That(service.LastCall!.Value.aggregated, Is.True);
            Assert.That(service.LastCall!.Value.period, Is.EqualTo((Tomorrow, Tomorrow.AddDays(4))));
        });
    }

    [Test]
    public async Task Search_ServiceFailure_IsPassedThrough()
    {
        var service = new FakeAvailabilityService(Result.Failure<IEnumerable<RoomAvaialabilityServiceResult>>(Error.NotFound("Hotel X not found")));

        var result = await new SearchQueryHandler(service).HandleAsync(new SearchQuery("X1", 3, "SGL"));

        Assert.That(result.Error, Is.EqualTo(Error.NotFound("Hotel X not found")));
    }

    // ---- Availability ----------------------------------------------------------

    [Test]
    public async Task Availability_FormatsOneLinePerDay()
    {
        var day = new DateOnly(2027, 1, 15);
        var service = new FakeAvailabilityService(Ok(
            new RoomAvaialabilityServiceResult(day, 1, 2),
            new RoomAvaialabilityServiceResult(day.AddDays(1), 1, 0)));

        var query = new AvailabilityQuery("H1", new DateRange(day, day.AddDays(1)), "DBL");
        var result = await new AvailabilityQueryHandler(service).HandleAsync(query);
        var text = new AvailabilityResultFormatter().Format(query, result.Value);

        Assert.Multiple(() =>
        {
            Assert.That(text, Is.EqualTo(Lines("20270115 - 2", "20270116 - 0")));
            Assert.That(service.LastCall!.Value.aggregated, Is.False);
            Assert.That(service.LastCall!.Value.period, Is.EqualTo((day, day.AddDays(1))));
        });
    }

    // ---- Save ------------------------------------------------------------------

    [Test]
    public async Task Save_SavesDataContext_AndReportsSaved()
    {
        var dataContext = new FakeDataContext();

        var result = await new SaveCommandHandler(dataContext).HandleAsync(new SaveCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.Value, Is.EqualTo("Saved"));
            Assert.That(dataContext.SaveCalls, Is.EqualTo(1));
        });
    }

    private static string Lines(params string[] lines) => string.Concat(lines.Select(l => l + Environment.NewLine));
}
