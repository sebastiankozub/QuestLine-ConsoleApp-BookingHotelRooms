using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using WeatherSample;

namespace WeatherSampleTest;

public class WeatherWiringTests
{
    [Test]
    public async Task Session_RunsTheWeatherCommands()
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(Clock.At())
            .AddWeatherSample()
            .AddCommandeer(typeof(ForecastQuery).Assembly);

        await using var provider = services.BuildServiceProvider();
        await using var session = provider.GetRequiredService<ICommandSessionFactory>().CreateSession();

        var tooFew = await session.ExecuteAsync("Forecast(Oslo, 0)");
        var forecast = await session.ExecuteAsync("Forecast(Oslo, 1)");
        var added = await session.ExecuteAsync("AddReading(Oslo, 2027-01-10T12:00, 3.5, 0.2, 80)");

        Assert.Multiple(() =>
        {
            Assert.That(session.Commands.Select(c => c.Name), Is.SupersetOf(new[] { "AddReading", "Cities", "Forecast" }));
            Assert.That(tooFew.Result.Error.Code, Is.EqualTo(Error.ValidationCode));
            Assert.That(forecast.Result.Value, Is.InstanceOf<WeatherForecast>());
            Assert.That(((WeatherForecast)forecast.Result.Value!).Hours[0].Time, Is.EqualTo(Clock.Midnight));
            Assert.That(added.Result.IsSuccess, Is.True, () => added.Result.Error.ToString());
        });
    }
}
