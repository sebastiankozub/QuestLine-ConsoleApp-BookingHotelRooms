namespace WeatherSample;

/// <summary>
/// The weather in one city for one hour: temperature, rain and cloud cover. A <see cref="WeatherForecast"/> holds
/// one per hour; <see cref="AddReadingCommand"/> stores a measured one in place of the generated hour.
/// </summary>
/// <param name="Time">The start of the hour, in local wall-clock time.</param>
/// <param name="TemperatureC">Air temperature in degrees Celsius.</param>
/// <param name="RainMm">Rain during the hour, in millimetres; never negative.</param>
/// <param name="CloudCoverPercent">How much of the sky is covered, from 0 to 100.</param>
public sealed record HourlyWeather(DateTime Time, double TemperatureC, double RainMm, int CloudCoverPercent);

/// <summary>
/// The answer to <see cref="ForecastQuery"/>: a city's weather hour by hour, from today's local midnight. The
/// weather desktop and web apps draw it as a chart.
/// </summary>
/// <param name="City">The city's name as <see cref="CitiesQuery"/> lists it.</param>
/// <param name="Hours">One <see cref="HourlyWeather"/> per hour, in time order.</param>
public sealed record WeatherForecast(string City, IReadOnlyList<HourlyWeather> Hours);
