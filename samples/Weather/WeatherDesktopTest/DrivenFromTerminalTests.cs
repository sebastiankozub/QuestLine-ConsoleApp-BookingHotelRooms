using System.Text.Json;
using Commandeer.Cmd;
using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;
using WeatherDesktop;

namespace WeatherDesktopTest;

/// <summary>
/// The weather desktop app driven from a terminal (slice D4, rows 1–6): the built <c>WeatherDesktop.dll</c> runs as the
/// <c>-r</c> client in a real process, and the running app is a session built in this test process from
/// <see cref="WeatherDesktopApp.Create"/>, as the form builds it, so no window ever opens. <c>--pid</c> is always given,
/// so a weather window left open on the machine is never picked.
/// </summary>
public sealed class DrivenFromTerminalTests
{
    private static readonly string Pid = Environment.ProcessId.ToString();

    private List<SessionOutcome> _seen = null!;
    private ICommandSession? _session;

    [SetUp]
    public void SetUp()
    {
        _seen = [];
        _session = null;
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_session is not null)
            await _session.DisposeAsync();
    }

    /// <summary>A misused switch ends the client with 64 before anything of the app, a form included, is built.</summary>
    [Test]
    public async Task Client_line_runs_before_any_form_exists()
    {
        using var client = ClientProcess.Start(["-r", "--continue"]);

        var code = await client.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(client.Error, Does.Contain("--continue"));
        });
    }

    /// <summary>A forecast sent from the terminal runs in the app, and its outcome is what the form draws.</summary>
    [Test]
    public async Task Remote_forecast_reaches_the_chart()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync("-r", "Forecast(Bergen, 5)", "--pid", Pid);

        var seen = Seen();
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(replies, Has.Count.EqualTo(1));
            Assert.That(Property(replies[0], "kind"), Is.EqualTo("result"));
            Assert.That(Property(replies[0], "line"), Is.EqualTo("Forecast(Bergen, 5)"));
            Assert.That(seen, Has.Count.EqualTo(1));
        });

        var model = ForecastChartModel.TryFrom(seen[0]);
        Assert.That(model, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(model!.City, Is.EqualTo("Bergen"));
            Assert.That(model.Times, Has.Count.EqualTo(5 * 24));
        });
    }

    /// <summary>A reading sent from the terminal is reachable and changes the next forecast the form draws.</summary>
    [Test]
    public async Task Remote_reading_changes_the_next_forecast()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync(
            "-r", "AddReading(Bergen, 2027-01-10T12:00, 3.5, 0.2, 80)", "-r", "Forecast(Bergen, 1)", "--pid", Pid);

        var forecast = Seen().Select(ForecastChartModel.TryFrom).OfType<ForecastChartModel>().LastOrDefault();
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(replies, Has.Count.EqualTo(2));
            Assert.That(forecast, Is.Not.Null);
        });

        var noon = forecast!.Times.ToList().IndexOf(new DateTime(2027, 1, 10, 12, 0, 0));
        Assert.That(noon, Is.GreaterThanOrEqualTo(0));
        Assert.Multiple(() =>
        {
            Assert.That(forecast.TemperatureC[noon], Is.EqualTo(3.5));
            Assert.That(forecast.RainMm[noon], Is.EqualTo(0.2));
            Assert.That(forecast.CloudCoverPercent[noon], Is.EqualTo(80));
        });
    }

    /// <summary>A failing forecast from the terminal is a failure everywhere, and the chart keeps what it shows.</summary>
    [Test]
    public async Task Remote_failure_keeps_the_chart()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync("-r", "Forecast(Atlantis, 3)", "--pid", Pid);

        var seen = Seen();
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1), error);
            Assert.That(replies, Has.Count.EqualTo(1));
            Assert.That(replies[0].RootElement.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("NotFound"));
            Assert.That(seen, Has.Count.EqualTo(1));
            Assert.That(seen[0].Result.IsFailure, Is.True);
            Assert.That(ForecastChartModel.TryFrom(seen[0]), Is.Null);
        });
    }

    /// <summary>A remote <c>Help()</c> lists every weather command: the desktop maps everything.</summary>
    [Test]
    public async Task Help_lists_every_weather_command()
    {
        await StartAppAsync();

        var (code, replies, error) = await RunClientAsync("-r", "Help()", "--pid", Pid);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(replies, Has.Count.EqualTo(1));
        });

        var names = replies[0].RootElement.GetProperty("value").EnumerateArray()
            .Select(command => command.GetProperty("name").GetString())
            .ToList();
        Assert.That(names, Is.SupersetOf(new[] { "Forecast", "Cities", "AddReading" }));
    }

    /// <summary>A remote <c>Exit()</c> ends only the client: the session stays open, so the window would stay open.</summary>
    [Test]
    public async Task Remote_exit_leaves_the_app_running()
    {
        await StartAppAsync();

        var (code, _, error) = await RunClientAsync("-r", "Exit()", "--pid", Pid);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), error);
            Assert.That(_session!.IsClosed, Is.False);
            Assert.That(Seen().Select(outcome => outcome.Kind), Has.No.Member(OutcomeKind.Exit));
        });
    }

    /// <summary>
    /// Builds the app as the form does, on the fixed clock, with its pipe named as the client looks for it and the event
    /// output's outcomes collected in <see cref="_seen"/>.
    /// </summary>
    private async Task StartAppAsync()
    {
        var (app, events) = WeatherDesktopApp.Create([]);
        app.Services.AddSingleton<TimeProvider>(Clock.At());                 // last registration wins
        app.EnableAttach(o => o.AppName = "WeatherDesktop");                 // in this process the entry assembly is the test host
        events.Written += outcome => { lock (_seen) _seen.Add(outcome); };

        _session = await app.BuildSessionAsync(WeatherDesktopApp.Requests);
    }

    /// <summary>Runs the client process with <paramref name="args"/> until it ends.</summary>
    private static async Task<(int Code, List<JsonDocument> Replies, string Error)> RunClientAsync(params string[] args)
    {
        using var client = ClientProcess.Start(args);
        var code = await client.WaitForExitAsync();
        return (code, Lines(client.Output), client.Error);
    }

    /// <summary>A copy of the outcomes the event output has seen so far.</summary>
    private List<SessionOutcome> Seen()
    {
        lock (_seen)
            return [.. _seen];
    }

    /// <summary>Each non-empty stdout line read as JSON; fails the test on a line that is not.</summary>
    private static List<JsonDocument> Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => JsonDocument.Parse(line))
            .ToList();

    private static string? Property(JsonDocument line, string name) => line.RootElement.GetProperty(name).GetString();
}
