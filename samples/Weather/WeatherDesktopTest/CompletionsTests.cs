using Commandeer.Console;
using WeatherDesktop;

namespace WeatherDesktopTest;

/// <summary>Tests for <see cref="WeatherDesktop.Completions"/>: the text box's auto-complete list (slice D2, row 11).</summary>
public sealed class CompletionsTests
{
    /// <summary>Each command name once, with an opening parenthesis, sorted; built-ins included.</summary>
    [Test]
    public void From_NamesWithParenthesis()
    {
        CommandInfo[] commands =
        [
            new("Forecast", "Forecast(city, days)"),
            new("AddReading", "AddReading(city, time, temperatureC, rainMm, cloudCoverPercent)"),
            new("Help", "Help()"),
            new("Cities", "Cities()"),
            new("Forecast", "Forecast(city, days)"),
            new("Exit", "Exit()"),
        ];

        var completions = Completions.From(commands);

        Assert.That(completions, Is.EqualTo(new[] { "AddReading(", "Cities(", "Exit(", "Forecast(", "Help(" }));
    }
}
