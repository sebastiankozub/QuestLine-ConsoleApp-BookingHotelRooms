using Commandeer.Cqrs.Abstractions;

namespace WeatherSample;

/// <summary>Cities(): the cities <see cref="ForecastQuery"/> knows, sorted by name.</summary>
public sealed record CitiesQuery : IQuery<IReadOnlyList<string>>;

/// <summary>Answers <see cref="CitiesQuery"/> from the <see cref="IWeatherStore"/>.</summary>
/// <param name="store">The weather store.</param>
internal sealed class CitiesHandler(IWeatherStore store) : IQueryHandler<CitiesQuery, IReadOnlyList<string>>
{
    /// <inheritdoc />
    public Task<Result<IReadOnlyList<string>>> HandleAsync(CitiesQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult<Result<IReadOnlyList<string>>>(Result.Success(store.Cities));
}
