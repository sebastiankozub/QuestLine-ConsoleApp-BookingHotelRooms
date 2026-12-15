using WeatherSample;

namespace WeatherSampleTest;

public class AddReadingValidatorTests
{
    private static readonly Dictionary<string, string> Texts = new()
    {
        ["TemperatureC"] = "temperatureC must be a finite number.",
        ["RainMm finite"] = "rainMm must be a finite number.",
        ["RainMm"] = "rainMm must not be negative.",
        ["CloudCoverPercent"] = "cloudCoverPercent must be between 0 and 100.",
    };

    /// <summary>The failures as (property, text) pairs, the expected ones looked up by key in <see cref="Texts"/>.</summary>
    private static (string, string)[] Expected(string[] keys) =>
        keys.Select(k => (k.Split(' ')[0], Texts[k])).ToArray();

    [TestCase(0.0, 101, new[] { "CloudCoverPercent" })]
    [TestCase(0.0, -1, new[] { "CloudCoverPercent" })]
    [TestCase(-0.1, 50, new[] { "RainMm" })]
    [TestCase(-0.1, 101, new[] { "RainMm", "CloudCoverPercent" })]
    [TestCase(0.0, 0, new string[0])]
    [TestCase(0.0, 100, new string[0])]
    public void Values_MustBePlausible(double rainMm, int cloudCoverPercent, string[] bad)
    {
        var command = new AddReadingCommand("Oslo", new DateTime(2027, 1, 10, 12, 0, 0), 3.5, rainMm, cloudCoverPercent);

        var result = new AddReadingValidator().Validate(command);

        Assert.That(result.Errors.Select(e => (e.PropertyName, e.ErrorMessage)), Is.EqualTo(Expected(bad)));
    }

    [TestCase(double.NaN, 0.0, new[] { "TemperatureC" })]
    [TestCase(double.PositiveInfinity, 0.0, new[] { "TemperatureC" })]
    [TestCase(3.5, double.NaN, new[] { "RainMm finite" })]
    [TestCase(3.5, double.PositiveInfinity, new[] { "RainMm finite" })]
    [TestCase(double.NegativeInfinity, double.NaN, new[] { "TemperatureC", "RainMm finite" })]
    public void Values_MustBeFinite(double temperatureC, double rainMm, string[] bad)
    {
        var command = new AddReadingCommand("Oslo", new DateTime(2027, 1, 10, 12, 0, 0), temperatureC, rainMm, 50);

        var result = new AddReadingValidator().Validate(command);

        Assert.That(result.Errors.Select(e => (e.PropertyName, e.ErrorMessage)), Is.EqualTo(Expected(bad)));
    }
}
