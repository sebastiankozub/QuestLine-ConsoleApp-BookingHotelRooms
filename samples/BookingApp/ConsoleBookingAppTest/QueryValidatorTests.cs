using ConsoleBookingApp.Handlers;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingAppTest;

public class QueryValidatorTests
{
    [TestCase("ABC", 1, "Standard")]
    [TestCase("DE-FG", 2, "Del uxe")]
    [TestCase("111 GHI", 9999, "Standard")]
    public void Search_ValidQuery_Passes(string hotel, int days, string room)
    {
        Assert.That(new SearchQueryValidator().Validate(new SearchQuery(hotel, days, room)).IsSuccess, Is.True);
    }

    [TestCase("A", 1, "Standard")]
    [TestCase("DE43345345345FGWERRTY", 1, "Deluxee")]
    [TestCase("DE-FG", 1, "S")]
    [TestCase("DE-FG", 1, "Deluxeeeeeeeeee")]
    [TestCase("H1", 0, "SGL")]
    [TestCase("H1", -100, "SGL")]
    [TestCase("H1", 10000, "SGL")]
    public void Search_InvalidQuery_FailsWithValidationError(string hotel, int days, string room)
    {
        var result = new SearchQueryValidator().Validate(new SearchQuery(hotel, days, room));

        Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
    }

    [Test]
    public void Availability_PastPeriod_IsAllowed()
    {
        var past = new DateRange(new DateOnly(2000, 1, 1), new DateOnly(2000, 1, 2));

        Assert.That(new AvailabilityQueryValidator().Validate(new AvailabilityQuery("H1", past, "SGL")).IsSuccess, Is.True);
    }

    [TestCase("H", "SGL")]
    [TestCase("H1", "S")]
    public void Availability_BadIdentifiers_FailWithValidationError(string hotel, string room)
    {
        var period = new DateRange(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 1));

        var result = new AvailabilityQueryValidator().Validate(new AvailabilityQuery(hotel, period, room));

        Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
    }
}
