using BookingApp.Service;
using BookingData;
using BookingData.Model;
using ConsoleBookingApp.Handlers;
using QuickConsole.Abstractions;
using QuickConsole.Handler;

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
    public async Task Search_FormatsAggregatedPeriodsAndGaps()
    {
        var day = new DateOnly(2027, 1, 1);
        var service = new FakeAvailabilityService(Ok(
            new RoomAvaialabilityServiceResult(day, 2, 3),                 // 2 days with 3 free
            new RoomAvaialabilityServiceResult(day.AddDays(1), 2, 3),
            new RoomAvaialabilityServiceResult(day.AddDays(2), 1, 0),      // sold out gap -> one blank line
            new RoomAvaialabilityServiceResult(day.AddDays(3), 1, 0),
            new RoomAvaialabilityServiceResult(day.AddDays(4), 1, 1)));    // single day

        var result = await new SearchQueryHandler(service).HandleAsync(["H1", "5", "SGL"]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(((QueryHandlerResult)result).ResultData,
                Is.EqualTo(new[] { "(20270101 - 20270102,3),", "", "(20270105,1)," }));
            Assert.That(service.LastCall!.Value.aggregated, Is.True);
            Assert.That(service.LastCall!.Value.period.from, Is.EqualTo(Tomorrow));
            Assert.That(service.LastCall!.Value.period.to, Is.EqualTo(Tomorrow.AddDays(4)));
        });
    }

    [TestCase("H1", "0", "SGL", Error.ParseCode)]
    [TestCase("H1", "abc", "SGL", Error.ParseCode)]
    [TestCase("H1", "5", "S", Error.ValidationCode)]          // room type too short
    [TestCase("H", "5", "SGL", Error.ValidationCode)]         // hotel id too short
    public async Task Search_InvalidInput_FailsWithoutCallingService(string hotel, string days, string room, string expectedCode)
    {
        var service = new FakeAvailabilityService(Ok());

        var result = await new SearchQueryHandler(service).HandleAsync([hotel, days, room]);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.InstanceOf<FailureHandlerResult>());
            Assert.That(((FailureHandlerResult)result).Error.Code, Is.EqualTo(expectedCode));
            Assert.That(service.LastCall, Is.Null);
        });
    }

    [Test]
    public async Task Search_ServiceFailure_IsPassedThrough()
    {
        var service = new FakeAvailabilityService(Result.Failure<IEnumerable<RoomAvaialabilityServiceResult>>(Error.NotFound("Hotel X not found")));

        var result = await new SearchQueryHandler(service).HandleAsync(["X1", "3", "SGL"]);

        Assert.That(((FailureHandlerResult)result).Error, Is.EqualTo(Error.NotFound("Hotel X not found")));
    }

    // ---- Availability ----------------------------------------------------------

    [Test]
    public async Task Availability_FormatsOneLinePerDay()
    {
        var day = new DateOnly(2027, 1, 15);
        var service = new FakeAvailabilityService(Ok(
            new RoomAvaialabilityServiceResult(day, 1, 2),
            new RoomAvaialabilityServiceResult(day.AddDays(1), 1, 0)));

        var result = await new AvailabilityQueryHandler(service).HandleAsync(["H1", "20270115-20270116", "DBL"]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(((QueryHandlerResult)result).ResultData, Is.EqualTo(new[] { "20270115 - 2", "20270116 - 0" }));
            Assert.That(service.LastCall!.Value.aggregated, Is.False);
            Assert.That(service.LastCall!.Value.period, Is.EqualTo((day, day.AddDays(1))));
        });
    }

    [Test]
    public async Task Availability_BadDate_FailsWithParseErrorAndUsage()
    {
        var service = new FakeAvailabilityService(Ok());

        var result = await new AvailabilityQueryHandler(service).HandleAsync(["H1", "2027", "DBL"]);

        var failure = (FailureHandlerResult)result;
        Assert.Multiple(() =>
        {
            Assert.That(failure.Error.Code, Is.EqualTo(Error.ParseCode));
            Assert.That(failure.Error.Message, Does.Contain("Usage: Availability"));
            Assert.That(service.LastCall, Is.Null);
        });
    }

    // ---- Save ------------------------------------------------------------------

    [Test]
    public async Task Save_SavesDataContext_AndReportsSaved()
    {
        var dataContext = new FakeDataContext();

        var result = await new SaveCommandHandler(dataContext).HandleAsync([]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(((CommandHandlerResult)result).ResultData, Is.EqualTo("Saved"));
            Assert.That(dataContext.SaveCalls, Is.EqualTo(1));
        });
    }
}
