using System.Reflection;
using QuickConsole.Abstractions;

namespace QuickConsole.Commands;

internal sealed class CommandDescriptor
{
    public required string Name { get; init; }
    public required string Usage { get; init; }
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

    public IEnumerable<string> Names => _commands.Keys;

    public IEnumerable<CommandDescriptor> Commands => _commands.Values;

    public CommandDescriptor? Find(string nameOrAlias) =>
        _commands.GetValueOrDefault(nameOrAlias) ?? _aliases.GetValueOrDefault(nameOrAlias);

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
        var unsupported = parameters.FirstOrDefault(p => !ArgumentBinder.CanBind(p.ParameterType));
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
