using Commandeer.Cqrs.Abstractions;
using FluentValidation;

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
/// Raised by <see cref="AddReadingHandler"/> once a measured hour has been stored, and published after
/// <see cref="AddReadingCommand"/> succeeds to every <see cref="IEventHandler{TEvent}"/> of it.
/// </summary>
/// <param name="City">The city as the command named it.</param>
/// <param name="Reading">The measured hour, as it was given.</param>
public sealed record ReadingAdded(string City, HourlyWeather Reading) : IEvent;

/// <summary>
/// Answers <see cref="AddReadingCommand"/> by adding the reading to the <see cref="IWeatherStore"/> and raising
/// <see cref="ReadingAdded"/>; an unknown city is an <see cref="Error.NotFound"/> failure and raises nothing.
/// </summary>
/// <param name="store">The weather store.</param>
/// <param name="events">Where the handler raises <see cref="ReadingAdded"/>.</param>
internal sealed class AddReadingHandler(IWeatherStore store, IEventCollector events) : ICommandHandler<AddReadingCommand>
{
    /// <inheritdoc />
    public Task<Result<Unit>> HandleAsync(AddReadingCommand command, CancellationToken cancellationToken = default)
    {
        if (!store.Knows(command.City))
            return Task.FromResult<Result<Unit>>(Error.NotFound($"Unknown city {command.City}."));

        var reading = new HourlyWeather(command.Time, command.TemperatureC, command.RainMm, command.CloudCoverPercent);
        store.Add(command.City, reading);
        events.Raise(new ReadingAdded(command.City, reading));

        return Task.FromResult<Result<Unit>>(Unit.Value);
    }
}

/// <summary>
/// Rejects readings that cannot happen, before <see cref="AddReadingHandler"/> runs: a temperature or rain that is not a
/// finite number (<c>NaN</c> and <c>Infinity</c> parse as numbers), rain below 0 mm or cloud cover outside 0–100 %.
/// </summary>
internal sealed class AddReadingValidator : AbstractValidator<AddReadingCommand>
{
    /// <summary>Declares the rules; the rain rule stops at its first failure, so NaN is only "not finite".</summary>
    public AddReadingValidator()
    {
        RuleFor(c => c.TemperatureC).Must(double.IsFinite).WithMessage("temperatureC must be a finite number.");
        RuleFor(c => c.RainMm).Cascade(CascadeMode.Stop)
            .Must(double.IsFinite).WithMessage("rainMm must be a finite number.")
            .GreaterThanOrEqualTo(0).WithMessage("rainMm must not be negative.");
        RuleFor(c => c.CloudCoverPercent).InclusiveBetween(0, 100)
            .WithMessage("cloudCoverPercent must be between 0 and 100.");
    }
}
