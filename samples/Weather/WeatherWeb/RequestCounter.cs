namespace WeatherWeb;

/// <summary>
/// Counts the HTTP requests the weather endpoints answered: the app's own singleton, incremented by
/// <c>GET /api/cities</c> and <c>GET /api/forecast</c> and read by <see cref="RequestsHandler"/>, so
/// <c>-r "Requests()"</c> sees what the endpoints changed. Safe to call from many threads.
/// </summary>
internal sealed class RequestCounter
{
    private int _value;

    /// <summary>The number of requests counted so far.</summary>
    public int Value => Volatile.Read(ref _value);

    /// <summary>Counts one more request.</summary>
    public void Increment() => Interlocked.Increment(ref _value);
}
