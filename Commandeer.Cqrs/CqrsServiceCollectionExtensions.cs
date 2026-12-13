using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// Registers the CQRS pipeline of <c>Commandeer.Cqrs.Abstractions</c> in an <see cref="IServiceCollection"/>, so
/// any host (the console app, ASP.NET, a test) can send requests through <see cref="IDispatcher"/>.
/// </summary>
public static class CqrsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the dispatcher and every handler and validator found in <paramref name="assemblies"/>.
    /// A request may have one handler only.
    /// </summary>
    /// <remarks>
    /// One singleton dispatcher is registered behind <see cref="ICommandDispatcher"/>,
    /// <see cref="IQueryDispatcher"/> and <see cref="IDispatcher"/>; each concrete, non-generic implementation of
    /// <see cref="IRequestHandler{TRequest, TResponse}"/> or <see cref="IValidator{TRequest}"/> is registered as
    /// transient. Handlers registered before this call count against the one-handler rule.
    /// </remarks>
    /// <param name="services">The collection to add to.</param>
    /// <param name="assemblies">Where to look for handlers and validators; duplicates are ignored.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="InvalidOperationException">Two handlers answer the same request type.</exception>
    public static IServiceCollection AddCommandeerCqrs(this IServiceCollection services, params Assembly[] assemblies)
    {
        services.AddSingleton<Dispatcher>();
        services.AddSingleton<IDispatcher>(provider => provider.GetRequiredService<Dispatcher>());
        services.AddSingleton<ICommandDispatcher>(provider => provider.GetRequiredService<Dispatcher>());
        services.AddSingleton<IQueryDispatcher>(provider => provider.GetRequiredService<Dispatcher>());

        var types = assemblies
            .Distinct()
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false });

        foreach (var type in types)
        {
            foreach (var contract in type.GetInterfaces().Where(i => i.IsGenericType))
            {
                var definition = contract.GetGenericTypeDefinition();

                if (definition == typeof(IRequestHandler<,>))
                {
                    var existing = services.FirstOrDefault(d => d.ServiceType == contract);
                    if (existing is not null)
                        throw new InvalidOperationException(
                            $"Two handlers for {contract.GetGenericArguments()[0].Name}: {existing.ImplementationType?.Name} and {type.Name}.");

                    services.AddTransient(contract, type);
                }
                else if (definition == typeof(IValidator<>))
                {
                    services.AddTransient(contract, type);
                }
            }
        }

        return services;
    }
}
