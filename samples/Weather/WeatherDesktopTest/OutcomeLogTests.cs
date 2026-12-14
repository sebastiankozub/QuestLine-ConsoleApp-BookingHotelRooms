using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using WeatherDesktop;
using WeatherSample;

namespace WeatherDesktopTest;

/// <summary>Tests for <see cref="WeatherDesktop.OutcomeLog"/>: the log line for each outcome (slice D2, rows 8–10).</summary>
public sealed class OutcomeLogTests
{
    /// <summary>A forecast (drawn by the chart) or a command's <c>Unit</c> shows only the tick and the line.</summary>
    [Test]
    public void Line_ForecastOrUnit_ShowsLineOnly()
    {
        var forecast = new WeatherForecast("Oslo", [new HourlyWeather(new DateTime(2027, 1, 10), 1.5, 0, 40)]);
        const string reading = "AddReading(Oslo, 2027-01-10T12:00, 3.5, 0.2, 80)";

        Assert.Multiple(() =>
        {
            Assert.That(OutcomeLog.Line(Outcome("Forecast(Oslo, 3)", Result.Success<object>(forecast))),
                Is.EqualTo("✓ Forecast(Oslo, 3)"));
            Assert.That(OutcomeLog.Line(Outcome(reading, Result.Success<object>(Unit.Value))),
                Is.EqualTo($"✓ {reading}"));
        });
    }

    /// <summary>A list value is joined with commas after the line.</summary>
    [Test]
    public void Line_List_JoinsItems()
    {
        IReadOnlyList<string> cities = ["Bergen", "Oslo", "Stavanger", "Tromso", "Trondheim"];

        var line = OutcomeLog.Line(Outcome("Cities()", Result.Success<object>(cities)));

        Assert.That(line, Is.EqualTo("✓ Cities(): Bergen, Oslo, Stavanger, Tromso, Trondheim"));
    }

    /// <summary>A failure shows a cross, the line and the error message, with details in parentheses.</summary>
    [Test]
    public void Line_Failure_ShowsErrorInline()
    {
        var unknownCity = Error.NotFound("Unknown city Atlantis.");
        var tooManyDays = Error.Validation("days must be between 1 and 14.", new ErrorDetail("days", "must be between 1 and 14."));
        var unknownCommand = Error.Parse("Command 'Rain' not found. Try Help().");

        Assert.Multiple(() =>
        {
            Assert.That(OutcomeLog.Line(Outcome("Forecast(Atlantis, 3)", Result.Failure<object>(unknownCity))),
                Is.EqualTo("✗ Forecast(Atlantis, 3): Unknown city Atlantis."));
            Assert.That(OutcomeLog.Line(Outcome("Forecast(Oslo, 20)", Result.Failure<object>(tooManyDays))),
                Is.EqualTo("✗ Forecast(Oslo, 20): days must be between 1 and 14. (days: must be between 1 and 14.)"));
            Assert.That(OutcomeLog.Line(Outcome("Rain()", Result.Failure<object>(unknownCommand))),
                Is.EqualTo("✗ Rain(): Command 'Rain' not found. Try Help()."));
        });
    }

    private static SessionOutcome Outcome(string line, Result<object> result) =>
        new(line, OutcomeKind.Result, null, result);
}
