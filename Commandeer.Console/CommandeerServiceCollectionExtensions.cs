using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Console.Commands;
using Commandeer.Console.Core;
using Commandeer.Cqrs;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console;

/// <summary>
/// Registers Commandeer in any <see cref="IServiceCollection"/>: the commands, the CQRS pipeline and an
/// <see cref="ICommandSessionFactory"/>. <see cref="CommandeerApp"/> uses the same registration, so a form, an
/// ASP.NET app and a test get the session the console app gets.
/// </summary>
public static class CommandeerServiceCollectionExtensions
{
    /// <summary>
    /// Registers the commands found in <paramref name="assemblies"/> (their public request types, plus <c>Help</c>
    /// and <c>Exit</c>), the dispatcher with every handler and validator there
    /// (<see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Assembly[])"/>), and an
    /// <see cref="ICommandSessionFactory"/>.
    /// </summary>
    /// <remarks>
    /// Checks right away that every command has exactly one handler, so a handler the app registers itself must be
    /// registered before this call. Then build the provider and create sessions with
    /// <see cref="ICommandSessionFactory.CreateSession"/>.
    /// </remarks>
    /// <param name="services">The container to add to.</param>
    /// <param name="assemblies">Where requests, handlers and validators are; at least one.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="assemblies"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="assemblies"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">
    /// A command is declared badly, has no handler, or has two handlers; or <c>AddCommandeer</c> was already called on
    /// <paramref name="services"/>.
    /// </exception>
    public static IServiceCollection AddCommandeer(this IServiceCollection services, params Assembly[] assemblies) =>
        AddCommandeerWithAliases(services, assemblies, aliases: null);

    /// <summary>
    /// <see cref="AddCommandeer(IServiceCollection, Assembly[])"/> with aliases, as <see cref="CommandeerApp.Aliases"/>
    /// gives them to a console app: for a host that builds its own container, such as a generic-host or ASP.NET app.
    /// The aliases add to the ones declared with <see cref="Commands.ConsoleCommandAttribute.Aliases"/>.
    /// </summary>
    /// <param name="services">The container to add to.</param>
    /// <param name="aliases">
    /// Command name to alias, such as <c>["Count"] = "c"</c>; <c>Help</c> and <c>Exit</c> can be aliased too.
    /// </param>
    /// <param name="assemblies">Where requests, handlers and validators are; at least one.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="services"/>, <paramref name="aliases"/> or <paramref name="assemblies"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="assemblies"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">
    /// An alias names an unknown command or is taken twice, a command is declared badly, has no handler, or has two
    /// handlers; or <c>AddCommandeer</c> was already called on <paramref name="services"/>.
    /// </exception>
    public static IServiceCollection AddCommandeer(
        this IServiceCollection services, IReadOnlyDictionary<string, string> aliases, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        return AddCommandeerWithAliases(services, assemblies, new Dictionary<string, string>(aliases));
    }

    /// <summary>
    /// <see cref="AddCommandeer(IServiceCollection, Assembly[])"/> with aliases, for <see cref="CommandeerApp.Aliases"/>
    /// and the public alias overload.
    /// </summary>
    /// <param name="services">The container to add to.</param>
    /// <param name="assemblies">Where requests, handlers and validators are; at least one.</param>
    /// <param name="aliases">Command name to alias; none when null.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="assemblies"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="assemblies"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">
    /// A command is declared badly, has no handler, or has two handlers.
    /// </exception>
    internal static IServiceCollection AddCommandeerWithAliases(
        IServiceCollection services, Assembly[] assemblies, IReadOnlyDictionary<string, string>? aliases)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(assemblies);
        if (assemblies.Length == 0)
            throw new ArgumentException("Pass at least one assembly to scan for commands and handlers.", nameof(assemblies));

        // a second call would register every handler again and fail on "Two handlers", which hides the cause
        if (services.Any(service => service.ServiceType == typeof(ICommandSessionFactory)))
            throw new InvalidOperationException(
                "AddCommandeer was already called on this container: call it once, with every assembly to scan.");

        // only public request types become commands
        var types = assemblies.Distinct()
            .SelectMany(a => a.GetExportedTypes())
            .Append(typeof(HelpCommand))
            .Append(typeof(ExitCommand));

        // built now, so that bad command declarations stop the app before it starts
        var commands = new ConsoleCommands(types, aliases);
        services.AddSingleton(commands);
        services.AddCommandeerCqrs(assemblies);
        services.AddSingleton<CommandSessionFactory>();
        services.AddSingleton<ICommandSessionFactory>(provider => provider.GetRequiredService<CommandSessionFactory>());

        EnsureEveryCommandHasAHandler(services, commands);

        return services;
    }

    // Scanned handlers and the ones the app registered itself both count. Help and Exit are answered by the session.
    private static void EnsureEveryCommandHasAHandler(IServiceCollection services, ConsoleCommands commands)
    {
        var missing = commands.Descriptors
            .Where(command => command.RequestType != typeof(HelpCommand) && command.RequestType != typeof(ExitCommand))
            .Where(command => !services.Any(service => service.ServiceType == HandlerContract(command)))
            .OrderBy(command => command.Name, StringComparer.Ordinal)
            .Select(command => $"Command '{command.Name}' has no handler: add a class implementing {HandlerToWrite(command)}.")
            .ToList();

        if (missing.Count > 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, missing));
    }

    private static Type HandlerContract(CommandDescriptor command) =>
        typeof(IRequestHandler<,>).MakeGenericType(command.RequestType, command.ResponseType);

    // the contract the developer would write, by the request's kind
    private static string HandlerToWrite(CommandDescriptor command)
    {
        var (request, response) = (command.RequestType, command.ResponseType);

        if (typeof(ICommand).IsAssignableFrom(request))
            return $"ICommandHandler<{DisplayName(request)}>";

        var kind = Implements(request, typeof(ICommand<>)) ? "ICommandHandler"
            : Implements(request, typeof(IQuery<>)) ? "IQueryHandler"
            : "IRequestHandler";

        return $"{kind}<{DisplayName(request)}, {DisplayName(response)}>";
    }

    // List<int> instead of List`1
    private static string DisplayName(Type type) =>
        type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(DisplayName))}>"
            : type.Name;

    private static bool Implements(Type type, Type genericInterface) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == genericInterface);
}
