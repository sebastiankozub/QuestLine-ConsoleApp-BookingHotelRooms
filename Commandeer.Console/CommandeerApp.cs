using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Commands;
using Commandeer.Console.Core;
using Commandeer.Cqrs;

namespace Commandeer.Console;

/// <summary>
/// Builds and runs a console app: startup arguments, services, CQRS handlers and the prompt loop.
/// </summary>
/// <remarks>
/// Typical use: <c>var app = CommandeerApp.CreateBuilder(args);</c>, register services in
/// <see cref="Services"/>, add work with <see cref="OnStart"/>, attach outputs with <see cref="AddTextOutput"/>,
/// <see cref="AddJsonOutput"/> or <see cref="AddOutput"/> (none: JSON on the console), then <c>await app.RunAsync();</c>. Requests, handlers and validators are found by scanning,
/// as by <see cref="Cqrs.CqrsServiceCollectionExtensions.AddCommandeerCqrs"/>; every outcome goes to each attached
/// <see cref="IOutputSink"/>.
/// </remarks>
public sealed class CommandeerApp
{
    private readonly IConfiguration _arguments;
    private readonly List<Func<IServiceProvider, Task>> _startup = [];
    private readonly List<IOutputSink> _outputs = [];

    private CommandeerApp(string[] args) => _arguments = new ConfigurationBuilder().AddCommandLine(args).Build();

    /// <summary>
    /// Starts building an app. <paramref name="args"/> are read as <c>--name value</c> pairs, available through
    /// <see cref="RequiredArgument"/>.
    /// </summary>
    /// <param name="args">The process's command-line arguments.</param>
    /// <returns>A builder to configure and then <see cref="RunAsync"/>.</returns>
    public static CommandeerApp CreateBuilder(string[] args) => new(args);

    /// <summary>
    /// The app's own services. Handlers and validators are added by <see cref="RunAsync"/>; a handler
    /// registered here by hand counts too, but a second one for the same request is an error.
    /// </summary>
    public IServiceCollection Services { get; } = new ServiceCollection();

    /// <summary>For the app's own settings files, such as <c>config.json</c>; Commandeer itself reads nothing from it.</summary>
    public ConfigurationManager Configuration { get; } = new();

    /// <summary>
    /// Command name to alias. <c>Help</c> and <c>Exit</c> can be aliased too. Adds to the aliases declared with
    /// <see cref="Commands.ConsoleCommandAttribute.Aliases"/>.
    /// </summary>
    public IDictionary<string, string> Aliases { get; } = new Dictionary<string, string>();

    /// <summary>Where command lines are read from; <see cref="System.Console.In"/> by default. Set it to script the app in tests.</summary>
    public TextReader Input { get; set; } = System.Console.In;

    /// <summary>The console host's settings: the prompt written before each line, and where it goes.</summary>
    public ConsoleHostOptions Console { get; } = new();

    /// <summary>
    /// Attaches an output: <paramref name="sink"/> gets every outcome but blank lines, after the outputs attached
    /// before it. Any number can be attached.
    /// </summary>
    /// <param name="sink">Where outcomes go, for example a form or a test's recording sink.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sink"/> is null.</exception>
    public CommandeerApp AddOutput(IOutputSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _outputs.Add(sink);
        return this;
    }

    /// <summary>
    /// Attaches a text output: a <see cref="TextSink"/> that writes what <paramref name="formatter"/> makes of each
    /// outcome to <paramref name="writer"/>, for example the app's own formatter on <see cref="System.Console.Out"/>.
    /// </summary>
    /// <param name="writer">Where the text goes.</param>
    /// <param name="formatter">Turns each outcome into text.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> or <paramref name="formatter"/> is null.</exception>
    public CommandeerApp AddTextOutput(TextWriter writer, IOutputFormatter formatter)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(formatter);
        return AddOutput(new TextSink(writer, formatter));
    }

    /// <summary>
    /// Attaches a JSON output: a <see cref="TextSink"/> that writes each outcome to <paramref name="writer"/> as one
    /// line of the built-in JSON standard (<see cref="JsonFormatter"/>), for example a <c>.jsonl</c> file next to
    /// the app's own text on the console.
    /// </summary>
    /// <param name="writer">Where the JSON lines go.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is null.</exception>
    public CommandeerApp AddJsonOutput(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        return AddOutput(new TextSink(writer, new JsonFormatter()));
    }

    /// <summary>The value of <c>--name value</c> on the command line; throws when it is missing.</summary>
    /// <param name="name">The argument's name without the leading dashes.</param>
    /// <returns>The non-empty value.</returns>
    /// <exception cref="ArgumentException">The argument is missing or empty.</exception>
    public string RequiredArgument(string name) =>
        _arguments[name] is { Length: > 0 } value
            ? value
            : throw new ArgumentException($"Missing required argument --{name} <value>.");

    /// <summary>
    /// Work to finish before the first prompt, such as loading data. Actions run in the order added, after the
    /// service provider is built.
    /// </summary>
    /// <param name="action">Called with the app's root <see cref="IServiceProvider"/>.</param>
    /// <returns>This builder, for chaining.</returns>
    public CommandeerApp OnStart(Func<IServiceProvider, Task> action)
    {
        _startup.Add(action);
        return this;
    }

    /// <summary>
    /// Registers commands and handlers, checks that every command has a handler, runs the <see cref="OnStart"/>
    /// actions and then reads lines from <see cref="Input"/> until the user leaves. Each outcome goes to the attached
    /// outputs; at the end of input they get one exit outcome with an empty line. With no output attached, each
    /// outcome is written as JSON (<see cref="JsonFormatter"/>) to <see cref="ConsoleHostOptions.Output"/>.
    /// </summary>
    /// <param name="assemblies">
    /// Where requests, handlers and validators are. Public request types become commands. Defaults to the entry assembly.
    /// </param>
    /// <returns>A task that completes after <c>Exit()</c> or the end of input.</returns>
    /// <exception cref="InvalidOperationException">
    /// A command is declared badly, has no handler, or has two handlers; nothing has run yet.
    /// </exception>
    public async Task RunAsync(params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetEntryAssembly()
                ?? throw new InvalidOperationException("There is no entry assembly: pass the assemblies to scan to RunAsync.")];

        // only public request types become commands
        var types = assemblies.Distinct()
            .SelectMany(a => a.GetExportedTypes())
            .Append(typeof(HelpCommand))
            .Append(typeof(ExitCommand));

        // built now, so that bad command declarations stop the app before it starts
        var commands = new ConsoleCommands(types, new Dictionary<string, string>(Aliases));
        Services.AddSingleton(commands);
        Services.AddCommandeerCqrs(assemblies);

        EnsureEveryCommandHasAHandler(commands);

        await using var provider = Services.BuildServiceProvider();

        foreach (var action in _startup)
            await action(provider);

        // the JSON standard is the default: an app that attached nothing still shows every outcome
        IReadOnlyList<IOutputSink> outputs = _outputs.Count > 0
            ? _outputs.ToList()
            : [new TextSink(Console.Output, new JsonFormatter())];

        var session = new CommandSession(commands, provider.GetRequiredService<IDispatcher>(), outputs);
        var host = new ConsoleHost(Input, session, Console);
        await host.RunAsync();
    }

    // Scanned handlers and the ones the app registered itself both count. Help and Exit are answered by the session.
    private void EnsureEveryCommandHasAHandler(ConsoleCommands commands)
    {
        var missing = commands.Descriptors
            .Where(command => command.RequestType != typeof(HelpCommand) && command.RequestType != typeof(ExitCommand))
            .Where(command => !Services.Any(service => service.ServiceType == HandlerContract(command)))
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
