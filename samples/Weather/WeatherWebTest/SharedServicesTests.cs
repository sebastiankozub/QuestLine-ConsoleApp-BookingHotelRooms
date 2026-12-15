using System.Net.Http.Json;
using Commandeer.Cqrs.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using WeatherSample;
using WeatherWeb;

namespace WeatherWebTest;

/// <summary>
/// The endpoints and Commandeer's handlers see the app's own singletons (slice W1, rows 3–4): what one changes, the
/// other reads.
/// </summary>
public sealed class SharedServicesTests
{
    private WeatherWebApp _app = null!;
    private StoreSeenByRequests _seen = null!;

    [SetUp]
    public void SetUp()
    {
        _seen = new StoreSeenByRequests();
        _app = new WeatherWebApp(testServices: services =>
        {
            services.AddSingleton<IStartupFilter>(_seen);
            services.AddSingleton<TimeProvider>(Clock.At());
        });
    }

    [TearDown]
    public void TearDown() => _app.Dispose();

    [Test]
    public async Task Endpoint_and_dispatcher_share_the_store()
    {
        using var http = _app.CreateClient();
        var root = _app.Services;
        var store = root.GetRequiredService<IWeatherStore>();
        var noon = root.GetRequiredService<TimeProvider>().GetLocalNow().Date.AddHours(12);
        var reading = TestReading.At(noon);
        Assert.That(store.Forecast("Oslo", 1).Hours.Single(h => h.Time == noon), Is.Not.EqualTo(reading),
            "the generated hour differs from the reading");

        var cities = await http.GetFromJsonAsync<string[]>("/api/cities");
        using var scope = root.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var added = await dispatcher.SendAsync(
            new AddReadingCommand("Oslo", noon, reading.TemperatureC, reading.RainMm, reading.CloudCoverPercent));
        var listed = await dispatcher.SendAsync(new CitiesQuery());

        Assert.Multiple(() =>
        {
            Assert.That(added.IsSuccess, Is.True, () => added.Error.ToString());
            Assert.That(store.Forecast("Oslo", 1).Hours.Single(h => h.Time == noon), Is.EqualTo(reading));
            Assert.That(listed.Value, Is.EqualTo(cities));
            Assert.That(_seen.Store, Is.SameAs(store), "a request scope");
            Assert.That(scope.ServiceProvider.GetRequiredService<IWeatherStore>(), Is.SameAs(store), "a dispatcher scope");
        });
    }

    [Test]
    public async Task Requests_query_sees_the_counter_the_endpoint_changed()
    {
        using var http = _app.CreateClient();

        await http.GetAsync("/api/cities");
        await http.GetAsync("/api/cities");
        using var scope = _app.Services.CreateScope();
        var requests = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new RequestsQuery());

        Assert.That(requests.Value, Is.EqualTo(2));
    }

    /// <summary>Records the <see cref="IWeatherStore"/> resolved from the scope of an HTTP request.</summary>
    private sealed class StoreSeenByRequests : IStartupFilter
    {
        /// <summary>The store the last request's services gave; null before any request.</summary>
        public IWeatherStore? Store { get; private set; }

        /// <summary>Adds a middleware in front of the app's that reads the store from the request's services.</summary>
        /// <param name="next">The app's own pipeline.</param>
        /// <returns>The pipeline with the middleware first.</returns>
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, inner) =>
            {
                Store = context.RequestServices.GetRequiredService<IWeatherStore>();
                await inner(context);
            });
            next(app);
        };
    }
}
