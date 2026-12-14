using Commandeer.Cqrs.Abstractions;

namespace WeatherSample;

/// <summary>
/// AddReading(city, time, temperatureC, rainMm, cloudCoverPercent): stores a measured hour, which replaces the hour
/// it falls in (12:30 replaces 12:00) in every later <see cref="ForecastQuery"/>.
/// </summary>
/// <param name="City">One of the cities <see cref="CitiesQuery"/> lists, in any case.</param>
/// <param name="Time">When it was measured, in local wall-clock time, e.g. <c>2027-01-10T12:00</c>.</param>
/// <param name="TemperatureC">Air temperature in degrees Celsius.</param>
/// <param name="RainMm">Rain during the hour, in millimetres; not negative.</param>
/// <param name="CloudCoverPercent">How much of the sky is covered, from 0 to 100.</param>
public sealed record AddReadingCommand(string City, DateTime Time, double TemperatureC, double RainMm, int CloudCoverPercent)
    : ICommand;

/// <summary>
/// Answers <see cref="AddReadingCommand"/> by adding the reading to the <see cref="IWeatherStore"/>; an unknown
/// city is an <see cref="Error.NotFound"/> failure.
/// </summary>
/// <param name="store">The weather store.</param>
internal sealed class AddReadingHandler(IWeatherStore store) : ICommandHandler<AddReadingCommand>
{
    /// <inheritdoc />
    public Task<Result<Unit>> HandleAsync(AddReadingCommand command, CancellationToken cancellationToken = default)
    {
        if (!store.Knows(command.City))
            return Task.FromResult<Result<Unit>>(Error.NotFound($"Unknown city {command.City}."));

        store.Add(command.City,
            new HourlyWeather(command.Time, command.TemperatureC, command.RainMm, command.CloudCoverPercent));

        return Task.FromResult<Result<Unit>>(Unit.Value);
    }
}

/// <summary>
/// Rejects readings that cannot happen, before <see cref="AddReadingHandler"/> runs: a temperature or rain that is not a
/// finite number (<c>NaN</c> and <c>Infinity</c> parse as numbers), rain below 0 mm or cloud cover outside 0–100 %.
/// </summary>
internal sealed class AddReadingValidator : IValidator<AddReadingCommand>
{
    /// <inheritdoc />
    public Result Validate(AddReadingCommand command)
    {
        var details = new List<ErrorDetail>();

        if (!double.IsFinite(command.TemperatureC))
            details.Add(new ErrorDetail("temperatureC", "must be a finite number."));

        if (!double.IsFinite(command.RainMm))
            details.Add(new ErrorDetail("rainMm", "must be a finite number."));
        else if (command.RainMm < 0)
            details.Add(new ErrorDetail("rainMm", "must not be negative."));

        if (command.CloudCoverPercent is < 0 or > 100)
            details.Add(new ErrorDetail("cloudCoverPercent", "must be between 0 and 100."));

        return details.Count == 0
            ? Result.Success()
            : Error.Validation("The reading is not valid.", [.. details]);
    }
}
