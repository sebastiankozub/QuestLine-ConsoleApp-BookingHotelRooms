using Commandeer.Console;
using Commandeer.Console.Commands;
using Commandeer.Console.Core;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The requests the attach pipe may reach, checked against the app's commands at startup: the mapped ones plus
/// <c>Help</c> and <c>Exit</c>, which are always reachable (design D31, D32). Parsing with <see cref="Commands"/>
/// refuses everything else as an unknown command, with "did you mean" only among the mapped ones.
/// </summary>
internal sealed class AttachMap
{
    private AttachMap(ConsoleCommands commands)
    {
        Commands = commands;
        Help = commands.All.OrderBy(c => c.Name is "Help" ? 1 : c.Name is "Exit" ? 2 : 0).ToList().AsReadOnly();
    }

    /// <summary>The mapped commands with their aliases, <c>Help</c> and <c>Exit</c> included.</summary>
    public ConsoleCommands Commands { get; }

    /// <summary>What a remote <c>Help()</c> lists: the mapped commands by name, then <c>Help</c> and <c>Exit</c>.</summary>
    public IReadOnlyList<CommandInfo> Help { get; }

    /// <summary>Builds the map of <paramref name="setup"/> for the app's <paramref name="commands"/>.</summary>
    /// <param name="commands">The app's commands, the built-in ones included.</param>
    /// <param name="setup">What the app mapped.</param>
    /// <returns>The map.</returns>
    /// <exception cref="InvalidOperationException">A type mapped with <c>MapAttach&lt;T&gt;()</c> is not one of the app's commands.</exception>
    public static AttachMap Create(ConsoleCommands commands, AttachSetup setup)
    {
        var known = commands.Descriptors.ToDictionary(command => command.RequestType);

        var unknown = setup.Mapped.FirstOrDefault(type => !known.ContainsKey(type));
        if (unknown is not null)
            throw new InvalidOperationException(
                $"MapAttach<{unknown.Name}>(): {unknown.FullName} is not a command of this app. Map one of the public request types it scans.");

        var mapped = known.Values
            .Where(command => setup.AllRequests
                || (setup.AllQueries && IsQuery(command.RequestType))
                || setup.Mapped.Contains(command.RequestType)
                || command.RequestType == typeof(HelpCommand)
                || command.RequestType == typeof(ExitCommand))
            .Select(command => command.RequestType);

        return new AttachMap(commands.Restrict(mapped));
    }

    private static bool IsQuery(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>));
}
