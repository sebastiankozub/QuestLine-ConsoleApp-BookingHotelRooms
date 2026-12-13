using QuickConsole.Abstractions;
using QuickConsole.Commands;
using QuickConsole.Core;

namespace QuickConsole;

public sealed record CommandInfo(string Name, string Usage);

/// <summary>
/// Turns command lines such as <c>Search(H1, 30, SGL)</c> into request objects. It does not read,
/// write or run anything: the application decides what to do with a request.
/// </summary>
public sealed class ConsoleCommands
{
    public const string InvalidFormatCode = "InvalidFormat";
    public const string UnknownCommandCode = "UnknownCommand";

    private readonly LineCommandParser _lineParser = new();
    private readonly CommandRegistry _registry;

    /// <param name="types">Every <see cref="IRequest{TResponse}"/> among these becomes a command.</param>
    /// <param name="aliases">Command name to alias.</param>
    public ConsoleCommands(IEnumerable<Type> types, IReadOnlyDictionary<string, string>? aliases = null)
    {
        _registry = new CommandRegistry(types, aliases);
        All = _registry.Names.Order().Select(name => new CommandInfo(name, _registry.Find(name)!.Usage)).ToList();
    }

    /// <summary>The commands, ordered by name.</summary>
    public IReadOnlyList<CommandInfo> All { get; }

    /// <summary>The commands with their request types, for the app's checks at startup.</summary>
    internal IEnumerable<CommandDescriptor> Descriptors => _registry.Commands;

    public Result<object> Parse(string line)
    {
        var (name, arguments) = _lineParser.Parse(line);

        // LineCommandParser signals a malformed line with an empty command name
        if (string.IsNullOrEmpty(name))
            return new Error(InvalidFormatCode,
                "Invalid command format. Mind even empty parameter list command has to end with round brackets.");

        var command = _registry.Find(name);
        if (command is null)
            return new Error(UnknownCommandCode, UnknownMessage(name));

        try
        {
            return ArgumentBinder.Bind(command, arguments);
        }
        catch (Exception ex) when (ex.GetBaseException() is ArgumentException rejected)
        {
            // the request's own constructor rejected a value: the user typed something invalid
            return Error.Validation(RejectedMessage(rejected, command.Usage));
        }
        catch (Exception ex)
        {
            return Error.Unexpected(ex.GetBaseException().Message);
        }
    }

    private string UnknownMessage(string name) => _registry.Suggest(name) is { } suggestion
        ? $"Command '{name}' not found. Did you mean {suggestion.NameOrAlias}? Usage: {suggestion.Command.Usage}"
        : $"Command '{name}' not found.";

    private static string RejectedMessage(ArgumentException rejected, string usage)
    {
        if (string.IsNullOrEmpty(rejected.ParamName))
            return $"{rejected.Message} Usage: {usage}";

        var message = rejected.Message.Replace($" (Parameter '{rejected.ParamName}')", "");
        return $"'{ArgumentBinder.DisplayName(rejected.ParamName)}': {message} Usage: {usage}";
    }
}
