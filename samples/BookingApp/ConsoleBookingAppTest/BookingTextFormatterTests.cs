using BookingApp.Service;
using BookingData;
using ConsoleBookingApp;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingAppTest;

/// <summary>The app as the user sees it: typed lines in, console text out.</summary>
public class BookingTextFormatterTests
{
    private FakeDataContext _dataContext = null!;

    [SetUp]
    public void SetUp() => _dataContext = new FakeDataContext();

    private async Task<string> Run(string typed, Result<IEnumerable<RoomAvaialabilityServiceResult>>? availability = null)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.Input = new StringReader(typed);
        app.Aliases["Availability"] = "Availa";

        var output = new StringWriter();
        app.Console.Output = output;
        app.Console.Prompt = BookingTextFormatter.Banner + ">>";
        app.AddTextOutput(output, new BookingTextFormatter());
        app.Services
            .AddSingleton<IDataContext>(_dataContext)
            .AddSingleton<IRoomAvailabilityService>(new FakeAvailabilityService(
                availability ?? Result.Success(Enumerable.Empty<RoomAvaialabilityServiceResult>())));

        await app.RunAsync(typeof(BookingTextFormatter).Assembly);

        return output.ToString();
    }

    private static string Lines(params string[] lines) => string.Concat(lines.Select(l => l + Environment.NewLine));

    private static Result<IEnumerable<RoomAvaialabilityServiceResult>> Free(params RoomAvaialabilityServiceResult[] items)
        => Result.Success<IEnumerable<RoomAvaialabilityServiceResult>>(items);

    [Test]
    public async Task Search_PrintsAggregatedPeriodsAndGaps()
    {
        var day = new DateOnly(2027, 1, 1);

        var text = await Run("Search(H1, 5, SGL)", Free(
            new RoomAvaialabilityServiceResult(day, 2, 3),                 // 2 days with 3 free
            new RoomAvaialabilityServiceResult(day.AddDays(1), 2, 3),
            new RoomAvaialabilityServiceResult(day.AddDays(2), 1, 0),      // sold out gap -> one blank line
            new RoomAvaialabilityServiceResult(day.AddDays(3), 1, 0),
            new RoomAvaialabilityServiceResult(day.AddDays(4), 1, 1)));    // single day

        Assert.That(text, Does.Contain(Lines("(20270101 - 20270102,3),", "", "(20270105,1),")));
    }

    [Test]
    public async Task AliasedAvailability_PrintsOneLinePerDay()
    {
        var day = new DateOnly(2027, 1, 15);

        var text = await Run("Availa(H1, 20270115-20270116, DBL)", Free(
            new RoomAvaialabilityServiceResult(day, 1, 2),
            new RoomAvaialabilityServiceResult(day.AddDays(1), 1, 0)));

        Assert.That(text, Does.Contain(Lines("20270115 - 2", "20270116 - 0")));
    }

    [Test]
    public async Task Save_SavesAndPrintsSaved()
    {
        var text = await Run("Save()");

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Command result: " + Environment.NewLine + Environment.NewLine + "Saved"));
            Assert.That(_dataContext.SaveCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Failure_IsPrintedWithItsCode_AndTheLoopGoesOn()
    {
        var text = await Run(Lines("Search(H1, 0, SGL)", "Save()"));

        Assert.That(text, Does.Contain("Error message: [Validation]").And.Contain("Saved"));
    }

    [TestCase("Nope()", "Command 'Nope' not found. Try Help()")]
    [TestCase("Serch(H1, 30, SGL)", "Command 'Serch' not found. Did you mean Search? Usage: Search(hotelId, daysAhead, roomType) Try Help()")]
    [TestCase("bad input", "Invalid command format.")]
    public async Task LineThatIsNoCommand_PointsToHelp(string line, string expected)
    {
        var text = await Run(line);

        Assert.That(text, Does.Contain(expected).And.Contain("Try Help() to check for existing commands."));
    }

    [Test]
    public async Task HotelCommands_ShowOneLinePerItem()
    {
        _dataContext.Hotels.Add(TestData.HotelCalifornia());
        _dataContext.Bookings.Add(TestData.Booking("H1", "SGL", new DateOnly(2024, 9, 1), 2, "Prepaid"));

        var text = await Run(Lines("Hotels()", "RoomTypes(H1)", "Bookings(H1)", "AddRoom(H1, 103, SGL)", "Hotels()"));

        Assert.That(text, Does.Contain(Lines("H1 HotelCalifornia: 4 rooms (SGL, DBL)"))
            .And.Contain(Lines("SGL Single Room: 2 rooms; WiFi, TV; Non-smoking",
                "DBL Double Room: 2 rooms; WiFi, TV, Minibar; Non-smoking, Sea View"))
            .And.Contain(Lines("20240901 - 20240903 SGL Prepaid"))
            .And.Contain(Lines("Command: [AddRoom(H1, 103, SGL)] executed succesfully.", "", "Command result: ", "", "OK"))
            .And.Contain(Lines("H1 HotelCalifornia: 5 rooms (SGL, DBL)")));
    }

    [Test]
    public async Task Help_ListsCommands_BuiltInsLast()
    {
        var text = await Run("Help()");

        Assert.That(text, Does.Contain(Lines("Available commands:", "AddRoom()", "Availability()", "Bookings()", "Hotels()",
            "QueryAutoAdded()", "RoomTypes()", "Save()", "Search()", "TestCommand()", "Help()", "Exit()")));
    }

    [Test]
    public async Task Exit_LeavesWithoutReadingFurther()
    {
        var text = await Run(Lines("Exit()", "Save()"));

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Application is closing..."));
            Assert.That(_dataContext.SaveCalls, Is.Zero);
        });
    }

    // what an output gets when its first write of the exit outcome threw
    [Test]
    public void FailedExit_ShowsTheFailure()
    {
        var formatter = new BookingTextFormatter();
        var exit = new SessionOutcome("Exit()", OutcomeKind.Exit, null, Result.Success<object>(Unit.Value));

        var failed = formatter.Format(exit with { Result = Result.Failure<object>(Error.Unexpected("disk full")) });
        var closing = formatter.Format(exit);

        Assert.Multiple(() =>
        {
            Assert.That(failed, Does.StartWith("Failed to execute given command  [Exit()]"));
            Assert.That(failed, Does.Contain("disk full"));
            Assert.That(failed, Does.Not.Contain("Application is closing..."));
            Assert.That(closing, Does.Contain("Application is closing..."));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task BlankLine_KeepsTheSession(string line)
    {
        await Run(Lines(line, "Save()"));

        Assert.That(_dataContext.SaveCalls, Is.EqualTo(1));
    }
}
