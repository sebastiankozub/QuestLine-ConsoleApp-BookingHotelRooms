using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using QuickConsole.Abstractions;

namespace QuickConsole.Cqrs;

public static class CqrsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the dispatcher and every handler and validator found in <paramref name="assemblies"/>.
    /// A request may have one handler only.
    /// </summary>
    public static IServiceCollection AddQuickCqrs(this IServiceCollection services, params Assembly[] assemblies)
    {
        services.AddSingleton<IDispatcher, Dispatcher>();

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
