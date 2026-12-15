using System.Globalization;
using WeatherSample;

namespace WeatherWebTest;

/// <summary>
/// The reading the web tests add, -4 °C, 5 mm of rain, 100 % cloud: the generator never makes more than 2.6 mm in an
/// hour (guarded by <c>GeneratedWeatherStoreTests.GeneratedRain_IsAtMost_2_6_mm</c>), so a test that finds it knows it
/// was added and not generated (slice F24).
/// </summary>
internal static class TestReading
{
    /// <summary>The test reading at <paramref name="noon"/>.</summary>
    /// <param name="noon">The hour the test adds the reading for, read once per test.</param>
    /// <returns>The reading as the store and the forecast give it back.</returns>
    public static HourlyWeather At(DateTime noon) => new(noon, -4, 5, 100);

    /// <summary>The <c>AddReading</c> line that adds the test reading for Oslo at <paramref name="noon"/>.</summary>
    /// <param name="noon">The hour the test adds the reading for, read once per test.</param>
    /// <returns>The line for <c>-r</c>.</returns>
    public static string Line(DateTime noon) =>
        $"AddReading(Oslo, {noon.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)}, -4, 5, 100)";
}
