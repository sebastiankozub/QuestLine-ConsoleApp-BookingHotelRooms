using ConsoleBookingApp;
using Commandeer.Cmd;
using Microsoft.Extensions.DependencyInjection;

namespace ConsoleBookingAppTest;

/// <summary>
/// The booking sample's smoke script (<c>scripts/smoke.cmdr</c>, plan section 8) run in process with <c>-p --script</c>,
/// the app built as <c>Main</c> builds it, a fixed clock and its console text captured (design D27, D33).
/// </summary>
public class SmokeScriptTests
{
    // midday in UTC, so the local and the UTC date agree: Search starts on 2027-01-11
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    private static string Folder => TestContext.CurrentContext.TestDirectory;
    private static string Script => Path.Combine(Folder, "scripts", "smoke.cmdr");
    private static string ExpectedFile => Path.Combine(Folder, "scripts", "smoke.expected.txt");

    private StringWriter _output = null!;

    [SetUp]
    public void SetUp()
    {
        // config.json and the data files are read from the working folder, as when the app runs from its bin folder
        Directory.SetCurrentDirectory(Folder);
        _output = new StringWriter();
    }

    [TearDown]
    public void TearDown() => _output.Dispose();

    [Test]
    public async Task Smoke_script_gives_the_expected_output()
    {
        var code = await RunAsync("--continue");

        Assert.Multiple(() =>
        {
            Assert.That(Text(_output.ToString()), Is.EqualTo(Expected()));
            Assert.That(_output.ToString(), Does.Not.Contain("CONSOLE BOOKING APP"));
            Assert.That(code, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Smoke_script_stops_at_the_first_failure_without_continue()
    {
        var expected = Expected();
        var next = expected.IndexOf("✗ [NotFound]", StringComparison.Ordinal);
        Assert.That(next, Is.GreaterThan(0), "the expected output holds the NotFound line after the parse error");

        var code = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(Text(_output.ToString()), Is.EqualTo(expected[..next]));
            Assert.That(Text(_output.ToString()), Does.Contain("✗ [Parse]"));
            Assert.That(code, Is.EqualTo(2));
        });
    }

    /// <summary>Runs the smoke script as <c>Main</c> would, with the extra switches given.</summary>
    private async Task<int> RunAsync(params string[] switches)
    {
        string[] args =
        [
            "--hotels", "hotels.json", "--bookings", "bookings.json", "--environment", "Development",
            "-p", "--script", Script, .. switches,
        ];
        var app = ConsoleBookingAppEntry.CreateApp(args, _output);

        // after the app's own registration, so this one wins
        app.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now, TimeSpan.Zero));

        return await app.RunOrProcessAsync(typeof(ConsoleBookingAppEntry).Assembly);
    }

    private static string Expected() => Text(File.ReadAllText(ExpectedFile));

    /// <summary>The text with line endings normalised to <c>\n</c>.</summary>
    private static string Text(string text) => text.Replace("\r\n", "\n");
}
