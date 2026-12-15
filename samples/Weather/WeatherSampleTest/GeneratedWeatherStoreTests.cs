using WeatherSample;

namespace WeatherSampleTest;

public class GeneratedWeatherStoreTests
{
    [Test]
    public void SameCityAndDay_GiveTheSameHours()
    {
        var first = new GeneratedWeatherStore(Clock.At()).Forecast("Oslo", 3);
        var second = new GeneratedWeatherStore(Clock.At()).Forecast("Oslo", 3);
        var nextDay = new GeneratedWeatherStore(Clock.At(day: 11)).Forecast("Oslo", 1);
        var bergen = new GeneratedWeatherStore(Clock.At()).Forecast("Bergen", 3);

        Assert.Multiple(() =>
        {
            Assert.That(second.Hours, Is.EqualTo(first.Hours));
            Assert.That(nextDay.Hours, Is.EqualTo(first.Hours.Skip(24).Take(24)));
            Assert.That(bergen.Hours.Select(h => h.TemperatureC), Is.Not.EqualTo(first.Hours.Select(h => h.TemperatureC)));
        });
    }

    [Test]
    public void GeneratedHours_AreInRange()
    {
        var store = new GeneratedWeatherStore(Clock.At());

        foreach (var city in store.Cities)
        {
            var hours = store.Forecast(city, 14).Hours;

            Assert.Multiple(() =>
            {
                Assert.That(hours, Has.Count.EqualTo(14 * 24), city);
                Assert.That(hours, Has.All.Matches<HourlyWeather>(h => h.RainMm >= 0), city);
                Assert.That(hours, Has.All.Matches<HourlyWeather>(h => h.CloudCoverPercent is >= 0 and <= 100), city);
                Assert.That(hours, Has.All.Matches<HourlyWeather>(h => h.TemperatureC is >= -30 and <= 35), city);
                Assert.That(hours, Has.Some.Matches<HourlyWeather>(h => h.RainMm > 0), $"{city} has rain");
                Assert.That(hours, Has.Some.Matches<HourlyWeather>(h => h.RainMm == 0), $"{city} has dry hours");
            });
        }
    }

    /// <summary>
    /// Guards the reading the web tests add (-4 °C, 5 mm, 100 %): no generated hour has more than 2.6 mm of rain, so
    /// that reading can never be one the generator made (slice F24, row 1).
    /// </summary>
    [Test]
    public void GeneratedRain_IsAtMost_2_6_mm()
    {
        var store = new GeneratedWeatherStore(Clock.At());

        foreach (var city in store.Cities)
            Assert.That(store.Forecast(city, 14).Hours, Has.All.Matches<HourlyWeather>(h => h.RainMm <= 2.6), city);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Forecast_LessThanOneDay_Throws(int days) =>
        Assert.That(() => new GeneratedWeatherStore(Clock.At()).Forecast("Oslo", days),
            Throws.InstanceOf<ArgumentOutOfRangeException>().With.Property("ParamName").EqualTo("days"));
}
