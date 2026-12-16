using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commandeer.App;

/// <summary>
/// Starts an app: its startup arguments, services, configuration, logging and the work to do once the services are
/// built. A small console tool uses it alone; Console's <c>CommandeerApp</c> extends it with text commands, so both
/// start the same way (design D50).
/// </summary>
/// <remarks>
/// Typical use: <c>var app = AppBuilder.Create(args);</c>, register services in <see cref="Services"/>, read
/// <see cref="Arguments{T}"/> (or <see cref="RequiredArgument"/>), add work with <see cref="OnStart"/>, then
/// <c>await using var services = await app.BuildAsync();</c>. A builder builds once. The class is designed for
/// inheritance by Commandeer's own builders, which extend the build through an internal core; a class derived from it
/// outside the framework cannot change what the build does, so an app uses it as it is.
/// </remarks>
public class AppBuilder // open for inheritance
{
    private readonly string[] _appArguments;
    private readonly IConfiguration _arguments;
    private readonly List<Func<IServiceProvider, Task>> _startup = [];
    private bool _built;
    private bool _argumentsBound;

    /// <summary>
    /// Starts building: reads <paramref name="args"/> as <c>--name value</c> pairs without Commandeer's own switches,
    /// and sets up <see cref="Logging"/> over <see cref="Services"/>, its levels read from <see cref="Configuration"/>.
    /// </summary>
    /// <param name="args">The process's command-line arguments.</param>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    protected AppBuilder(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        _appArguments = CommandeerSwitches.RemoveFrom(args);
        _arguments = new ConfigurationBuilder().AddCommandLine(_appArguments).Build();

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

    /// <summary>For the app's own settings files, such as <c>config.json</c>; Commandeer itself reads only
    /// <c>Logging:LogLevel</c> from it, for <see cref="Logging"/>.</summary>
    public ConfigurationManager Configuration { get; } = new();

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
    /// shortcut for a single value.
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
    /// <typeparamref name="T"/> has not exactly one public constructor or a parameter <see cref="ValueBinder"/> cannot
    /// bind, or the builder already bound its startup arguments.
    /// </exception>
    public T Arguments<T>()
    {
        if (_argumentsBound)
            throw new InvalidOperationException(
                "The startup arguments were already bound: a builder binds them once. Keep the record Arguments<T>() returned.");

        var constructor = StartupArguments.Constructor(typeof(T));
        _argumentsBound = true;
        ArgumentsUsage = StartupArguments.Usage(constructor);

        return (T)StartupArguments.Bind(constructor, _appArguments);
    }

    /// <summary>
    /// The usage line of the record bound by <see cref="Arguments{T}"/>, or null before it is called; kept for the
    /// startup checks that report a <see cref="StartupException"/> later (P9).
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
    /// Builds the services, checks the logging levels in <see cref="Configuration"/> and runs the
    /// <see cref="OnStart"/> actions, each once, in the order added.
    /// </summary>
    /// <returns>The app's services; the caller owns them and disposes them when the app ends.</returns>
    /// <exception cref="InvalidOperationException">
    /// A <c>Logging:LogLevel</c> value is not a level name (no <see cref="OnStart"/> action has run), or the builder
    /// was already built: a builder builds once.
    /// </exception>
    /// <remarks>An exception from an <see cref="OnStart"/> action comes out unchanged, and the services are
    /// disposed.</remarks>
    public Task<ServiceProvider> BuildAsync() =>
        BuildCoreAsync(
            "The app was already built: a builder builds once. Create another builder for another app.",
            _ => { },
            _ => { });

    /// <summary>
    /// The one build every builder shares: guards a single build, lets the derived builder register its own
    /// services, builds the provider, checks the logging levels, runs <paramref name="check"/> and then the
    /// <see cref="OnStart"/> actions. On any failure the provider is disposed and the exception comes out unchanged.
    /// </summary>
    /// <param name="alreadyBuilt">The message when the builder was already built.</param>
    /// <param name="register">Adds the derived builder's services; it may throw, after the builder counts as built.</param>
    /// <param name="check">Checks the built services before the <see cref="OnStart"/> actions, by throwing.</param>
    /// <returns>The built services, after every <see cref="OnStart"/> action ran.</returns>
    /// <exception cref="InvalidOperationException">The builder was already built, or a logging level is bad.</exception>
    internal async Task<ServiceProvider> BuildCoreAsync(
        string alreadyBuilt, Action<IServiceCollection> register, Action<IServiceProvider> check)
    {
        if (_built)
            throw new InvalidOperationException(alreadyBuilt);
        _built = true;

        register(Services);

        var provider = Services.BuildServiceProvider();
        try
        {
            // a level in configuration that is not one fails here, not at the first log line
            _ = provider.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>().CurrentValue;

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
