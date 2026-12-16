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
            Assert.That(result.IsValid, Is.True);
            return;
        }

        Assert.That(result.Errors.Select(e => (e.PropertyName, e.ErrorMessage)),
            Is.EqualTo(new[] { ("Days", "days must be between 1 and 14.") }));
    }
}
