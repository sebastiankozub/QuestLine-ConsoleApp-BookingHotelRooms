using BookingApp.Service;
using ConsoleBookingApp.Handlers;
using QuickConsole.Abstractions;

namespace ConsoleBookingAppTest;

public class BookingHandlersTests
{
    private static DateOnly Tomorrow => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));

    private static Result<IEnumerable<RoomAvaialabilityServiceResult>> Ok(params RoomAvaialabilityServiceResult[] items)
        => Result.Success<IEnumerable<RoomAvaialabilityServiceResult>>(items);

    // ---- Search ----------------------------------------------------------------

    [Test]
    public async Task Search_AsksForTheNextDays_Aggregated()
    {
        var period = new RoomAvaialabilityServiceResult(new DateOnly(2027, 1, 1), 1, 3);
        var service = new FakeAvailabilityService(Ok(period));

        var result = await new SearchQueryHandler(service).HandleAsync(new SearchQuery("H1", 5, "SGL"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Value.Periods, Is.EqualTo(new[] { period }));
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
    public async Task Availability_AsksForThePeriod_PerDay()
    {
        var day = new DateOnly(2027, 1, 15);
        var service = new FakeAvailabilityService(Ok(new RoomAvaialabilityServiceResult(day, 1, 2)));

        var query = new AvailabilityQuery("H1", new DateRange(day, day.AddDays(1)), "DBL");
        var result = await new AvailabilityQueryHandler(service).HandleAsync(query);

        Assert.Multiple(() =>
        {
            Assert.That(result.Value.Days, Has.Count.EqualTo(1));
            Assert.That(service.LastCall!.Value.aggregated, Is.False);
            Assert.That(service.LastCall!.Value.period, Is.EqualTo((day, day.AddDays(1))));
        });
    }

    // ---- Save ------------------------------------------------------------------

    [Test]
    public async Task Save_SavesDataContext_AndSucceeds()
    {
        var dataContext = new FakeDataContext();

        var result = await new SaveCommandHandler(dataContext).HandleAsync(new SaveCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(dataContext.SaveCalls, Is.EqualTo(1));
        });
    }
}
