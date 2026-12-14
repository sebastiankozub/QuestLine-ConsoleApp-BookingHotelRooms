using System.Security.Claims;
using Commandeer.Console;
using Commandeer.Console.Commands;
using Commandeer.Console.Core;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The requests the attach pipe may reach, checked against the app's commands at startup: the mapped ones, each with
/// the mappings (<see cref="AttachRequestBuilder"/>) that cover it, plus <c>Help</c> and <c>Exit</c>, which are always
/// reachable and need no check (design D31, D32). Parsing with <see cref="Commands"/> refuses everything else as an
/// unknown command, with "did you mean" only among the mapped ones; <see cref="For"/> gives what one caller may run.
/// </summary>
internal sealed class AttachMap
{
    private readonly IReadOnlyDictionary<Type, IReadOnlyList<AttachRequestBuilder>> _mappings;
    private readonly IReadOnlyDictionary<Type, string> _names;

    private AttachMap(
        ConsoleCommands commands, IReadOnlyDictionary<Type, IReadOnlyList<AttachRequestBuilder>> mappings,
        IReadOnlyDictionary<Type, string> names)
    {
        Commands = commands;
        _mappings = mappings;
        _names = names;
    }

    /// <summary>The mapped commands with their aliases, <c>Help</c> and <c>Exit</c> included.</summary>
    public ConsoleCommands Commands { get; }

    /// <summary>Builds the map of <paramref name="setup"/> for the app's <paramref name="commands"/>.</summary>
    /// <param name="commands">The app's commands, the built-in ones included.</param>
    /// <param name="setup">What the app mapped.</param>
    /// <returns>The map.</returns>
    /// <exception cref="InvalidOperationException">A type mapped with <c>MapAttach&lt;T&gt;()</c> is not one of the app's commands.</exception>
    public static AttachMap Create(ConsoleCommands commands, AttachSetup setup)
    {
        var known = commands.Descriptors.ToDictionary(command => command.RequestType);

        var unknown = setup.Mapped.Select(mapped => mapped.Type).FirstOrDefault(type => !known.ContainsKey(type));
        if (unknown is not null)
            throw new InvalidOperationException(
                $"MapAttach<{unknown.Name}>(): {unknown.FullName} is not a command of this app. Map one of the public request types it scans.");

        var mappings = new Dictionary<Type, IReadOnlyList<AttachRequestBuilder>>();
        foreach (var command in known.Values)
        {
            var type = command.RequestType;
            if (type == typeof(HelpCommand) || type == typeof(ExitCommand))
            {
                mappings[type] = [];
                continue;
            }

            // every mapping that covers the type: one by one, as a query, as any request
            var covering = setup.Mapped.Where(mapped => mapped.Type == type).Select(mapped => mapped.Builder)
                .Concat(IsQuery(type) ? setup.Queries : [])
                .Concat(setup.All)
                .ToList();

            if (covering.Count > 0)
                mappings[type] = covering;
        }

        var names = known.Values.ToDictionary(command => command.RequestType, command => command.Name);
        return new AttachMap(commands.Restrict(mappings.Keys), mappings, names);
    }

    /// <summary>
    /// What <paramref name="caller"/> may run: the mapped commands whose every covering mapping admits it, with
    /// <c>Help</c> and <c>Exit</c>; a remote <c>Help()</c> lists these (design D31).
    /// </summary>
    /// <param name="caller">The connection's caller.</param>
    /// <returns>The commands, for parsing, and the list <c>Help()</c> answers with.</returns>
    public (ConsoleCommands Commands, IReadOnlyList<CommandInfo> Help) For(ClaimsPrincipal caller)
    {
        var allowed = _mappings
            .Where(mapping => mapping.Value.All(builder => builder.Admits(caller)))
            .Select(mapping => mapping.Key);

        var commands = Commands.Restrict(allowed);
        var help = commands.All.OrderBy(c => c.Name is "Help" ? 1 : c.Name is "Exit" ? 2 : 0).ToList().AsReadOnly();
        return (commands, help);
    }

    /// <summary>The command name of a request type, as <c>Help()</c> lists it.</summary>
    /// <param name="type">A request type of the app.</param>
    /// <returns>The name, or the type's name when it is not a command.</returns>
    public string NameOf(Type type) => _names.TryGetValue(type, out var name) ? name : type.Name;

    private static bool IsQuery(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>));
}
