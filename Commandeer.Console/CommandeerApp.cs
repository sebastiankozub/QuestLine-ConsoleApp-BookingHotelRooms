using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Commandeer.Console.Core;

namespace Commandeer.Console;

/// <summary>
/// Builds and runs an app: startup arguments, services, CQRS handlers, and the prompt loop or a session of its own.
/// </summary>
/// <remarks>
/// Typical use: <c>var app = CommandeerApp.CreateBuilder(args);</c>, register services in
/// <see cref="Services"/>, add work with <see cref="OnStart"/>, attach outputs with <see cref="AddTextOutput"/>,
/// <see cref="AddJsonOutput"/> or <see cref="AddOutput"/> (none: JSON on the console), then <c>await app.RunAsync();</c>
/// for the prompt, or <c>return await app.RunOrProcessAsync();</c> from <c>Commandeer.Cmd</c> for the prompt and
/// <c>-p</c> runs alike.
/// An app that hosts the session itself, such as a form, attaches <see cref="AddEventOutput"/> and calls
/// <see cref="BuildSessionAsync"/> instead. Requests, handlers and validators are found by scanning, with the same
/// registration as
/// <see cref="CommandeerServiceCollectionExtensions.AddCommandeer(IServiceCollection, Assembly[])"/>; every
/// outcome goes to each attached <see cref="IOutputSink"/>.
/// </remarks>
public sealed class CommandeerApp
{
    private readonly IConfiguration _arguments;
    private readonly List<Func<IServiceProvider, Task>> _startup = [];
    private readonly List<IOutputSink> _outputs = [];
    private readonly List<ISessionHook> _hooks = [];
    private bool _built;

    private CommandeerApp(string[] args)
    {
        Arguments = [.. args];
        _arguments = new ConfigurationBuilder().AddCommandLine(CommandeerSwitches.RemoveFrom(args)).Build();

        // configuration's levels first, so the app's own filters win at the same category, as in a generic host
        Services.AddSingleton<IConfigureOptions<LoggerFilterOptions>>(new LoggingConfiguration(Configuration));
        Services.AddLogging();
        Logging = new AppLoggingBuilder(Services);
    }

    /// <summary>
    /// Starts building an app. <paramref name="args"/> are read as <c>--name value</c> pairs, available through
    /// <see cref="RequiredArgument"/>. Commandeer's own switches (<c>-p</c>, <c>-r</c>, <c>--script</c>,
    /// <c>--continue</c>, <c>--output</c>, <c>--pid</c>) and their values are left out of them.
    /// </summary>
    /// <param name="args">The process's command-line arguments.</param>
    /// <returns>A builder to configure and then <see cref="RunAsync"/>.</returns>
    public static CommandeerApp CreateBuilder(string[] args) => new(args);

    /// <summary>
    /// The command-line arguments as given to <see cref="CreateBuilder"/>, Commandeer's switches included, for
    /// <c>Commandeer.Cmd</c> to parse.
    /// </summary>
    internal IReadOnlyList<string> Arguments { get; }

    /// <summary>The outputs attached so far, in order, for <c>Commandeer.Cmd</c> to build a session with.</summary>
    internal IReadOnlyList<IOutputSink> Outputs => _outputs;

    /// <summary>
    /// Adds a hook from a package above Console, such as <c>Commandeer.Cmd</c>'s attach pipe: checked before the
    /// <see cref="OnStart"/> actions run, then started with a session built for <see cref="RunMode.Prompt"/> or
    /// <see cref="RunMode.Embedded"/> (never <see cref="RunMode.Process"/>) and stopped with it (design D26, D30).
    /// </summary>
    /// <param name="hook">The hook, added once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hook"/> is null.</exception>
    internal void AddSessionHook(ISessionHook hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _hooks.Add(hook);
    }

    /// <summary>
    /// The app's own services. Handlers and validators are added by <see cref="RunAsync"/>; a handler
    /// registered here by hand counts too, but a second one for the same request is an error.
    /// </summary>
    public IServiceCollection Services { get; } = new ServiceCollection();

    /// <summary>For the app's own settings files, such as <c>config.json</c>; Commandeer itself reads only
    /// <c>Logging:LogLevel</c> from it, for <see cref="Logging"/>.</summary>
    public ConfigurationManager Configuration { get; } = new();

    /// <summary>
    /// The app's logging over <see cref="Services"/>: add providers here, for example
    /// <c>app.Logging.AddConsole()</c>, and set levels in code or under <c>Logging:LogLevel</c> in
    /// <see cref="Configuration"/>. With no provider added nothing is written. Commandeer's request lines, fault entries,
    /// event handler failures and the attach audit go through it (design D37, D45).
    /// </summary>
    /// <remarks>
    /// <c>Logging:LogLevel</c> is read when the app is built: <c>Default</c> for every category, any other key for the
    /// categories it starts, the longer one winning. A filter added here wins over configuration at the same category.
    /// A value that is not a level name fails <see cref="RunAsync"/>, <see cref="BuildSessionAsync"/> and a <c>-p</c> run
    /// before the <see cref="OnStart"/> actions. <c>Services.AddLogging(...)</c> configures the same one
    /// <see cref="ILoggerFactory"/>.
    /// </remarks>
    public ILoggingBuilder Logging { get; }

    /// <summary>
    /// Command name to alias. <c>Help</c> and <c>Exit</c> can be aliased too. Adds to the aliases declared with
    /// <see cref="Commands.ConsoleCommandAttribute.Aliases"/>.
    /// </summary>
    public IDictionary<string, string> Aliases { get; } = new Dictionary<string, string>();

    /// <summary>Where command lines are read from; <see cref="System.Console.In"/> by default. Set it to script the app in tests.</summary>
    public TextReader Input { get; set; } = System.Console.In;

    /// <summary>
    /// Where Ctrl+C comes from for the prompt (<see cref="RunAsync"/>) and for <c>Commandeer.Cmd</c>'s <c>-p</c> run:
    /// <see cref="ConsoleInterruptSource"/> by default, which listens only while one of them runs. Set by tests, like
    /// <see cref="Input"/>.
    /// </summary>
    internal IInterruptSource Interrupts { get; set; } = new ConsoleInterruptSource();

    /// <summary>
    /// Times the two Ctrl+C presses at an idle prompt; <see cref="TimeProvider.System"/> by default. Set by tests.
    /// </summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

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

    /// <summary>
    /// Attaches an event output: an <see cref="EventSink"/> that raises <see cref="EventSink.Written"/> for every
    /// outcome, after the outputs attached before it. For an app that hosts the session itself
    /// (<see cref="BuildSessionAsync"/>): subscribe to show each outcome's C# value, for example in a chart.
    /// </summary>
    /// <returns>The event output, to subscribe to.</returns>
    public EventSink AddEventOutput()
    {
        var output = new EventSink();
        AddOutput(output);
        return output;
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
    /// Builds the session for an app that hosts it itself, such as a form: registers commands and handlers
    /// (<see cref="CommandeerServiceCollectionExtensions.AddCommandeer(IServiceCollection, Assembly[])"/>), checks that
    /// every command has a handler, builds the services with <see cref="RunMode.Embedded"/> registered and runs the
    /// <see cref="OnStart"/> actions. There is no console: nothing reads <see cref="Input"/> or writes a prompt, and
    /// with no output attached the outcomes are only returned by <see cref="ICommandSession.ExecuteAsync"/>.
    /// </summary>
    /// <remarks>
    /// The session owns the services: disposing it disposes them. Call <see cref="ICommandSession.ExecuteAsync"/> from
    /// the UI thread; the outputs, an <see cref="AddEventOutput">event output</see> included, are called back on it.
    /// </remarks>
    /// <param name="assemblies">
    /// Where requests, handlers and validators are. Public request types become commands. Defaults to the entry
    /// assembly.
    /// </param>
    /// <returns>An open session with the attached outputs.</returns>
    /// <exception cref="InvalidOperationException">
    /// A command is declared badly, has no handler, or has two handlers; no <see cref="OnStart"/> action has run. Or
    /// the app was already built: a builder makes one session, with this or <see cref="RunAsync"/>.
    /// </exception>
    public async Task<ICommandSession> BuildSessionAsync(params Assembly[] assemblies) =>
        await StartAsync(assemblies, _outputs.ToList(), RunMode.Embedded);

    /// <summary>
    /// Builds a session for a host in <c>Commandeer.Cmd</c>, such as a <c>-p</c> run: the same setup as
    /// <see cref="BuildSessionAsync"/>, with <paramref name="mode"/> registered and
    /// <paramref name="outputs"/> attached instead of the app's own.
    /// </summary>
    /// <param name="mode">How the app was started; registered as a singleton before <see cref="OnStart"/> runs.</param>
    /// <param name="outputs">Where outcomes go, in this order: usually <see cref="Outputs"/>, or the JSON default.</param>
    /// <param name="assemblies">Where requests, handlers and validators are. Defaults to the entry assembly.</param>
    /// <returns>An open session that owns the services.</returns>
    /// <exception cref="InvalidOperationException">As for <see cref="BuildSessionAsync"/>.</exception>
    internal async Task<ICommandSession> BuildHostSessionAsync(RunMode mode, IReadOnlyList<IOutputSink> outputs, Assembly[] assemblies) =>
        await StartAsync(assemblies, outputs, mode);

    /// <summary>
    /// Registers commands and handlers, checks that every command has a handler, registers <see cref="RunMode.Prompt"/>,
    /// runs the <see cref="OnStart"/> actions and then reads lines from <see cref="Input"/> until the user leaves. Each
    /// outcome goes to the attached outputs; at the end of input they get one exit outcome with an empty line. With no
    /// output attached, each outcome is written as JSON (<see cref="JsonFormatter"/>) to
    /// <see cref="ConsoleHostOptions.Output"/>. This is the prompt only: <c>-p</c> runs come with
    /// <c>RunOrProcessAsync</c> from <c>Commandeer.Cmd</c>.
    /// </summary>
    /// <param name="assemblies">
    /// Where requests, handlers and validators are. Public request types become commands. Defaults to the entry
    /// assembly.
    /// </param>
    /// <returns>A task that completes after <c>Exit()</c> or the end of input.</returns>
    /// <exception cref="InvalidOperationException">
    /// A command is declared badly, has no handler, or has two handlers; nothing has run yet. Or the app was already
    /// built: a builder makes one session, with this or <see cref="BuildSessionAsync"/>.
    /// </exception>
    public async Task RunAsync(params Assembly[] assemblies)
    {
        // the JSON standard is the default: an app that attached nothing still shows every outcome
        IReadOnlyList<IOutputSink> outputs = _outputs.Count > 0
            ? _outputs.ToList()
            : [new TextSink(Console.Output, new JsonFormatter())];

        // a line from elsewhere (the attach pipe) runs between the host's own lines; the host exists only once the session does
        ConsoleHost? host = null;
        await using var session = await StartAsync(assemblies, outputs, RunMode.Prompt,
            (run, cancellationToken) => host is null ? run() : host.RunElsewhereAsync(run, cancellationToken));
        host = new ConsoleHost(Input, session, Console, Interrupts, Clock);
        await host.RunAsync();
    }

    // One setup for every host: the AddCommandeer registration and RunMode, the provider, the hooks' checks, OnStart,
    // then a session that owns the provider, and the hooks started with it (not for -p).
    private async Task<CommandSession> StartAsync(
        Assembly[] assemblies, IReadOnlyList<IOutputSink> outputs, RunMode mode,
        Func<Func<Task<SessionOutcome>>, CancellationToken, Task<SessionOutcome>>? runElsewhere = null)
    {
        // captured at build time: lines from a hook's server run where the host runs its own (a form's UI thread, D30)
        var context = SynchronizationContext.Current;

        if (_built)
            throw new InvalidOperationException(
                "The app was already built: a builder makes one session, with BuildSessionAsync or RunAsync. Create another builder for another session.");
        _built = true;

        if (assemblies.Length == 0)
            assemblies = [Assembly.GetEntryAssembly()
                ?? throw new InvalidOperationException("There is no entry assembly: pass the assemblies to scan.")];

        Services.AddSingleton(typeof(RunMode), mode);
        CommandeerServiceCollectionExtensions.AddCommandeerWithAliases(Services, assemblies, new Dictionary<string, string>(Aliases));

        var provider = Services.BuildServiceProvider();
        CommandSession? session = null;
        try
        {
            // a level in configuration that is not one fails here, not at the first log line
            _ = provider.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>().CurrentValue;

            var commands = provider.GetRequiredService<ConsoleCommands>();
            foreach (var hook in _hooks)
                hook.Check(commands);

            foreach (var action in _startup)
                await action(provider);

            session = provider.GetRequiredService<CommandSessionFactory>().Create(outputs, owned: provider);

            if (mode != RunMode.Process)
            {
                var hosted = new HostedSession(session, provider, context, commands, mode,
                    runElsewhere ?? ((run, _) => run()), session.ExecuteAsync);

                foreach (var hook in _hooks)
                {
                    if (await hook.StartAsync(hosted) is { } started)
                        session.StopWith(started);
                }
            }

            return session;
        }
        catch
        {
            // the session owns the provider and what the hooks started before the failing one
            if (session is not null)
                await session.DisposeAsync();
            else
                await provider.DisposeAsync();
            throw;
        }
    }

    /// <summary>The <see cref="ILoggingBuilder"/> behind <see cref="Logging"/>: the app's own services.</summary>
    /// <param name="services">The app's <see cref="Services"/>.</param>
    private sealed class AppLoggingBuilder(IServiceCollection services) : ILoggingBuilder
    {
        /// <inheritdoc />
        public IServiceCollection Services => services;
    }
}
