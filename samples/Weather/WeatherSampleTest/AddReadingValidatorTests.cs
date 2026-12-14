using Commandeer.Cqrs.Abstractions;
using WeatherSample;

namespace WeatherSampleTest;

public class AddReadingValidatorTests
{
    [TestCase(0.0, 101, new[] { "cloudCoverPercent" })]
    [TestCase(0.0, -1, new[] { "cloudCoverPercent" })]
    [TestCase(-0.1, 50, new[] { "rainMm" })]
    [TestCase(-0.1, 101, new[] { "rainMm", "cloudCoverPercent" })]
    [TestCase(0.0, 0, new string[0])]
    [TestCase(0.0, 100, new string[0])]
    public void Values_MustBePlausible(double rainMm, int cloudCoverPercent, string[] badFields)
    {
        var command = new AddReadingCommand("Oslo", new DateTime(2027, 1, 10, 12, 0, 0), 3.5, rainMm, cloudCoverPercent);

        var result = new AddReadingValidator().Validate(command);

        if (badFields.Length == 0)
        {
            Assert.That(result.IsSuccess, Is.True);
            return;
        }

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
            Assert.That(result.Error.Details.Select(d => d.Field), Is.EqualTo(badFields));
        });
    }
}
