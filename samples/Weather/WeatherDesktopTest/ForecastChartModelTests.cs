using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using WeatherDesktop;
using WeatherSample;

namespace WeatherDesktopTest;

/// <summary>Tests for <see cref="WeatherDesktop.ForecastChartModel"/>: the chart series and when the chart redraws (slice D2, rows 1–7).</summary>
public sealed class ForecastChartModelTests
{
    private static readonly DateTime Midnight = new(2027, 1, 10);

    /// <summary>Every hour of the forecast becomes one time, in order, and the city becomes the title.</summary>
    [Test]
    public void From_KeepsEveryHourInOrder()
    {
        var forecast = Forecast("Oslo", 24);

        var model = ForecastChartModel.From(forecast);

        Assert.Multiple(() =>
        {
            Assert.That(model.City, Is.EqualTo("Oslo"));
            Assert.That(model.Times, Is.EqualTo(Enumerable.Range(0, 24).Select(h => Midnight.AddHours(h))));
        });
    }

    /// <summary>Temperature, rain and cloud cover are copied hour by hour.</summary>
    [Test]
    public void From_CopiesEachSeries()
    {
        var forecast = Forecast("Bergen", 6);

        var model = ForecastChartModel.From(forecast);

        Assert.Multiple(() =>
        {
            Assert.That(model.TemperatureC, Is.EqualTo(forecast.Hours.Select(h => h.TemperatureC)));
            Assert.That(model.RainMm, Is.EqualTo(forecast.Hours.Select(h => h.RainMm)));
            Assert.That(model.CloudCoverPercent, Is.EqualTo(forecast.Hours.Select(h => h.CloudCoverPercent)));
        });
    }

    /// <summary>A forecast without hours gives four empty series, not an error.</summary>
    [Test]
    public void From_NoHours_GivesEmptySeries()
    {
        var model = ForecastChartModel.From(new WeatherForecast("Oslo", []));

        Assert.Multiple(() =>
        {
            Assert.That(model.Times, Is.Empty);
            Assert.That(model.TemperatureC, Is.Empty);
            Assert.That(model.RainMm, Is.Empty);
            Assert.That(model.CloudCoverPercent, Is.Empty);
        });
    }

    /// <summary>A null forecast is an <see cref="ArgumentNullException"/>.</summary>
    [Test]
    public void From_Null_Throws() =>
        Assert.That(() => ForecastChartModel.From(null!), Throws.ArgumentNullException);

    /// <summary>A forecast whose hours are null is an <see cref="ArgumentNullException"/> too.</summary>
    [Test]
    public void From_NullHours_Throws() =>
        Assert.That(() => ForecastChartModel.From(new WeatherForecast("Oslo", null!)), Throws.ArgumentNullException);

    /// <summary>A successful outcome holding a forecast gives the model <c>From</c> builds.</summary>
    [Test]
    public void TryFrom_Forecast_GivesModel()
    {
        var forecast = Forecast("Oslo", 3);

        var model = ForecastChartModel.TryFrom(Outcome("Forecast(Oslo, 3)", Result.Success<object>(forecast)));

        Assert.That(model, Is.EqualTo(ForecastChartModel.From(forecast)).Using<ForecastChartModel>(SameSeries));
    }

    /// <summary>A successful outcome with another value leaves the chart as it is.</summary>
    [Test]
    public void TryFrom_OtherValue_GivesNull()
    {
        IReadOnlyList<string> cities = ["Bergen", "Oslo"];

        var model = ForecastChartModel.TryFrom(Outcome("Cities()", Result.Success<object>(cities)));

        Assert.That(model, Is.Null);
    }

    /// <summary>A failed outcome leaves the chart as it is.</summary>
    [Test]
    public void TryFrom_Failure_GivesNull()
    {
        var failed = Result.Failure<object>(Error.NotFound("Unknown city Atlantis."));

        var model = ForecastChartModel.TryFrom(Outcome("Forecast(Atlantis, 3)", failed));

        Assert.That(model, Is.Null);
    }

    private static SessionOutcome Outcome(string line, Result<object> result) =>
        new(line, OutcomeKind.Result, null, result);

    private static bool SameSeries(ForecastChartModel a, ForecastChartModel b) =>
        a.City == b.City && a.Times.SequenceEqual(b.Times) && a.TemperatureC.SequenceEqual(b.TemperatureC)
        && a.RainMm.SequenceEqual(b.RainMm) && a.CloudCoverPercent.SequenceEqual(b.CloudCoverPercent);

    private static WeatherForecast Forecast(string city, int hours) =>
        new(city, Enumerable.Range(0, hours)
            .Select(h => new HourlyWeather(Midnight.AddHours(h), -5 + h * 0.5, h % 3 * 0.4, h * 4 % 101))
            .ToList());
}
