using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Commands;
using Commandeer.Console.Core;

namespace Commandeer.Console;

/// <summary>
/// A command as the user sees it: its name and how to call it. Listed by <see cref="ConsoleCommands.All"/> and
/// <see cref="ICommandSession.Commands"/>, and the value of a <c>Help()</c> outcome (<see cref="OutcomeKind.Help"/>).
/// </summary>
/// <param name="Name">The command's name, as typed before the brackets, e.g. <c>Search</c>.</param>
/// <param name="Usage">
/// How to call it, e.g. <c>Search(hotelId, days, roomType)</c>: generated from the request's constructor or
/// taken from <see cref="Commands.ConsoleCommandAttribute.Usage"/>.
/// </param>
public sealed record CommandInfo(string Name, string Usage);

/// <summary>
/// Turns command lines such as <c>Search(H1, 30, SGL)</c> into request objects. It does not read,
/// write or run anything: the application decides what to do with a request.
/// </summary>
/// <remarks>
/// Every concrete <see cref="IRequest{TResponse}"/> becomes a command named after its type, minus a trailing
/// <c>Query</c> or <c>Command</c>, unless <see cref="Commands.ConsoleCommandAttribute"/> says otherwise. Its
/// arguments are bound positionally to the parameters of its only public constructor, each of which must be a
/// string, an enum or <see cref="IParsable{TSelf}"/>. The internal session hands the parsed request to
/// <see cref="IDispatcher"/>.
/// </remarks>
public sealed class ConsoleCommands
{
    /// <summary>
    /// <see cref="Error.Code"/> of a line that is not of the form <c>Name(arg, ...)</c>; even a command without
    /// arguments needs its brackets.
    /// </summary>
    public const string InvalidFormatCode = "InvalidFormat";

    /// <summary>
    /// <see cref="Error.Code"/> of a line whose command name is neither a command nor an alias. The message
    /// suggests the closest name when the typo is small.
    /// </summary>
    public const string UnknownCommandCode = "UnknownCommand";

    private readonly LineCommandParser _lineParser = new();
    private readonly CommandRegistry _registry;
    private readonly IReadOnlyDictionary<string, string> _aliases;

    /// <summary>
    /// Builds the commands from <paramref name="types"/>. Bad declarations fail here, at startup, rather than
    /// when the user first types the command.
    /// </summary>
    /// <param name="types">Every <see cref="IRequest{TResponse}"/> among these becomes a command; others are ignored.</param>
    /// <param name="aliases">Command name to alias, in addition to <see cref="Commands.ConsoleCommandAttribute.Aliases"/>.</param>
    /// <exception cref="InvalidOperationException">
    /// Two commands share a name or alias, an alias names an unknown command, a request has more than one public
    /// constructor, or a constructor parameter cannot be bound from text.
    /// </exception>
    public ConsoleCommands(IEnumerable<Type> types, IReadOnlyDictionary<string, string>? aliases = null)
    {
        _aliases = aliases ?? new Dictionary<string, string>();
        _registry = new CommandRegistry(types, _aliases);
        All = _registry.Names.Order().Select(name => new CommandInfo(name, _registry.Find(name)!.Usage)).ToList();
    }

    /// <summary>The commands, ordered by name.</summary>
    public IReadOnlyList<CommandInfo> All { get; }

    /// <summary>The commands with their request types, for the app's checks at startup.</summary>
    internal IEnumerable<CommandDescriptor> Descriptors => _registry.Commands;

    /// <summary>
    /// The same commands, limited to <paramref name="requestTypes"/> with their aliases, so that parsing knows only
    /// those: an unknown name gets <see cref="UnknownCommandCode"/> and "did you mean" only among them. The attach pipe
    /// parses with the mapped commands this way (design D32).
    /// </summary>
    /// <param name="requestTypes">Request types of commands among <see cref="Descriptors"/>; others are ignored.</param>
    /// <returns>A new instance with only those commands.</returns>
    internal ConsoleCommands Restrict(IEnumerable<Type> requestTypes)
    {
        var kept = requestTypes.ToHashSet();
        var commands = Descriptors.Where(command => kept.Contains(command.RequestType)).ToList();
        var names = commands.Select(command => command.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new ConsoleCommands(
            commands.Select(command => command.RequestType),
            _aliases.Where(alias => names.Contains(alias.Key)).ToDictionary(alias => alias.Key, alias => alias.Value));
    }

    /// <summary>
    /// Turns <paramref name="line"/>, such as <c>Search(H1, 30, SGL)</c>, into the request it names. Names and
    /// aliases are matched case-insensitively; arguments are trimmed and bound in order.
    /// </summary>
    /// <param name="line">One command line as typed.</param>
    /// <returns>
    /// The request on success; otherwise a failure with <see cref="InvalidFormatCode"/>,
    /// <see cref="UnknownCommandCode"/>, <see cref="Error.ParseCode"/> (wrong count or type of arguments),
    /// <see cref="Error.ValidationCode"/> (the request's constructor threw an <see cref="ArgumentException"/>; with
    /// its parameter as the one detail's field when it names one) or
    /// <see cref="Error.UnexpectedCode"/>.
    /// </returns>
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
            return string.IsNullOrEmpty(rejected.ParamName)
                ? Error.Validation(RejectedMessage(rejected, command.Usage))
                : Error.Validation(RejectedMessage(rejected, command.Usage),
                    new ErrorDetail(ArgumentBinder.DisplayName(rejected.ParamName), WithoutParameter(rejected)));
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

        return $"'{ArgumentBinder.DisplayName(rejected.ParamName)}': {WithoutParameter(rejected)} Usage: {usage}";
    }

    /// <summary>
    /// The exception's own text without the " (Parameter 'name')" that <see cref="ArgumentException"/> appends.
    /// </summary>
    /// <param name="rejected">The constructor's exception, with a parameter name.</param>
    /// <returns>The message as the constructor wrote it.</returns>
    private static string WithoutParameter(ArgumentException rejected) =>
        rejected.Message.Replace($" (Parameter '{rejected.ParamName}')", "");
}
