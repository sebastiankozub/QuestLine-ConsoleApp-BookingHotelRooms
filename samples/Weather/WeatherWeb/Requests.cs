using Commandeer.Cqrs.Abstractions;

namespace WeatherWeb;

/// <summary>
/// Requests(): how many HTTP requests the weather endpoints answered since the app started, from the app's own
/// <see cref="RequestCounter"/>. An investigation query that lives in the web app itself.
/// </summary>
public sealed record RequestsQuery : IQuery<int>;

/// <summary>Answers <see cref="RequestsQuery"/> from the <see cref="RequestCounter"/> the endpoints increment.</summary>
/// <param name="counter">The app's request counter, the singleton the endpoints use.</param>
internal sealed class RequestsHandler(RequestCounter counter) : IQueryHandler<RequestsQuery, int>
{
    /// <inheritdoc />
    public Task<Result<int>> HandleAsync(RequestsQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Success(counter.Value));
}
