using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WeatherSample;
using WeatherWeb;

namespace WeatherWebTest;

/// <summary>
/// Adding Commandeer leaves the app's own registrations as they were (slice W1, row 5): one of each, singletons, and
/// the options bound from the <c>Weather</c> section.
/// </summary>
public sealed class RegistrationTests
{
    [Test]
    public void App_registrations_are_unchanged_by_AddCommandeer()
    {
        // one app at a time: both would take this process's pipe name
        string configuredRole;
        using (var configured = new WeatherWebApp(new Dictionary<string, string> { ["Weather:OpsRole"] = "night-ops" }))
            configuredRole = configured.Services.GetRequiredService<IOptions<WeatherOptions>>().Value.OpsRole;

        using var app = new WeatherWebApp();
        var defaultRole = app.Services.GetRequiredService<IOptions<WeatherOptions>>().Value.OpsRole;

        Assert.Multiple(() =>
        {
            foreach (var type in new[] { typeof(IWeatherStore), typeof(TimeProvider), typeof(RequestCounter), typeof(ILoggerFactory) })
            {
                var registrations = app.Registrations.Where(r => r.ServiceType == type).ToList();
                Assert.That(registrations, Has.Count.EqualTo(1), type.Name);
                Assert.That(registrations.Select(r => r.Lifetime), Is.All.EqualTo(ServiceLifetime.Singleton), type.Name);
            }

            Assert.That(Single(app, typeof(IWeatherStore)).ImplementationType?.Name, Is.EqualTo("GeneratedWeatherStore"));
            Assert.That(Single(app, typeof(ILoggerFactory)).ImplementationType, Is.EqualTo(typeof(LoggerFactory)));
            Assert.That(defaultRole, Is.EqualTo("ops"));
            Assert.That(configuredRole, Is.EqualTo("night-ops"));
        });
    }

    private static ServiceDescriptor Single(WeatherWebApp app, Type type) =>
        app.Registrations.First(r => r.ServiceType == type);
}
