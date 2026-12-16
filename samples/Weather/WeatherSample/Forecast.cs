using Commandeer.Cqrs.Abstractions;
using FluentValidation;

namespace WeatherSample;

/// <summary>Forecast(city, days): a city's weather hour by hour for whole days from today's local midnight.</summary>
/// <param name="City">One of the cities <see cref="CitiesQuery"/> lists, in any case.</param>
/// <param name="Days">How many days, from 1 to 14 (<see cref="ForecastValidator"/>).</param>
public sealed record ForecastQuery(string City, int Days) : IQuery<WeatherForecast>;

/// <summary>
/// Answers <see cref="ForecastQuery"/> from the <see cref="IWeatherStore"/>; an unknown city is an
/// <see cref="Error.NotFound"/> failure.
/// </summary>
/// <param name="store">The weather store.</param>
internal sealed class ForecastHandler(IWeatherStore store) : IQueryHandler<ForecastQuery, WeatherForecast>
{
    /// <inheritdoc />
    public Task<Result<WeatherForecast>> HandleAsync(ForecastQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult<Result<WeatherForecast>>(store.Knows(query.City)
            ? store.Forecast(query.City, query.Days)
            : Error.NotFound($"Unknown city {query.City}."));
}

/// <summary>Keeps <see cref="ForecastQuery.Days"/> between 1 and 14, before <see cref="ForecastHandler"/> runs.</summary>
internal sealed class ForecastValidator : AbstractValidator<ForecastQuery>
{
    /// <summary>Declares the one rule on <see cref="ForecastQuery.Days"/>.</summary>
    public ForecastValidator() =>
        RuleFor(q => q.Days).InclusiveBetween(1, 14).WithMessage("days must be between 1 and 14.");
}
