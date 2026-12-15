using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commandeer.Cqrs.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using WeatherSample;
using WeatherWeb;

namespace WeatherWebTest;

/// <summary>
/// <c>GET /api/forecast</c> sends <see cref="ForecastQuery"/> through the dispatcher, the handler the desktop app and
/// <c>-r</c> use, and maps a failed result to a problem response (slice W2, rows 1–7).
/// </summary>
public sealed class ForecastEndpointTests
{
    private WeatherWebApp _app = null!;

    [SetUp]
    public void SetUp() =>
        _app = new WeatherWebApp(testServices: services => services.AddSingleton<TimeProvider>(Clock.At()));

    [TearDown]
    public void TearDown() => _app.Dispose();

    [TestCase("Oslo")]
    [TestCase("oslo")]
    public async Task Forecast_returns_the_handler_forecast(string city)
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync($"/api/forecast?city={city}&days=3");
        var expected = _app.Services.GetRequiredService<IWeatherStore>().Forecast("Oslo", 3);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
        var forecast = await response.Content.ReadFromJsonAsync<WeatherForecast>();
        Assert.Multiple(() =>
        {
            Assert.That(forecast!.City, Is.EqualTo("Oslo"));
            Assert.That(forecast.Hours, Has.Count.EqualTo(72));
            Assert.That(forecast.Hours, Is.EqualTo(expected.Hours));
        });
    }

    [TestCase(0)]
    [TestCase(15)]
    public async Task Days_out_of_range_is_a_validation_problem(int days)
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync($"/api/forecast?city=Oslo&days={days}");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "days must be between 1 and 14.");
    }

    [Test]
    public async Task Unknown_city_is_a_not_found_problem()
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync("/api/forecast?city=Atlantis&days=3");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Unknown city Atlantis.");
    }

    [TestCase("/api/forecast?city=Oslo")]
    [TestCase("/api/forecast?city=Oslo&days=abc")]
    public async Task Missing_or_bad_days_is_a_bad_request(string url)
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync(url);

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await RequestsAsync(), Is.Zero, "the endpoint's handler was not reached");
        });
    }

    [Test]
    public async Task Handler_fault_is_a_server_error_problem()
    {
        using var app = new WeatherWebApp(testServices: services => services.AddSingleton<IWeatherStore>(new BrokenStore()));
        using var http = app.CreateClient();

        var response = await http.GetAsync("/api/forecast?city=Oslo&days=1");

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError, detail: null);
    }

    [Test]
    public async Task Forecast_shows_a_reading_added_through_the_dispatcher()
    {
        using var http = _app.CreateClient();
        var noon = _app.Services.GetRequiredService<TimeProvider>().GetLocalNow().Date.AddHours(12);
        var reading = TestReading.At(noon);
        var before = await http.GetFromJsonAsync<WeatherForecast>("/api/forecast?city=Oslo&days=1");
        Assert.That(before!.Hours.Single(h => h.Time == noon), Is.Not.EqualTo(reading),
            "the generated hour differs from the reading");

        using (var scope = _app.Services.CreateScope())
        {
            var added = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new AddReadingCommand("Oslo", noon, reading.TemperatureC, reading.RainMm, reading.CloudCoverPercent));
            Assert.That(added.IsSuccess, Is.True, () => added.Error.ToString());
        }

        var forecast = await http.GetFromJsonAsync<WeatherForecast>("/api/forecast?city=Oslo&days=1");

        Assert.That(forecast!.Hours.Single(h => h.Time == noon), Is.EqualTo(reading));
    }

    [Test]
    public async Task Forecast_requests_are_counted()
    {
        using var http = _app.CreateClient();

        await http.GetAsync("/api/cities");
        await http.GetAsync("/api/forecast?city=Oslo&days=1");

        Assert.That(await RequestsAsync(), Is.EqualTo(2));
    }

    /// <summary>Asks <see cref="RequestsQuery"/> through the dispatcher, as <c>-r "Requests()"</c> would.</summary>
    /// <returns>The number of requests the endpoints counted.</returns>
    private async Task<int> RequestsAsync()
    {
        using var scope = _app.Services.CreateScope();
        var requests = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RequestsQuery());
        return requests.Value;
    }

    /// <summary>Checks that <paramref name="response"/> is a problem with the status and, when given, the detail.</summary>
    /// <param name="response">The endpoint's response.</param>
    /// <param name="status">The expected status code.</param>
    /// <param name="detail">The expected <c>detail</c>; null to not check it.</param>
    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? detail)
    {
        Assert.That(response.StatusCode, Is.EqualTo(status));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(problem.RootElement.GetProperty("status").GetInt32(), Is.EqualTo((int)status));
            if (detail is not null)
                Assert.That(problem.RootElement.GetProperty("detail").GetString(), Is.EqualTo(detail));
        });
    }

    /// <summary>A store that knows every city and fails on every forecast, like a database that is down.</summary>
    private sealed class BrokenStore : IWeatherStore
    {
        /// <inheritdoc />
        public IReadOnlyList<string> Cities { get; } = ["Oslo"];

        /// <inheritdoc />
        public bool Knows(string city) => true;

        /// <inheritdoc />
        public WeatherForecast Forecast(string city, int days) => throw new InvalidOperationException("store down");

        /// <inheritdoc />
        public void Add(string city, HourlyWeather reading) => throw new InvalidOperationException("store down");
    }
}
