using Commandeer.Console;
using WeatherSample;

namespace WeatherDesktop;

/// <summary>
/// The series <see cref="ForecastChart"/> draws for one <see cref="WeatherForecast"/>, one value per hour, kept as
/// plain lists so they can be tested without a window. <see cref="TryFrom"/> decides whether an outcome redraws
/// the chart at all.
/// </summary>
/// <param name="City">The forecast's city, shown as the chart's title.</param>
/// <param name="Times">The start of each hour, in local wall-clock time.</param>
/// <param name="TemperatureC">Air temperature per hour in °C: a line on the left axis.</param>
/// <param name="RainMm">Rain per hour in mm: bars on the right axis.</param>
/// <param name="CloudCoverPercent">Cloud cover per hour, 0–100 %: a shaded area.</param>
internal sealed record ForecastChartModel(
    string City,
    IReadOnlyList<DateTime> Times,
    IReadOnlyList<double> TemperatureC,
    IReadOnlyList<double> RainMm,
    IReadOnlyList<int> CloudCoverPercent)
{
    /// <summary>Builds the series from a forecast's hours, in the order the forecast gives them.</summary>
    /// <param name="forecast">The forecast <see cref="ForecastQuery"/> returned.</param>
    /// <returns>The model, with empty series for a forecast without hours.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="forecast"/> is <see langword="null"/>.</exception>
    public static ForecastChartModel From(WeatherForecast forecast)
    {
        ArgumentNullException.ThrowIfNull(forecast);

        return new(
            forecast.City,
            forecast.Hours.Select(h => h.Time).ToList(),
            forecast.Hours.Select(h => h.TemperatureC).ToList(),
            forecast.Hours.Select(h => h.RainMm).ToList(),
            forecast.Hours.Select(h => h.CloudCoverPercent).ToList());
    }

    /// <summary>
    /// The model for an outcome whose value is a <see cref="WeatherForecast"/>, or <see langword="null"/> for any
    /// other outcome (a failure, another value), so the chart keeps what it shows.
    /// </summary>
    /// <param name="outcome">An outcome the session passed to the form's <see cref="EventSink"/>.</param>
    /// <returns>The model to draw, or <see langword="null"/> to leave the chart as it is.</returns>
    public static ForecastChartModel? TryFrom(SessionOutcome outcome) =>
        outcome.Result is { IsSuccess: true, Value: WeatherForecast forecast } ? From(forecast) : null;
}
