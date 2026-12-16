using BookingApp.Service;
using BookingData;
using ConsoleBookingApp;
using ConsoleBookingApp.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Commandeer.Cmd;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingAppTest;

/// <summary>The app as the user sees it: typed lines in, console text out, wired as <see cref="BookingConsole"/> does.</summary>
public class BookingTextFormatterTests
{
    private FakeDataContext _dataContext = null!;

    [SetUp]
    public void SetUp() => _dataContext = new FakeDataContext();

    private Task<string> Run(string typed, Result<IEnumerable<RoomAvailabilityServiceResult>>? availability = null) =>
        Run([], typed, availability, app => app.RunAsync(typeof(BookingTextFormatter).Assembly));

    // a run from the command line, such as -p "Hotels()": nothing is typed
    private Task<string> RunProcess(params string[] args) =>
        Run(args, "", null, app => app.RunOrProcessAsync(typeof(BookingTextFormatter).Assembly));

    private async Task<string> Run(string[] args, string typed,
        Result<IEnumerable<RoomAvailabilityServiceResult>>? availability, Func<CommandeerApp, Task> run)
    {
        var app = CommandeerApp.CreateBuilder(args);
        app.Input = new StringReader(typed);

        var output = new StringWriter();
        app.Console.Output = output;
        BookingConsole.Configure(app, Options.Create(new UserInterfaceOptions
        {
            CommandPrompt = "booking> ",
            CommandsAliases = { ["Availability"] = "Availa" },
        }));
        app.Services
            .AddSingleton<IDataContext>(_dataContext)
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IRoomAvailabilityService>(new FakeAvailabilityService(
                availability ?? Result.Success(Enumerable.Empty<RoomAvailabilityServiceResult>())));

        await run(app);

        return output.ToString();
    }

    private static string Lines(params string[] lines) => string.Concat(lines.Select(l => l + Environment.NewLine));

    private static Result<IEnumerable<RoomAvailabilityServiceResult>> Free(params RoomAvailabilityServiceResult[] items)
        => Result.Success<IEnumerable<RoomAvailabilityServiceResult>>(items);

    private static readonly SessionOutcome ExitOutcome =
        new("Exit()", OutcomeKind.Exit, null, Result.Success<object>(Unit.Value));

    [Test]
    public async Task Search_PrintsAggregatedPeriodsAndGaps()
    {
        var day = new DateOnly(2027, 1, 1);

        var text = await Run("Search(H1, 5, SGL)", Free(
            new RoomAvailabilityServiceResult(day, 2, 3),                 // 2 days with 3 free
            new RoomAvailabilityServiceResult(day.AddDays(1), 2, 3),
            new RoomAvailabilityServiceResult(day.AddDays(2), 1, 0),      // sold out gap -> one blank line
            new RoomAvailabilityServiceResult(day.AddDays(3), 1, 0),
            new RoomAvailabilityServiceResult(day.AddDays(4), 1, 1)));    // single day

        Assert.That(text, Does.Contain(Lines("✓", "(20270101 - 20270102,3),", "", "(20270105,1),")));
    }

    [Test]
    public async Task AliasedAvailability_PrintsOneLinePerDay()
    {
        var day = new DateOnly(2027, 1, 15);

        var text = await Run("Availa(H1, 20270115-20270116, DBL)", Free(
            new RoomAvailabilityServiceResult(day, 1, 2),
            new RoomAvailabilityServiceResult(day.AddDays(1), 1, 0)));

        Assert.That(text, Does.Contain(Lines("✓", "20270115  2", "20270116  0")));
    }

    [Test]
    public async Task Commands_PrintCheckMark()
    {
        _dataContext.Hotels.Add(TestData.HotelCalifornia());

        var text = await Run(Lines("AddRoom(H1, 104, SGL)", "Save()"));

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("booking> ✓" + Environment.NewLine + "booking> ✓ Saved" + Environment.NewLine));
            Assert.That(text, Does.Not.Contain("succesfully"));
            Assert.That(_dataContext.SaveCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Failure_IsCrossWithCode_AndTheLoopGoesOn()
    {
        var text = await Run(Lines("Search(H1, 0, SGL)", "Save()"));

        Assert.That(text, Does.Contain("✗ [Validation] daysAhead must be").And.Contain("✓ Saved"));
    }

    [Test]
    public void Failure_IsCrossWithCodeAndDetails()
    {
        var error = Error.Validation("The booking is not valid.",
            new ErrorDetail("hotelId", "is too short"), new ErrorDetail("roomType", "is unknown"));
        var outcome = new SessionOutcome("Bookings(H)", OutcomeKind.Result, null, Result.Failure<object>(error));

        var text = new BookingTextFormatter().Format(outcome);

        Assert.That(text, Is.EqualTo(string.Join(Environment.NewLine,
            "✗ [Validation] The booking is not valid.", "  hotelId: is too short", "  roomType: is unknown")));
    }

    [TestCase("Nope()", "✗ Command 'Nope' not found. Try Help().")]
    [TestCase("Serch(H1, 30, SGL)", "✗ Command 'Serch' not found. Did you mean Search? Usage: Search(hotelId, daysAhead, roomType) Try Help().")]
    [TestCase("bad input", "✗ Invalid command format.")]
    public async Task LineThatIsNoCommand_PointsToHelp(string line, string expected)
    {
        var text = await Run(line);

        Assert.That(text, Does.Contain(expected).And.Contain("Try Help()." + Environment.NewLine));
    }

    private static IEnumerable<TestCaseData> ListCases()
    {
        yield return new TestCaseData("Hotels()", Lines(
            "✓",
            "Id   Name             Rooms  Types",
            "H1   HotelCalifornia  4      SGL, DBL",
            "H22  Ritz             1      SGL")).SetName("Lists_AreAlignedTables(Hotels)");
        yield return new TestCaseData("RoomTypes(H1)", Lines(
            "✓",
            "Code  Description  Rooms  Amenities          Features",
            "SGL   Single Room  2      WiFi, TV           Non-smoking",
            "DBL   Double Room  2      WiFi, TV, Minibar  Non-smoking, Sea View")).SetName("Lists_AreAlignedTables(RoomTypes)");
        yield return new TestCaseData("Bookings(H1)", Lines(
            "✓",
            "Arrival   Departure  Type  Rate",
            "20240901  20240903   SGL   Prepaid",
            "20240905  20240906   DBL")).SetName("Lists_AreAlignedTables(Bookings)");
    }

    [TestCaseSource(nameof(ListCases))]
    public async Task Lists_AreAlignedTables(string line, string expected)
    {
        _dataContext.Hotels.Add(TestData.HotelCalifornia());
        _dataContext.Hotels.Add(TestData.Ritz());
        _dataContext.Bookings.Add(TestData.Booking("H1", "SGL", new DateOnly(2024, 9, 1), 2, "Prepaid"));
        _dataContext.Bookings.Add(TestData.Booking("H1", "DBL", new DateOnly(2024, 9, 5), 1));

        var text = await Run(line);

        Assert.That(text, Does.Contain(expected));
    }

    [Test]
    public async Task EmptyList_SaysNone()
    {
        _dataContext.Hotels.Add(TestData.HotelCalifornia());

        var text = await Run("Bookings(H1)");

        Assert.That(text, Does.Contain("booking> ✓ none" + Environment.NewLine));
    }

    [Test]
    public async Task Help_ShowsUsageAndAliases()
    {
        var all = await Run("Help()");
        var text = all[all.IndexOf("Usage", StringComparison.Ordinal)..];   // the banner names Help() too

        Assert.Multiple(() =>
        {
            Assert.That(all, Does.Contain("booking> ✓" + Environment.NewLine + "Usage"));
            Assert.That(text, Does.Match(@"\nAvailability\(hotelId, yyyyMMdd \| yyyyMMdd-yyyyMMdd, roomType\) +Availa\r?\n"));
            Assert.That(text, Does.Match(@"\nSearch\(hotelId, daysAhead, roomType\)\r?\n"));
            Assert.That(text.IndexOf("AddRoom(", StringComparison.Ordinal), Is.LessThan(text.IndexOf("Search(", StringComparison.Ordinal)));
            Assert.That(text.IndexOf("Search(", StringComparison.Ordinal), Is.LessThan(text.IndexOf("Help()", StringComparison.Ordinal)));
            Assert.That(text.IndexOf("Help()", StringComparison.Ordinal), Is.LessThan(text.IndexOf("Exit()", StringComparison.Ordinal)));
        });
    }

    [Test]
    public async Task Exit_PrintsNothing()
    {
        var text = await Run(Lines("Exit()", "Save()"));

        Assert.Multiple(() =>
        {
            Assert.That(new BookingTextFormatter().Format(ExitOutcome), Is.Empty);
            Assert.That(text, Does.EndWith("booking> "));
            Assert.That(_dataContext.SaveCalls, Is.Zero);
        });
    }

    // what an output gets when its first write of the exit outcome threw
    [Test]
    public void FailedExit_PrintsCross()
    {
        var failed = new BookingTextFormatter().Format(
            ExitOutcome with { Result = Result.Failure<object>(Error.Unexpected("disk full")) });

        Assert.That(failed, Is.EqualTo("✗ [Unexpected] disk full"));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task BlankLine_KeepsTheSession(string line)
    {
        await Run(Lines(line, "Save()"));

        Assert.That(_dataContext.SaveCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task Banner_IsWrittenOnceAtStartup()
    {
        var text = await Run(Lines("Save()", "Save()", "Save()"));

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith(BookingTextFormatter.Banner + "booking> "));
            Assert.That(text.Split(BookingTextFormatter.Banner).Length - 1, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Banner_IsNotWrittenForAProcessRun()
    {
        _dataContext.Hotels.Add(TestData.HotelCalifornia());

        var text = await RunProcess("-p", "Hotels()");

        Assert.That(text, Is.EqualTo(Lines(
            "✓",
            "Id  Name             Rooms  Types",
            "H1  HotelCalifornia  4      SGL, DBL")));
    }

    [Test]
    public async Task OutputJson_ReplacesTheTable()
    {
        _dataContext.Hotels.Add(TestData.HotelCalifornia());

        var text = await RunProcess("-p", "Hotels()", "--output", "json");
        var lines = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Length.EqualTo(1));
            Assert.That(lines[0], Does.StartWith("{\"line\":\"Hotels()\",\"kind\":\"result\""));
            Assert.That(lines[0], Does.Contain("\"value\":[").And.Contain("\"H1\""));
            Assert.That(text, Does.Not.Contain("✓").And.Not.Contain("HotelCalifornia  4"));
            Assert.That(text, Does.Not.Contain(BookingTextFormatter.Banner));
        });
    }
}
