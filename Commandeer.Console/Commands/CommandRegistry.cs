using System.Reflection;
using Commandeer.App;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Commands;

/// <summary>
/// Everything known about one command at startup: built by <see cref="CommandRegistry"/> from a request type and
/// used by <see cref="ArgumentBinder"/> to create the request.
/// </summary>
internal sealed class CommandDescriptor
{
    /// <summary>The command's name; see <see cref="CommandInfo.Name"/>.</summary>
    public required string Name { get; init; }

    /// <summary>The usage text; see <see cref="CommandInfo.Usage"/>.</summary>
    public required string Usage { get; init; }

    /// <summary>The <see cref="IRequest{TResponse}"/> type the command creates.</summary>
    public required Type RequestType { get; init; }

    /// <summary><c>TResponse</c> of the <see cref="IRequest{TResponse}"/> the request implements.</summary>
    public required Type ResponseType { get; init; }

    /// <summary>The constructor's parameters, bound from the command line in order.</summary>
    public required ParameterInfo[] Parameters { get; init; }

    /// <summary>Builds the request from values for <see cref="Parameters"/>.</summary>
    public required Func<object?[], object> Create { get; init; }
}

/// <summary>
/// Console commands built from request types. Problems in the declarations (duplicate names,
/// parameters that cannot be bound) fail here, at startup, and not when the command is typed.
/// </summary>
internal sealed class CommandRegistry
{
    private readonly Dictionary<string, CommandDescriptor> _commands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CommandDescriptor> _aliases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Describes each request among <paramref name="types"/> and indexes it by name and alias.</summary>
    /// <param name="types">Candidate types; those that are not concrete requests are skipped.</param>
    /// <param name="configuredAliases">Command name to alias, added to the aliases of <see cref="ConsoleCommandAttribute"/>.</param>
    /// <exception cref="InvalidOperationException">A duplicate name or alias, or a request that cannot be bound.</exception>
    public CommandRegistry(IEnumerable<Type> types, IReadOnlyDictionary<string, string>? configuredAliases = null)
    {
        foreach (var type in types.Where(IsRequest))
        {
            var attribute = type.GetCustomAttribute<ConsoleCommandAttribute>();
            var command = Describe(type, attribute);

            if (!_commands.TryAdd(command.Name, command))
                throw new InvalidOperationException($"Two commands are named '{command.Name}'.");

            foreach (var alias in attribute?.Aliases ?? [])
                AddAlias(alias, command);
        }

        foreach (var (name, alias) in configuredAliases ?? new Dictionary<string, string>())
        {
            if (!_commands.TryGetValue(name, out var command))
                throw new InvalidOperationException($"Alias '{alias}' is configured for an unknown command '{name}'.");

            if (!string.Equals(alias, name, StringComparison.OrdinalIgnoreCase))
                AddAlias(alias, command);
        }

        var clash = _aliases.Keys.FirstOrDefault(_commands.ContainsKey);
        if (clash is not null)
            throw new InvalidOperationException($"Alias '{clash}' is also the name of a command.");
    }

    /// <summary>The command names, without aliases, in no particular order.</summary>
    public IEnumerable<string> Names => _commands.Keys;

    /// <summary>The commands, each once, in no particular order.</summary>
    public IEnumerable<CommandDescriptor> Commands => _commands.Values;

    /// <summary>Looks up a command by name or alias, ignoring case.</summary>
    /// <param name="nameOrAlias">What the user typed before the brackets.</param>
    /// <returns>The command, or null when nothing matches; then see <see cref="Suggest"/>.</returns>
    public CommandDescriptor? Find(string nameOrAlias) =>
        _commands.GetValueOrDefault(nameOrAlias) ?? _aliases.GetValueOrDefault(nameOrAlias);

    /// <summary>
    /// The name or alias closest to <paramref name="typed"/>, when it is near enough to be a typo: at most
    /// two edits and fewer than half the typed length. Ties go to the alphabetically first name.
    /// </summary>
    /// <param name="typed">The unknown name the user typed.</param>
    /// <returns>The closest name or alias with its command, or null when nothing is close enough.</returns>
    public (string NameOrAlias, CommandDescriptor Command)? Suggest(string typed)
    {
        var closest = _commands.Concat(_aliases)
            .Select(entry => (entry.Key, entry.Value, Distance: EditDistance(typed.ToLowerInvariant(), entry.Key.ToLowerInvariant())))
            .Where(entry => entry.Distance <= 2 && entry.Distance * 2 < typed.Length)
            .OrderBy(entry => entry.Distance)
            .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        return closest.Key is null ? null : (closest.Key, closest.Value);
    }

    // optimal string alignment: insert, delete, replace, and a swap of two neighbouring letters, one edit each
    private static int EditDistance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;

        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
        {
            var cost = a[i - 1] == b[j - 1] ? 0 : 1;
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);

            if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
        }

        return d[a.Length, b.Length];
    }

    private void AddAlias(string alias, CommandDescriptor command)
    {
        if (!_aliases.TryAdd(alias, command) && _aliases[alias] != command)
            throw new InvalidOperationException($"Alias '{alias}' is used by two commands.");
    }

    private static bool IsRequest(Type type) =>
        (type.IsClass || type.IsValueType) && type is { IsAbstract: false, ContainsGenericParameters: false }
        && RequestContract(type) is not null;

    private static Type? RequestContract(Type type) =>
        type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>));

    private static CommandDescriptor Describe(Type type, ConsoleCommandAttribute? attribute)
    {
        var name = attribute?.Name ?? DefaultName(type);

        var constructors = type.GetConstructors();

        // a struct declared without parentheses has no constructor to reflect: it is created with its default value
        var isDefaultStruct = type.IsValueType && constructors.Length == 0;
        if (!isDefaultStruct && constructors.Length != 1)
            throw new InvalidOperationException($"Command '{name}': {type.Name} needs exactly one public constructor.");

        var parameters = isDefaultStruct ? [] : constructors[0].GetParameters();
        var unsupported = parameters.FirstOrDefault(p => !ValueBinder.CanBind(p.ParameterType));
        if (unsupported is not null)
            throw new InvalidOperationException(
                $"Command '{name}': parameter '{unsupported.Name}' has type {unsupported.ParameterType.Name}, which is not IParsable<T>.");

        return new CommandDescriptor
        {
            Name = name,
            Usage = attribute?.Usage ?? $"{name}({string.Join(", ", parameters.Select(p => ArgumentBinder.DisplayName(p.Name!)))})",
            RequestType = type,
            ResponseType = RequestContract(type)!.GetGenericArguments()[0],
            Parameters = parameters,
            Create = isDefaultStruct ? _ => Activator.CreateInstance(type)! : constructors[0].Invoke,
        };
    }

    private static string DefaultName(Type type)
    {
        foreach (var suffix in new[] { "Query", "Command" })
        {
            if (type.Name.Length > suffix.Length && type.Name.EndsWith(suffix, StringComparison.Ordinal))
                return type.Name[..^suffix.Length];
        }

        return type.Name;
    }
}
