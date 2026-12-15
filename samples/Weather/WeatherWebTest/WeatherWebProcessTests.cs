using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using WeatherSample;

namespace WeatherWebTest;

/// <summary>
/// The built weather web app as a real process, driven from outside (slice W3, design D35): a second process runs
/// <c>-r</c> against it with <c>--pid</c>, or <c>-p</c> with it stopped, and HTTP calls reach it on a free port. Each test
/// starts its own app, so its request counter starts at 0.
/// </summary>
public sealed class WeatherWebProcessTests
{
    [Test]
    public async Task Started_app_answers_health_on_its_free_port()
    {
        Process process;
        await using (var app = await WeatherWebProcess.StartAsync())
        {
            process = Process.GetProcessById(app.Id);
            using var response = await app.Http.GetAsync("/health");

            Assert.Multiple(async () =>
            {
                Assert.That(app.Http.BaseAddress, Is.EqualTo(new Uri($"http://127.0.0.1:{app.Port}")));
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("Healthy"));
            });
        }

        using (process)
            Assert.That(process.HasExited, Is.True, "disposing ended the process");
    }

    [Test]
    public async Task R_runs_a_query_in_the_running_app()
    {
        await using var app = await WeatherWebProcess.StartAsync();

        var cities = await Cli.RunAsync("-r", "Cities()", "--pid", app.Id.ToString());

        Assert.That(cities.Code, Is.EqualTo(0), cities.Error);
        Assert.That(Names(Remote.Reply(cities.Out).GetProperty("value")), Does.Contain("Oslo"));
    }

    [Test]
    public async Task R_sees_the_counter_the_http_calls_changed()
    {
        await using var app = await WeatherWebProcess.StartAsync();
        for (var call = 0; call < 2; call++)
        {
            using var response = await app.Http.GetAsync("/api/cities");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        var requests = await Cli.RunAsync("-r", "Requests()", "--pid", app.Id.ToString());

        Assert.That(requests.Code, Is.EqualTo(0), requests.Error);
        Assert.That(Remote.Reply(requests.Out).GetProperty("value").GetInt32(), Is.EqualTo(2));
    }

    [Test]
    public async Task Reading_added_with_r_shows_in_the_next_forecast()
    {
        await using var app = await WeatherWebProcess.StartAsync();
        var noon = DateTime.Today.AddHours(12);
        var reading = TestReading.At(noon);
        var before = await NoonInOsloAsync(app, noon);
        Assert.That(before, Is.Not.EqualTo(reading), "the generated hour differs from the reading");

        var added = await Cli.RunAsync("-r", TestReading.Line(noon), "--pid", app.Id.ToString());
        var after = await NoonInOsloAsync(app, noon);

        Assert.That(added.Code, Is.EqualTo(0), added.Error);
        Assert.That(after, Is.EqualTo(reading));
    }

    [Test]
    public async Task AddReading_without_the_Ops_role_is_forbidden()
    {
        await using var app = await WeatherWebProcess.StartAsync($"a-role-nobody-has-{Guid.NewGuid():N}");
        var noon = DateTime.Today.AddHours(12);
        var before = await NoonInOsloAsync(app, noon);
        Assert.That(before, Is.Not.EqualTo(TestReading.At(noon)), "the generated hour differs from the reading");

        var added = await Cli.RunAsync("-r", TestReading.Line(noon), "--pid", app.Id.ToString());
        var after = await NoonInOsloAsync(app, noon);

        Assert.Multiple(() =>
        {
            Assert.That(added.Code, Is.EqualTo(1), added.Error);
            Assert.That(Remote.Reply(added.Out).GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("Forbidden"));
            Assert.That(after, Is.EqualTo(before), "the reading was not added");
        });
    }

    [Test]
    public async Task R_failed_result_exits_1()
    {
        await using var app = await WeatherWebProcess.StartAsync();

        var forecast = await Cli.RunAsync("-r", "Forecast(Atlantis, 1)", "--pid", app.Id.ToString());

        Assert.That(forecast.Code, Is.EqualTo(1), forecast.Error);
        Assert.That(Remote.Reply(forecast.Out).GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("NotFound"));
    }

    [Test]
    public async Task R_parse_error_exits_2()
    {
        await using var app = await WeatherWebProcess.StartAsync();

        var forecast = await Cli.RunAsync("-r", "Forecast(Oslo", "--pid", app.Id.ToString());
        using var health = await app.Http.GetAsync("/health");

        Assert.Multiple(() =>
        {
            Assert.That(forecast.Code, Is.EqualTo(2), forecast.Error);
            Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the app keeps running");
        });
    }

    [Test]
    public async Task R_without_a_running_app_exits_70()
    {
        int pid;
        await using (var app = await WeatherWebProcess.StartAsync())
            pid = app.Id;

        var cities = await Cli.RunAsync("-r", "Cities()", "--pid", pid.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(cities.Code, Is.EqualTo(70), cities.Error);
            Assert.That(cities.Error.Trim(), Is.EqualTo($"No WeatherWeb with pid {pid} accepts -r."));
        });
    }

    [Test]
    public async Task P_runs_with_the_app_stopped_and_starts_no_web_server()
    {
        var port = WeatherWebProcess.FreePort();

        var cities = await Cli.RunAsync("-p", "Cities()", "--urls", $"http://127.0.0.1:{port}");

        Assert.Multiple(() =>
        {
            Assert.That(cities.Code, Is.EqualTo(0), cities.Error);
            Assert.That(cities.Out, Does.Not.Contain("Now listening"));
            Assert.That(Names(Remote.Reply(JsonLine(cities.Out)).GetProperty("value")), Does.Contain("Oslo"));
            Assert.That(() => Bind(port), Throws.Nothing, "the port is still free");
        });
    }

    [Test]
    public async Task P_failed_result_exits_1()
    {
        var forecast = await Cli.RunAsync("-p", "Forecast(Atlantis, 1)");

        Assert.That(forecast.Code, Is.EqualTo(1), forecast.Error);
    }

    /// <summary>
    /// The <paramref name="noon"/> hour of <c>GET /api/forecast?city=Oslo&amp;days=1</c>. A test reads today's noon
    /// (<c>DateTime.Today</c>, the app shares the local date) once and passes it to every call.
    /// </summary>
    /// <param name="app">The running app.</param>
    /// <param name="noon">Today 12:00, as the test read it.</param>
    /// <returns>The forecast's hour at <paramref name="noon"/>.</returns>
    private static async Task<HourlyWeather> NoonInOsloAsync(WeatherWebProcess app, DateTime noon)
    {
        var forecast = await app.Http.GetFromJsonAsync<WeatherForecast>("/api/forecast?city=Oslo&days=1");
        return forecast!.Hours.Single(hour => hour.Time == noon);
    }

    /// <summary>The strings of a JSON array, such as the reply of <c>Cities()</c>.</summary>
    private static IEnumerable<string?> Names(System.Text.Json.JsonElement array) =>
        array.EnumerateArray().Select(name => name.GetString());

    /// <summary>The one stdout line that is a JSON reply, among any log lines.</summary>
    private static string JsonLine(string output) =>
        output.Split('\n', StringSplitOptions.TrimEntries).Single(line => line.StartsWith('{'));

    /// <summary>Binds <paramref name="port"/> on the loopback address and releases it; throws if it is taken.</summary>
    private static void Bind(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
    }
}
