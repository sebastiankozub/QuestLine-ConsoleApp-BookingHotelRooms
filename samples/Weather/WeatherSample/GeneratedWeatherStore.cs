namespace WeatherSample;

/// <summary>
/// An <see cref="IWeatherStore"/> that makes up plausible weather with no network: each city and date has its own
/// seed, so the same city and day always give the same hours. Readings are kept in memory only.
/// </summary>
/// <param name="time">Where "today" comes from.</param>
internal sealed class GeneratedWeatherStore(TimeProvider time) : IWeatherStore
{
    /// <summary>A city's climate: yearly mean and swing in °C, and the chance that a cloudy hour rains.</summary>
    private sealed record Climate(string Name, double MeanC, double SeasonalSwingC, double RainChance);

    private static readonly Climate[] Climates =
    [
        new("Bergen", 8, 7, 0.6),
        new("Oslo", 6, 11, 0.35),
        new("Stavanger", 8, 7, 0.5),
        new("Tromso", 3, 9, 0.4),
        new("Trondheim", 5.5, 9, 0.4),
    ];

    private readonly Dictionary<(string City, DateTime Hour), HourlyWeather> _readings = [];
    private readonly object _lock = new();

    /// <inheritdoc />
    public IReadOnlyList<string> Cities { get; } = Climates.Select(c => c.Name).Order(StringComparer.Ordinal).ToList().AsReadOnly();

    /// <inheritdoc />
    public bool Knows(string city) => Find(city) is not null;

    /// <inheritdoc />
    public WeatherForecast Forecast(string city, int days)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        var climate = Find(city) ?? throw UnknownCity(city);
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var hours = new List<HourlyWeather>(days * 24);

        lock (_lock)
        {
            for (var day = 0; day < days; day++)
                hours.AddRange(Generate(climate, today.AddDays(day))
                    .Select(h => _readings.GetValueOrDefault((climate.Name, h.Time), h)));
        }

        return new WeatherForecast(climate.Name, hours);
    }

    /// <inheritdoc />
    public void Add(string city, HourlyWeather reading)
    {
        var climate = Find(city) ?? throw UnknownCity(city);
        var hour = reading.Time.Date.AddHours(reading.Time.Hour);

        lock (_lock)
            _readings[(climate.Name, hour)] = reading with { Time = hour };
    }

    private static Climate? Find(string city) =>
        Climates.FirstOrDefault(c => string.Equals(c.Name, city, StringComparison.OrdinalIgnoreCase));

    private static ArgumentException UnknownCity(string city) =>
        new($"Unknown city {city}; check IWeatherStore.Knows first.", nameof(city));

    /// <summary>The 24 hours of <paramref name="date"/>, from a seed of the city and the date only.</summary>
    private static IEnumerable<HourlyWeather> Generate(Climate climate, DateOnly date)
    {
        var random = new Random(Seed(climate.Name, date));
        var midnight = date.ToDateTime(TimeOnly.MinValue);

        // coldest in mid-January, warmest in mid-July
        var seasonal = climate.MeanC - climate.SeasonalSwingC * Math.Cos(2 * Math.PI * (date.DayOfYear - 15) / 365.0);
        var dayOffset = random.NextDouble() * 6 - 3;
        var dayCloud = random.NextDouble() * 100;

        for (var hour = 0; hour < 24; hour++)
        {
            // warmest in mid-afternoon
            var daily = 4 * Math.Sin(2 * Math.PI * (hour - 9) / 24);
            var temperature = Math.Round(seasonal + dayOffset + daily + random.NextDouble() - 0.5, 1);
            var cloud = (int)Math.Round(Math.Clamp(dayCloud + random.NextDouble() * 30 - 15, 0, 100));
            var rains = random.NextDouble() < climate.RainChance;
            var rain = cloud >= 60 && rains ? Math.Round(0.1 + random.NextDouble() * 2.5, 1) : 0;

            yield return new HourlyWeather(midnight.AddHours(hour), temperature, rain, cloud);
        }
    }

    /// <summary>
    /// A seed that is the same in every process and .NET version: FNV-1a of the upper-case name with the day
    /// number. <see cref="string.GetHashCode()"/> would change on every run.
    /// </summary>
    private static int Seed(string city, DateOnly date)
    {
        var hash = 2166136261u;
        foreach (var c in city.ToUpperInvariant())
            hash = unchecked((hash ^ c) * 16777619u);

        return unchecked((int)(hash * 397u ^ (uint)date.DayNumber));
    }
}
