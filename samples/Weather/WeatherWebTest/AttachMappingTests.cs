using Microsoft.Extensions.DependencyInjection;
using WeatherSample;

namespace WeatherWebTest;

/// <summary>
/// What the app's attach pipe reaches (slice W1, rows 7–9, design D35): every query openly, <c>AddReading</c> only for a
/// caller with the <c>Ops</c> role, over the real pipe of this process with the public <c>-r</c> client.
/// </summary>
public sealed class AttachMappingTests
{
    private WeatherWebApp _app = null!;

    [TearDown]
    public void TearDown()
    {
        _app.Dispose();
        Environment.ExitCode = 0;
    }

    /// <summary>
    /// Starts the app with <c>Weather:OpsRole</c> set to <paramref name="opsRole"/>, on the fixed clock of
    /// <see cref="Clock.At"/> so "today" cannot move while a test runs.
    /// </summary>
    /// <param name="opsRole">The role <c>AddReading</c> requires.</param>
    /// <returns>The app's store.</returns>
    private IWeatherStore Start(string opsRole)
    {
        _app = new WeatherWebApp(
            new Dictionary<string, string> { ["Weather:OpsRole"] = opsRole },
            services => services.AddSingleton<TimeProvider>(Clock.At()));
        return _app.Services.GetRequiredService<IWeatherStore>();
    }

    private static string NobodysRole() => "a-role-nobody-has-" + Guid.NewGuid().ToString("N");

    /// <summary>Today 12:00 by the app's clock; a test reads it once.</summary>
    /// <returns>The hour the test adds a reading for.</returns>
    private DateTime Noon() => _app.Services.GetRequiredService<TimeProvider>().GetLocalNow().Date.AddHours(12);

    [Test]
    public async Task Queries_are_open_to_any_caller()
    {
        Start(NobodysRole());

        var forecast = await Remote.RunAsync("Forecast(Oslo, 1)");
        var cities = await Remote.RunAsync("Cities()");
        var requests = await Remote.RunAsync("Requests()");

        Assert.Multiple(() =>
        {
            Assert.That(forecast.Code, Is.EqualTo(0), forecast.Error);
            Assert.That(cities.Code, Is.EqualTo(0), cities.Error);
            Assert.That(requests.Code, Is.EqualTo(0), requests.Error);
        });

        var forecastValue = Remote.Reply(forecast.Out).GetProperty("value");
        Assert.Multiple(() =>
        {
            Assert.That(forecastValue.GetProperty("city").GetString(), Is.EqualTo("Oslo"));
            Assert.That(forecastValue.GetProperty("hours").GetArrayLength(), Is.EqualTo(24));
            Assert.That(Remote.Reply(cities.Out).GetProperty("value").EnumerateArray().Select(c => c.GetString()),
                Does.Contain("Oslo"));
            Assert.That(Remote.Reply(requests.Out).GetProperty("value").GetInt32(), Is.EqualTo(0));
        });
    }

    [Test]
    public async Task AddReading_is_refused_without_the_Ops_role()
    {
        var store = Start(NobodysRole());
        var noon = Noon();
        var before = store.Forecast("Oslo", 1).Hours;

        var added = await Remote.RunAsync(TestReading.Line(noon));
        var after = store.Forecast("Oslo", 1).Hours;

        Assert.Multiple(() =>
        {
            Assert.That(added.Code, Is.EqualTo(1), added.Error);
            Assert.That(Remote.Reply(added.Out).GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("Forbidden"));
            Assert.That(after, Is.EqualTo(before));
            Assert.That(after.Single(h => h.Time == noon), Is.Not.EqualTo(TestReading.At(noon)), "the reading was not added");
        });
    }

    [Test]
    public async Task AddReading_runs_for_a_caller_with_the_Ops_role()
    {
        var store = Start(Remote.GroupOfTheTestAccount());
        var noon = Noon();
        var before = store.Forecast("Oslo", 1).Hours.Single(h => h.Time == noon);
        Assert.That(before, Is.Not.EqualTo(TestReading.At(noon)), "the generated hour differs from the reading");

        var added = await Remote.RunAsync(TestReading.Line(noon));

        Assert.Multiple(() =>
        {
            Assert.That(added.Code, Is.EqualTo(0), added.Error + added.Out);
            Assert.That(store.Forecast("Oslo", 1).Hours.Single(h => h.Time == noon), Is.EqualTo(TestReading.At(noon)));
        });
    }
}
