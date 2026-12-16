using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>
/// <see cref="CommandeerApp.Logging"/> (A5, design D37): an <see cref="ILoggingBuilder"/> with no providers by default,
/// whose levels the app's configuration sets under <c>Logging:LogLevel</c>.
/// </summary>
public sealed class CommandeerAppLoggingTests
{
    private const string Category = "Commandeer.Cqrs.LoggingBehavior";

    /// <summary>Public, as the app's lines run it as a command (docs/lessons.md); its handler finds nothing.</summary>
    public sealed record MissingHotelQuery : IQuery<int>;

    private sealed class MissingHotelHandler : IQueryHandler<MissingHotelQuery, int>
    {
        public Task<Result<int>> HandleAsync(MissingHotelQuery request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<int>(Error.NotFound("no such hotel")));
    }

    /// <summary>Keeps every entry it is given, after the factory's filters.</summary>
    private sealed class RecordingProvider : ILoggerProvider
    {
        public List<(string Category, LogLevel Level, string Message)> Entries { get; } = [];

        public List<(LogLevel Level, string Message)> Lines
        {
            get
            {
                lock (Entries)
                    return Entries.Where(e => e.Category == Category).Select(e => (e.Level, e.Message)).ToList();
            }
        }

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(RecordingProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (provider.Entries)
                    provider.Entries.Add((category, logLevel, formatter(state, exception)));
            }
        }
    }

    private RecordingProvider _provider = null!;
    private StringWriter _console = null!;

    [SetUp]
    public void SetUp()
    {
        _provider = new RecordingProvider();
        _console = new StringWriter();
    }

    [TearDown]
    public void TearDown()
    {
        _console.Dispose();
        _provider.Dispose();
    }

    /// <summary>An app on the test console with every orphan's handler, reading these lines.</summary>
    private CommandeerApp CreateApp(params string[] lines)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.Input = new StringReader(string.Join(Environment.NewLine, lines));
        app.Console.Output = _console;
        CommandeerAppTests.RegisterOrphanHandlers(app.Services);
        return app;
    }

    private static void Configure(CommandeerApp app, params (string Key, string Value)[] settings) =>
        app.Configuration.AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)));

    private static Task Run(CommandeerApp app) => app.RunAsync(typeof(CommandeerAppLoggingTests).Assembly);

    private static string Pattern(string request, string outcome) => $@"^{request} ended with {outcome} in \d+ ms\.$";

    [Test]
    public async Task Logging_has_no_providers_by_default()
    {
        var app = CreateApp("Note(x)");
        ILoggerFactory? factory = null;
        ILoggerProvider[] providers = [];
        app.OnStart(provider =>
        {
            factory = provider.GetService<ILoggerFactory>();
            providers = provider.GetServices<ILoggerProvider>().ToArray();
            return Task.CompletedTask;
        });

        await Run(app);

        var lines = _console.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Multiple(() =>
        {
            Assert.That(app.Logging, Is.InstanceOf<ILoggingBuilder>());
            Assert.That(app.Logging.Services, Is.SameAs(app.Services));
            Assert.That(factory, Is.Not.Null);
            Assert.That(providers, Is.Empty);
            Assert.That(lines, Has.Length.EqualTo(2), "the outcome and the exit, as JSON");
            Assert.That(lines, Has.All.StartWith("{"));
        });
    }

    [Test]
    public async Task Provider_added_to_Logging_gets_the_request_line()
    {
        var app = CreateApp("Note(x)");
        app.Logging.AddProvider(_provider);

        await Run(app);

        var line = _provider.Lines.Single();
        Assert.Multiple(() =>
        {
            Assert.That(line.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(line.Message, Does.Match(Pattern("NoteCommand", "Succeeded")));
        });
    }

    [Test]
    public async Task Configured_default_level_filters_lines()
    {
        var app = CreateApp("Note(x)", "MissingHotel()");
        app.Logging.AddProvider(_provider);
        Configure(app, ("Logging:LogLevel:Default", "Warning"));

        await Run(app);

        var line = _provider.Lines.Single();
        Assert.Multiple(() =>
        {
            Assert.That(line.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(line.Message, Does.Match(Pattern(nameof(MissingHotelQuery), "NotFound")));
        });
    }

    [Test]
    public async Task Configured_category_level_overrides_the_default()
    {
        var app = CreateApp("Note(x)");
        app.Logging.AddProvider(_provider);
        Configure(app, ("Logging:LogLevel:Default", "Warning"), ($"Logging:LogLevel:{Category}", "Information"));

        await Run(app);

        Assert.That(_provider.Lines.Single().Message, Does.Match(Pattern("NoteCommand", "Succeeded")));
    }

    [Test]
    public async Task Configuration_added_later_is_read()
    {
        var app = CreateApp("Note(x)");
        app.Logging.AddProvider(_provider);
        Configure(app, ("Logging:LogLevel:Default", "None"));

        await Run(app);

        Assert.That(_provider.Entries, Is.Empty);
    }

    /// <summary>The code's filter is more specific than, or as specific as, the configured rule.</summary>
    [TestCase("Default", Category)]
    [TestCase("Default", null)]
    [TestCase(Category, Category)]
    public async Task Filter_in_code_wins_over_configuration(string configured, string? filtered)
    {
        var app = CreateApp("Note(x)");
        app.Logging.AddProvider(_provider);
        Configure(app, ($"Logging:LogLevel:{configured}", "Warning"));
        app.Logging.AddFilter(filtered, LogLevel.Information);

        await Run(app);

        Assert.That(_provider.Lines.Single().Message, Does.Match(Pattern("NoteCommand", "Succeeded")));
    }

    [Test]
    public async Task Unknown_level_fails_at_startup()
    {
        const string message =
            "Logging:LogLevel:Default is 'Loud', which is not a log level (Trace, Debug, Information, Warning, Error, Critical, None).";
        var started = 0;

        var prompt = CreateApp("Note(x)");
        Configure(prompt, ("Logging:LogLevel:Default", "Loud"));
        prompt.OnStart(_ => Task.FromResult(started++));
        var embedded = CreateApp();
        Configure(embedded, ("Logging:LogLevel:Default", "Loud"));
        embedded.OnStart(_ => Task.FromResult(started++));

        var promptFailure = Assert.ThrowsAsync<InvalidOperationException>(() => Run(prompt));
        var embeddedFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => embedded.BuildSessionAsync(typeof(CommandeerAppLoggingTests).Assembly));

        // level names compare ignoring case
        var lower = CreateApp("Note(x)", "MissingHotel()");
        lower.Logging.AddProvider(_provider);
        Configure(lower, ("Logging:LogLevel:Default", "warning"));
        await Run(lower);

        Assert.Multiple(() =>
        {
            Assert.That(promptFailure!.Message, Is.EqualTo(message));
            Assert.That(embeddedFailure!.Message, Is.EqualTo(message));
            Assert.That(started, Is.Zero, "no OnStart action ran");
            Assert.That(_provider.Lines.Single().Message, Does.Match(Pattern(nameof(MissingHotelQuery), "NotFound")));
        });
    }

    [Test]
    public void Unknown_level_message_quotes_the_trimmed_value()
    {
        var app = CreateApp("Note(x)");
        Configure(app, ("Logging:LogLevel:Default", " Loud "));

        var failure = Assert.ThrowsAsync<InvalidOperationException>(() => Run(app));

        Assert.That(failure!.Message, Is.EqualTo(
            "Logging:LogLevel:Default is 'Loud', which is not a log level (Trace, Debug, Information, Warning, Error, Critical, None)."));
    }

    [Test]
    public async Task Level_with_spaces_around_it_is_read()
    {
        var app = CreateApp("Note(x)", "MissingHotel()");
        app.Logging.AddProvider(_provider);
        Configure(app, ("Logging:LogLevel:Default", " Warning "));

        await Run(app);

        Assert.That(_provider.Lines.Single().Message, Does.Match(Pattern(nameof(MissingHotelQuery), "NotFound")));
    }

    [TestCase("Default", "2")]
    [TestCase(Category, "4")]
    public void Numeric_level_fails_at_startup(string key, string level)
    {
        var message = $"Logging:LogLevel:{key} is '{level}', which is not a log level " +
            "(Trace, Debug, Information, Warning, Error, Critical, None).";
        var started = 0;

        var prompt = CreateApp("Note(x)");
        Configure(prompt, ($"Logging:LogLevel:{key}", level));
        prompt.OnStart(_ => Task.FromResult(started++));
        var embedded = CreateApp();
        Configure(embedded, ($"Logging:LogLevel:{key}", level));
        embedded.OnStart(_ => Task.FromResult(started++));

        var promptFailure = Assert.ThrowsAsync<InvalidOperationException>(() => Run(prompt));
        var embeddedFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => embedded.BuildSessionAsync(typeof(CommandeerAppLoggingTests).Assembly));

        Assert.Multiple(() =>
        {
            Assert.That(promptFailure!.Message, Is.EqualTo(message));
            Assert.That(embeddedFailure!.Message, Is.EqualTo(message));
            Assert.That(started, Is.Zero, "no OnStart action ran");
        });
    }

    [Test]
    public async Task Services_AddLogging_and_Logging_share_one_factory()
    {
        var app = CreateApp("Note(x)");
        var other = new RecordingProvider();
        app.Logging.AddProvider(_provider);
        app.Services.AddLogging(builder => builder.AddProvider(other));

        await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(_provider.Lines, Has.Count.EqualTo(1));
            Assert.That(other.Lines, Has.Count.EqualTo(1));
        });
    }
}
