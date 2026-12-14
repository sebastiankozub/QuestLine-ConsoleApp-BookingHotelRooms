using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace WeatherSample;

/// <summary>
/// Registers what the weather requests need. Call it before <c>AddCommandeer</c> with the assembly of
/// <see cref="ForecastQuery"/>, which finds the requests, handlers and validators.
/// </summary>
public static class WeatherServices
{
    /// <summary>
    /// Adds the generated, in-memory <see cref="IWeatherStore"/> as a singleton and the system
    /// <see cref="TimeProvider"/>, unless the host registered its own clock.
    /// </summary>
    /// <param name="services">The container to add to.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddWeatherSample(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IWeatherStore, GeneratedWeatherStore>();
        return services;
    }
}
