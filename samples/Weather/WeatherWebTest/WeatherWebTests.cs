using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using WeatherSample;

namespace WeatherWebTest;

/// <summary>
/// The weather web app as an ordinary minimal API (slice W1, rows 1–2): its own endpoints and health check.
/// </summary>
public sealed class WeatherWebTests
{
    private WeatherWebApp _app = null!;

    [SetUp]
    public void SetUp() => _app = new WeatherWebApp();

    [TearDown]
    public void TearDown() => _app.Dispose();

    [Test]
    public async Task Cities_endpoint_lists_the_store_cities()
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync("/api/cities");
        var store = _app.Services.GetRequiredService<IWeatherStore>();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var cities = await response.Content.ReadFromJsonAsync<string[]>();
        Assert.That(cities, Is.EqualTo(store.Cities));
    }

    [Test]
    public async Task Health_check_is_healthy()
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync("/health");

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("Healthy"));
        });
    }
}
