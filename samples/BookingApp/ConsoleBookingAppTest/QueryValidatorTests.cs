using ConsoleBookingApp.Handlers;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingAppTest;

public class QueryValidatorTests
{
    private const string HotelIdText = "hotelId must be between 2 and 10 characters long.";
    private const string RoomTypeText = "roomType must be between 2 and 10 characters long.";
    private const string DaysAheadText =
        "daysAhead must be a whole number between 1 and 9999. Use the Availability command for past dates.";

    [TestCase("ABC", 1, "Standard")]
    [TestCase("DE-FG", 2, "Del uxe")]
    [TestCase("111 GHI", 9999, "Standard")]
    public void Search_ValidQuery_Passes(string hotel, int days, string room)
    {
        Assert.That(new SearchQueryValidator().Validate(new SearchQuery(hotel, days, room)).IsValid, Is.True);
    }

    [TestCase("A", 1, "Standard", "HotelId", HotelIdText)]
    [TestCase("DE43345345345FGWERRTY", 1, "Deluxee", "HotelId", HotelIdText)]
    [TestCase("DE-FG", 1, "S", "RoomType", RoomTypeText)]
    [TestCase("DE-FG", 1, "Deluxeeeeeeeeee", "RoomType", RoomTypeText)]
    [TestCase("H1", 0, "SGL", "DaysAhead", DaysAheadText)]
    [TestCase("H1", -100, "SGL", "DaysAhead", DaysAheadText)]
    [TestCase("H1", 10000, "SGL", "DaysAhead", DaysAheadText)]
    public void Search_InvalidQuery_FailsOnTheRightProperty(string hotel, int days, string room, string property, string text)
    {
        var result = new SearchQueryValidator().Validate(new SearchQuery(hotel, days, room));

        Assert.That(result.Errors.Select(e => (e.PropertyName, e.ErrorMessage)), Is.EqualTo(new[] { (property, text) }));
    }

    [Test]
    public void Search_AllRulesBroken_ReportsEveryOne()
    {
        var result = new SearchQueryValidator().Validate(new SearchQuery("H", 0, "S"));

        Assert.That(result.Errors.Select(e => (e.PropertyName, e.ErrorMessage)), Is.EqualTo(new[]
        {
            ("DaysAhead", DaysAheadText),
            ("HotelId", HotelIdText),
            ("RoomType", RoomTypeText),
        }));
    }

    [Test]
    public void Availability_PastPeriod_IsAllowed()
    {
        var past = new DateRange(new DateOnly(2000, 1, 1), new DateOnly(2000, 1, 2));

        Assert.That(new AvailabilityQueryValidator().Validate(new AvailabilityQuery("H1", past, "SGL")).IsValid, Is.True);
    }

    [TestCase("H", "SGL", "HotelId", HotelIdText)]
    [TestCase("H1", "S", "RoomType", RoomTypeText)]
    public void Availability_BadIdentifiers_FailOnTheRightProperty(string hotel, string room, string property, string text)
    {
        var period = new DateRange(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 1));

        var result = new AvailabilityQueryValidator().Validate(new AvailabilityQuery(hotel, period, room));

        Assert.That(result.Errors.Select(e => (e.PropertyName, e.ErrorMessage)), Is.EqualTo(new[] { (property, text) }));
    }
}
