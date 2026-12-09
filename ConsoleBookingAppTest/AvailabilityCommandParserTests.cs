using ConsoleBookingApp.CommandHandler;
using QuickConsole.Abstractions;

namespace ConsoleBookingAppTest;

public class AvailabilityCommandParserTests
{
    [TestCaseSource(nameof(ParserTestPositiveCases))]
    public (string hotelId, (DateOnly from, DateOnly to) availabitlityPeriod, string roomType)
    Parse_Returns_ParsedValues(string[] parameters)
    {
        return AvailabilityCommandValidator.Parse(parameters).Value;
    }

    [TestCaseSource(nameof(ParserTestNegativeCases))]
    public void Parse_Fails_WithParseError(string[] parameters)
    {
        var result = AvailabilityCommandValidator.Parse(parameters);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsFailure, Is.True);
            Assert.That(result.Error.Code, Is.EqualTo(Error.ParseCode));
            Assert.That(result.Error.Message, Does.Contain("Usage: Availability"));
        });
    }

    private static IEnumerable<TestCaseData> ParserTestPositiveCases()
    {
        yield return new TestCaseData(arg: new[] { "H1", "20270115", "SGL" })
            .Returns(("H1", (new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 15)), "SGL"))
            .SetName("Single date - from and to are the same day");

        yield return new TestCaseData(arg: new[] { "H1", "20240901", "DBL" })
            .Returns(("H1", (new DateOnly(2024, 9, 1), new DateOnly(2024, 9, 1)), "DBL"))
            .SetName("Single date in the past - historical lookup allowed");

        yield return new TestCaseData(arg: new[] { "H1", "20270101-20270105", "DBL" })
            .Returns(("H1", (new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 5)), "DBL"))
            .SetName("Date range");

        yield return new TestCaseData(arg: new[] { "H1", "20270101 - 20270105", "DBL" })
            .Returns(("H1", (new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 5)), "DBL"))
            .SetName("Date range with spaces around dash");

        yield return new TestCaseData(arg: new[] { "H1", "20270105-20270101", "DBL" })
            .Returns(("H1", (new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 5)), "DBL"))
            .SetName("Reversed date range is swapped");
    }

    private static IEnumerable<TestCaseData> ParserTestNegativeCases()
    {
        yield return new TestCaseData(arg: new[] { "H1", "20271340", "SGL" }).SetName("Single date - invalid month and day");
        yield return new TestCaseData(arg: new[] { "H1", "2027011", "SGL" }).SetName("Single date - too short");
        yield return new TestCaseData(arg: new[] { "H1", "202701151", "SGL" }).SetName("Single date - too long");
        yield return new TestCaseData(arg: new[] { "H1", "20270101-2027010", "SGL" }).SetName("Range - second date too short");
        yield return new TestCaseData(arg: new[] { "H1", "20270101-20270105-20270110", "SGL" }).SetName("Range - three dates");
        yield return new TestCaseData(arg: new[] { "H1", "20270115" }).SetName("Missing room type");
        yield return new TestCaseData(arg: new[] { "H1", "", "SGL" }).SetName("Empty date");
    }
}
