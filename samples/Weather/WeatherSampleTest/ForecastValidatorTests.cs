using Commandeer.Cqrs.Abstractions;
using WeatherSample;

namespace WeatherSampleTest;

public class ForecastValidatorTests
{
    [TestCase(0, false)]
    [TestCase(15, false)]
    [TestCase(-1, false)]
    [TestCase(1, true)]
    [TestCase(14, true)]
    public void Days_MustBeBetween1And14(int days, bool valid)
    {
        var result = new ForecastValidator().Validate(new ForecastQuery("Oslo", days));

        if (valid)
        {
            Assert.That(result.IsSuccess, Is.True);
            return;
        }

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
            Assert.That(result.Error.Details, Is.EqualTo(new[] { new ErrorDetail("days", "must be between 1 and 14.") }));
        });
    }
}
