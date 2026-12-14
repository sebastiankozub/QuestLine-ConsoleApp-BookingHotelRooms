namespace WeatherSample;

/// <summary>
/// Where the weather handlers read and write: the known cities, their hourly weather and readings added with
/// <see cref="AddReadingCommand"/>. <see cref="WeatherServices.AddWeatherSample"/> registers a generated,
/// in-memory store unless the host registered its own first.
/// </summary>
/// <remarks>One instance is shared by every request, so an implementation must be safe to call from many threads.</remarks>
public interface IWeatherStore
{
    /// <summary>The known cities, sorted by name.</summary>
    IReadOnlyList<string> Cities { get; }

    /// <summary>Whether <paramref name="city"/> is one of <see cref="Cities"/>, ignoring case.</summary>
    /// <param name="city">The name to look up.</param>
    /// <returns><see langword="true"/> for a known city.</returns>
    bool Knows(string city);

    /// <summary>
    /// The weather in <paramref name="city"/> for <paramref name="days"/> whole days from today's local midnight,
    /// with any added readings in place of the hours they fall in.
    /// </summary>
    /// <param name="city">A known city, in any case.</param>
    /// <param name="days">How many days, at least 1.</param>
    /// <returns>The forecast, named as <see cref="Cities"/> lists the city.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="days"/> is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="city"/> is not known; check with <see cref="Knows"/>.</exception>
    WeatherForecast Forecast(string city, int days);

    /// <summary>
    /// Stores a measured hour for <paramref name="city"/>. It replaces the hour its time falls in (12:30 replaces
    /// 12:00) in every later <see cref="Forecast"/>.
    /// </summary>
    /// <param name="city">A known city, in any case.</param>
    /// <param name="reading">The measured weather; its time is rounded down to the hour.</param>
    /// <exception cref="ArgumentException"><paramref name="city"/> is not known; check with <see cref="Knows"/>.</exception>
    void Add(string city, HourlyWeather reading);
}
