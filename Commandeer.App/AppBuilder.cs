using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commandeer.App;

/// <summary>
/// Starts an app: its startup arguments, services, configuration, logging and the work to do once the services are
/// built. A small console tool uses it alone; Console's <c>CommandeerApp</c> extends it with text commands, so both
/// start the same way (design D50).
/// </summary>
/// <remarks>
/// Typical use: <c>var app = AppBuilder.Create(args);</c>, add settings files with <see cref="AddSettingsFile"/>, bind
/// sections with <see cref="Options{T}"/>, register services in <see cref="Services"/>, read
/// <see cref="Arguments{T}"/> (or <see cref="RequiredArgument"/>), add work with <see cref="OnStart"/>, then
/// <c>await using var services = await app.BuildAsync();</c>. A builder builds once. The class is designed for
/// inheritance by Commandeer's own builders, which extend the build through an internal core; its constructor is
/// internal, so an app cannot derive from it and uses it as it is.
/// </remarks>
public class AppBuilder // open for inheritance
{
    private readonly string[] _appArguments;
    private readonly IConfiguration _arguments;
    private readonly SettingsFilesSource _settingsFiles = new();
    private readonly List<Func<IServiceProvider, Task>> _startup = [];
    private readonly List<(Type Type, Func<IServiceProvider, Task<IReadOnlyList<string>>> Check)> _boundOptions = [];
    private Func<IServiceProvider, Task<IReadOnlyList<string>>>? _argumentsCheck;
    private bool _built;
    private bool _argumentsBound;

    /// <summary>
    /// Starts building: reads <paramref name="args"/> as <c>--name value</c> pairs without Commandeer's own switches,
    /// adds them to <see cref="Configuration"/> as its command line, reads <see cref="Environment"/>, adds the options
    /// services and sets up <see cref="Logging"/> over <see cref="Services"/>, its levels read from
    /// <see cref="Configuration"/>.
    /// </summary>
    /// <param name="args">The process's command-line arguments.</param>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    internal AppBuilder(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        _appArguments = CommandeerSwitches.RemoveFrom(args);
        _arguments = new ConfigurationBuilder().AddCommandLine(_appArguments).Build();
        Configuration.Sources.Add(_settingsFiles);
        Configuration.Sources.Add(new CommandLineConfigurationSource { Args = _appArguments });
        Environment = _arguments["environment"] is { Length: > 0 } fromArguments
            ? fromArguments
            : System.Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") is { Length: > 0 } fromVariable
                ? fromVariable
                : "Production";
        Services.AddOptions();

        // configuration's levels first, so the app's own filters win at the same category, as in a generic host
        Services.AddSingleton<IConfigureOptions<LoggerFilterOptions>>(new LoggingConfiguration(Configuration));
        Services.AddLogging();
        Logging = new AppLoggingBuilder(Services);
    }

    /// <summary>
    /// Starts building an app. <paramref name="args"/> are read as <c>--name value</c> pairs, available through
    /// <see cref="Arguments{T}"/> and <see cref="RequiredArgument"/>. Commandeer's own switches (<c>-p</c>, <c>-r</c>,
    /// <c>--script</c>, <c>--continue</c>, <c>--output</c>, <c>--pid</c>, <c>--timeout</c>, <c>--app-account</c>, also
    /// written with <c>=</c>) and their values are left out of them.
    /// </summary>
    /// <param name="args">The process's command-line arguments.</param>
    /// <returns>A builder to configure and then <see cref="BuildAsync"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    public static AppBuilder Create(string[] args) => new(args);

    /// <summary>The app's own services, built by <see cref="BuildAsync"/>.</summary>
    public IServiceCollection Services { get; } = new ServiceCollection();

    /// <summary>
    /// The app's configuration: its command-line arguments (<c>--Section:Key value</c>, without Commandeer's own
    /// switches) and the settings files added with <see cref="AddSettingsFile"/>, which go before the command line so
    /// it overrides them. <see cref="BuildAsync"/> registers it as <see cref="IConfiguration"/>; Commandeer itself
    /// reads only <c>Logging:LogLevel</c> from it, for <see cref="Logging"/>.
    /// </summary>
    /// <remarks>A source the app adds here directly, such as <c>Configuration.AddJsonFile(...)</c>, goes after the
    /// command line and wins over it, and over values set through the indexer before it; <see cref="AddSettingsFile"/>
    /// keeps the command line last and the values set in code winning.</remarks>
    public ConfigurationManager Configuration { get; } = new();

    /// <summary>
    /// The app's environment, such as <c>Development</c> or <c>Production</c>: <c>--environment</c> on the command
    /// line, else the <c>DOTNET_ENVIRONMENT</c> variable, else <c>Production</c>; an empty value counts as not set.
    /// An app uses it to pick a settings file, such as <c>config.{app.Environment}.json</c>.
    /// </summary>
    public string Environment { get; }

    /// <summary>
    /// Adds a JSON settings file to <see cref="Configuration"/>, normally before the command line, so
    /// <c>--Section:Key value</c> overrides it; among files a later one wins. The file is read now and not reloaded
    /// when it changes. Normally a value set in code through <see cref="Configuration"/>'s indexer, before or after
    /// this call, stays and wins over the file; the remarks give the exception.
    /// </summary>
    /// <remarks>When the app removed Commandeer's settings source from <see cref="Configuration"/>'s sources, the file's
    /// values go last instead, after the command line, as <c>AddJsonFile</c> would, so they win over the command line
    /// and over values set in code before it; the file is read once and its values added as one in-memory source, so
    /// reloading the configuration does not read it again. On either path a file that is refused (missing, or not
    /// valid JSON) changes nothing, and a missing optional file adds no source.</remarks>
    /// <param name="path">The file's path; a relative path is found next to the app (against
    /// <see cref="AppContext.BaseDirectory"/>), not in the current directory.</param>
    /// <param name="optional">Whether a missing file is no error; then it adds nothing.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty.</exception>
    /// <exception cref="FileNotFoundException">The file is missing and not <paramref name="optional"/>.</exception>
    /// <exception cref="InvalidDataException">The file is not valid JSON; it is not added.</exception>
    public AppBuilder AddSettingsFile(string path, bool optional = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var fullPath = Path.Combine(AppContext.BaseDirectory, path);
        if (!optional && !File.Exists(fullPath))
            throw new FileNotFoundException($"The settings file '{path}' was not found at '{fullPath}'.", fullPath);

        // not disposed: read once with reload off, so nothing is watched or held open (see SettingsFilesProvider.Read)
        var source = new JsonConfigurationSource { Path = fullPath, Optional = optional, ReloadOnChange = false };
        source.ResolveFileProvider();

        if (Configuration.Sources.Contains(_settingsFiles))
        {
            _settingsFiles.Provider.Add(source, Configuration);
            return this;
        }

        // the app removed the settings files' place: add the file's values last, as AddJsonFile would. The file is read
        // once, so a bad file throws before the sources change, and its values go in as one in-memory source, so a
        // reload never reads it again (F33). Sources.Add loads only the new provider and keeps the others' values,
        // those set through the indexer included, where Sources.Remove would rebuild them all.
        if (!File.Exists(fullPath)) // a missing optional file adds nothing: a required one threw above
            return this;

        var values = SettingsFilesProvider.Read(source, Configuration);
        Configuration.Sources.Add(new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>(values, StringComparer.OrdinalIgnoreCase),
        });

        return this;
    }

    /// <summary>
    /// Binds the section <paramref name="section"/> of <see cref="Configuration"/> to <typeparamref name="T"/>, so a
    /// handler or service takes <see cref="IOptions{TOptions}"/> of it. A missing section is no error: the options
    /// keep their defaults.
    /// </summary>
    /// <remarks>
    /// <see cref="BuildAsync"/> runs every FluentValidation <see cref="FluentValidation.IValidator{T}"/> for
    /// <typeparamref name="T"/> in <see cref="Services"/> on the bound options before the <see cref="OnStart"/>
    /// actions, its messages prefixed with <paramref name="section"/> (P9). A class bound twice is validated once,
    /// with the first section. A value the configuration binder cannot convert, such as <c>--Orders:PageSize abc</c>
    /// for an <see cref="int"/>, is a problem of its own in that <see cref="StartupException"/>
    /// (<c>Orders: 'abc' is not a valid whole number for PageSize.</c>), with or without a validator, and the class is
    /// then not validated (F33).
    /// </remarks>
    /// <typeparam name="T">The options class, with a public parameterless constructor.</typeparam>
    /// <param name="section">The section's key, such as <c>UserInterface</c> (<c>:</c> for a nested one).</param>
    /// <returns>Microsoft's <see cref="OptionsBuilder{TOptions}"/> for the default name, to configure further.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="section"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="section"/> is empty.</exception>
    public OptionsBuilder<T> Options<T>(string section) where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(section);
        var configuration = Configuration.GetSection(section);
        if (!_boundOptions.Exists(bound => bound.Type == typeof(T)))
            _boundOptions.Add((typeof(T),
                services => StartupValidation.OptionsMessagesAsync<T>(services, configuration, section)));

        return Services.AddOptions<T>().Bind(configuration);
    }

    /// <summary>
    /// The app's logging over <see cref="Services"/>: add providers here, for example
    /// <c>app.Logging.AddConsole()</c>, and set levels in code or under <c>Logging:LogLevel</c> in
    /// <see cref="Configuration"/>. With no provider added nothing is written. Commandeer's own entries, such as
    /// request lines and fault entries in a console app, go through it too (design D37, D45).
    /// </summary>
    /// <remarks>
    /// <c>Logging:LogLevel</c> is read when the app is built: <c>Default</c> for every category, any other key for the
    /// categories it starts, the longer one winning. A filter added here wins over configuration at the same category.
    /// A value that is not a level name fails the build before the <see cref="OnStart"/> actions.
    /// <c>Services.AddLogging(...)</c> configures the same one <see cref="ILoggerFactory"/>.
    /// </remarks>
    public ILoggingBuilder Logging { get; }

    /// <summary>The value of <c>--name value</c> on the command line; throws when it is missing.</summary>
    /// <param name="name">The argument's name without the leading dashes.</param>
    /// <returns>The non-empty value.</returns>
    /// <exception cref="ArgumentException">The argument is missing or empty.</exception>
    public string RequiredArgument(string name) =>
        _arguments[name] is { Length: > 0 } value
            ? value
            : throw new ArgumentException($"Missing required argument --{name} <value>.");

    /// <summary>
    /// The app's startup arguments as a record, such as <c>public record OrdersArgs(string Orders, int Days = 7);</c>:
    /// each constructor parameter is a <c>--name value</c> argument, named as the parameter with a lower-case first
    /// letter (<c>BookingsFile</c> is <c>--bookingsFile</c>) and matched ignoring case, its text converted with
    /// <see cref="ValueBinder"/>. A parameter with a default value is optional; a <see cref="bool"/> needs a value
    /// (<c>--verbose true</c>).
    /// </summary>
    /// <remarks>
    /// A key written with <c>:</c> (<c>--UserInterface:Width 80</c>) is configuration, and <c>--environment</c> and
    /// Commandeer's own switches are not the app's arguments, so none of them is unknown; any other key the record
    /// lacks is. A builder binds its startup arguments once (design D50). <see cref="RequiredArgument"/> stays the
    /// shortcut for a single value. <see cref="BuildAsync"/> runs every FluentValidation
    /// <see cref="FluentValidation.IValidator{T}"/> for <typeparamref name="T"/> in <see cref="Services"/> on the record
    /// before the <see cref="OnStart"/> actions (P9). An exception the record's constructor throws comes out as it is,
    /// and an item without a key, such as <c>=x</c>, is reported as written.
    /// </remarks>
    /// <typeparam name="T">The record: a type with exactly one public constructor whose parameters
    /// <see cref="ValueBinder.CanBind"/> accepts.</typeparam>
    /// <returns>The record, bound from the command line.</returns>
    /// <exception cref="StartupException">
    /// An argument is missing, badly typed or not one of the record's: every problem at once, with the usage line built
    /// from the record. <c>Commandeer.Cmd</c>'s <c>RunOrProcessAsync</c> turns it into exit code 64; an app that calls
    /// this before it catches it in <c>Main</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is abstract, has not exactly one public constructor or a parameter
    /// <see cref="ValueBinder"/> cannot bind, or the builder already bound its startup arguments.
    /// </exception>
    public T Arguments<T>()
    {
        if (_argumentsBound)
            throw new InvalidOperationException(
                "The startup arguments were already bound: a builder binds them once. Keep the record Arguments<T>() returned.");

        var constructor = StartupArguments.Constructor(typeof(T));
        _argumentsBound = true;
        ArgumentsUsage = StartupArguments.Usage(constructor);

        var arguments = (T)StartupArguments.Bind(constructor, _appArguments);
        _argumentsCheck = services => StartupValidation.MessagesAsync(services, arguments, section: null);
        return arguments;
    }

    /// <summary>
    /// The usage line of the record bound by <see cref="Arguments{T}"/>, or null before it is called; kept for the
    /// startup validators' <see cref="StartupException"/> in the build (P9).
    /// </summary>
    internal string? ArgumentsUsage { get; private set; }

    /// <summary>
    /// Work to finish once the services are built, such as loading data. Actions run in the order added, after the
    /// service provider is built and before the app starts its work.
    /// </summary>
    /// <param name="action">Called with the app's root <see cref="IServiceProvider"/>.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is null.</exception>
    public AppBuilder OnStart(Func<IServiceProvider, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _startup.Add(action);
        return this;
    }

    /// <summary>
    /// Builds the services, with <see cref="Configuration"/> registered as <see cref="IConfiguration"/> (unless the app
    /// registered its own), checks the logging levels in it, runs the FluentValidation validators in
    /// <see cref="Services"/> for the record bound with <see cref="Arguments{T}"/> and the classes bound with
    /// <see cref="Options{T}"/>, and runs the <see cref="OnStart"/> actions, each once, in the order added.
    /// </summary>
    /// <returns>The app's services; the caller owns them and disposes them when the app ends.</returns>
    /// <exception cref="StartupException">
    /// A validator refused the startup arguments or the options: every message, the record's first and then each
    /// options class's prefixed with its section, with the record's usage line (<c>Usage: &lt;app&gt;</c> without a
    /// record). No <see cref="OnStart"/> action has run, and the services are disposed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A <c>Logging:LogLevel</c> value is not a level name (no <see cref="OnStart"/> action has run), or the builder
    /// was already built: a builder builds once.
    /// </exception>
    /// <remarks>The validators are resolved in a scope of their own, disposed before the <see cref="OnStart"/> actions,
    /// so a validator may be scoped or take scoped services. An exception from an <see cref="OnStart"/> action or a
    /// validator comes out unchanged, and the services are disposed.</remarks>
    public Task<ServiceProvider> BuildAsync() =>
        BuildCoreAsync(
            "The app was already built: a builder builds once. Create another builder for another app.",
            _ => { },
            _ => { });

    /// <summary>
    /// The one build every builder shares: guards a single build, registers <see cref="Configuration"/> as
    /// <see cref="IConfiguration"/> when the app has not, lets the derived builder register its own services, builds
    /// the provider, checks the logging levels, runs the startup validators in a scope
    /// (<see cref="StartupValidation"/>), then <paramref name="check"/> and then the <see cref="OnStart"/> actions. On
    /// any failure the provider is disposed and the exception comes out unchanged.
    /// </summary>
    /// <param name="alreadyBuilt">The message when the builder was already built.</param>
    /// <param name="register">Adds the derived builder's services; it may throw, after the builder counts as built.</param>
    /// <param name="check">Checks the built services before the <see cref="OnStart"/> actions, by throwing.</param>
    /// <returns>The built services, after every <see cref="OnStart"/> action ran.</returns>
    /// <exception cref="StartupException">A validator refused the startup arguments or the options.</exception>
    /// <exception cref="InvalidOperationException">The builder was already built, or a logging level is bad.</exception>
    internal async Task<ServiceProvider> BuildCoreAsync(
        string alreadyBuilt, Action<IServiceCollection> register, Action<IServiceProvider> check)
    {
        if (_built)
            throw new InvalidOperationException(alreadyBuilt);
        _built = true;

        Services.TryAddSingleton<IConfiguration>(Configuration);
        register(Services);

        var provider = Services.BuildServiceProvider();
        try
        {
            // a level in configuration that is not one fails here, not at the first log line
            _ = provider.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>().CurrentValue;

            // the startup values' rules (P9): the record's first, then each options class in the order bound
            var checks = _boundOptions.Select(bound => bound.Check);
            if (_argumentsCheck is not null)
                checks = checks.Prepend(_argumentsCheck);
            await StartupValidation.ThrowIfInvalidAsync(
                provider, checks, ArgumentsUsage ?? StartupArguments.UsageWithoutArguments);

            check(provider);

            foreach (var action in _startup)
                await action(provider);

            return provider;
        }
        catch
        {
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
