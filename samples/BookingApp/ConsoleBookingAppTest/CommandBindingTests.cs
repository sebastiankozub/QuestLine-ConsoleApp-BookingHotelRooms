using ConsoleBookingApp;
using ConsoleBookingApp.Handlers;
using Commandeer.Cqrs.Abstractions;
using Commandeer.App;
using Commandeer.Console;

namespace ConsoleBookingAppTest;

/// <summary>What the booking commands accept on the command line.</summary>
public class CommandBindingTests
{
    private static readonly ConsoleCommands Commands = new([typeof(SearchQuery), typeof(AvailabilityQuery), typeof(SaveCommand),
        typeof(HotelsQuery), typeof(RoomTypesQuery), typeof(BookingsQuery), typeof(AddRoomCommand)]);

    private static IEnumerable<TestCaseData> StructRequests()
    {
        yield return new TestCaseData("Hotels()", new HotelsQuery());
        yield return new TestCaseData("RoomTypes(H1)", new RoomTypesQuery("H1"));
        yield return new TestCaseData("Bookings(H1)", new BookingsQuery("H1"));
        yield return new TestCaseData("Bookings(H1, DBL)", new BookingsQuery("H1", "DBL"));
        yield return new TestCaseData("AddRoom(H1, 103, SGL)", new AddRoomCommand("H1", "103", "SGL"));
    }

    [TestCaseSource(nameof(StructRequests))]
    public void StructRequests_Bind(string line, object expected)
    {
        Assert.That(Commands.Parse(line).Value, Is.EqualTo(expected));
    }

    private static Result<object> Bind(string command, params string[] arguments) =>
        Commands.Parse($"{command}({string.Join(", ", arguments)})");

    [TestCase(" A B ", "1", "Standard ", "A B", 1, "Standard")]
    [TestCase("D E", "4", "Delu xe", "D E", 4, "Delu xe")]
    [TestCase("1010101010", "4", "  Standard  ", "1010101010", 4, "Standard")]
    public void Search_BindsTrimmedValues(string hotel, string days, string room, string expectedHotel, int expectedDays, string expectedRoom)
    {
        var result = Bind("Search", hotel, days, room);

        Assert.That(result.Value, Is.EqualTo(new SearchQuery(expectedHotel, expectedDays, expectedRoom)));
    }

    [TestCase("abc")]
    [TestCase("1.5")]
    [TestCase("99999999999")]
    public void Search_DaysThatAreNotAWholeNumber_FailWithParseError(string days)
    {
        var result = Bind("Search", "H1", days, "SGL");

        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.ParseCode));
            Assert.That(result.Error.Message, Does.Contain("'daysAhead'").And.Contain("Usage: Search(hotelId, daysAhead, roomType)"));
        });
    }

    [TestCase("20270115", "2027-01-15", "2027-01-15")]
    [TestCase("20240901", "2024-09-01", "2024-09-01")]
    [TestCase("20270101-20270105", "2027-01-01", "2027-01-05")]
    [TestCase("20270101 - 20270105", "2027-01-01", "2027-01-05")]
    [TestCase("20270105-20270101", "2027-01-01", "2027-01-05")]
    public void Availability_BindsDateOrRange(string period, string from, string to)
    {
        var result = Bind("Availability", "H1", period, "DBL");

        var expected = new DateRange(DateOnly.Parse(from), DateOnly.Parse(to));
        Assert.That(result.Value, Is.EqualTo(new AvailabilityQuery("H1", expected, "DBL")));
    }

    [TestCase("2027")]
    [TestCase("20271301")]
    [TestCase("20270101-")]
    [TestCase("20270101-20270105-20270110")]
    [TestCase("2027-01-15")]
    public void Availability_BadPeriod_FailsWithParseErrorAndUsage(string period)
    {
        var result = Bind("Availability", "H1", period, "DBL");

        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.ParseCode));
            Assert.That(result.Error.Message, Does.Contain("Usage: Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType)"));
        });
    }

    [TestCase("Search", new[] { "H1", "5" })]
    [TestCase("Search", new[] { "H1", "5", "SGL", "extra" })]
    [TestCase("Search", new[] { "H1", "", "SGL" })]
    [TestCase("Availability", new[] { "" })]
    [TestCase("Save", new[] { "1" })]
    public void WrongNumberOfArguments_FailsWithParseError(string command, string[] arguments)
    {
        Assert.That(Bind(command, arguments).Error.Code, Is.EqualTo(Error.ParseCode));
    }

    [Test]
    public void EmptyBrackets_BindACommandWithoutParameters()
    {
        Assert.That(Bind("Save", "").Value, Is.EqualTo(new SaveCommand()));
    }

    // the environment files take the generic-host names (F33), so the default Production finds its file
    [Test]
    public void Settings_file_for_each_environment_is_next_to_the_app()
    {
        string[] data = ["--hotels", "hotels.json", "--bookings", "bookings.json"];
        var variableBefore = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(() => AppBuilder.Create([])
                        .AddSettingsFile("config.Production.json")
                        .AddSettingsFile("config.Development.json"),
                    Throws.Nothing);
                Assert.That(ConsoleBookingAppEntry.CreateApp(data).Environment, Is.EqualTo("Production"));
                Assert.That(ConsoleBookingAppEntry.CreateApp([.. data, "--environment", "Development"]).Environment,
                    Is.EqualTo("Development"));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", variableBefore);
        }
    }
}
