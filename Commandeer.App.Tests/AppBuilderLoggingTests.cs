using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Commandeer.App.Tests;

/// <summary>
/// <see cref="AppBuilder.Logging"/> on an App-only builder (N2; D45's rules, moved from Console): levels under
/// <c>Logging:LogLevel</c> in <see cref="AppBuilder.Configuration"/> filter the entries, and a value that is not a
/// level fails <see cref="AppBuilder.BuildAsync"/> before any <see cref="AppBuilder.OnStart"/> action.
/// </summary>
public sealed class AppBuilderLoggingTests
{
    /// <summary>Keeps every entry it is given, after the factory's filters.</summary>
    private sealed class RecordingProvider : ILoggerProvider
    {
        /// <summary>The entries received so far, in order.</summary>
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        /// <inheritdoc />
        public ILogger CreateLogger(string categoryName) => new Logger(this);

        /// <inheritdoc />
        public void Dispose()
        {
        }

        /// <summary>Adds each entry to the provider's list.</summary>
        private sealed class Logger(RecordingProvider provider) : ILogger
        {
            /// <inheritdoc />
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            /// <inheritdoc />
            public bool IsEnabled(LogLevel logLevel) => true;

            /// <inheritdoc />
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (provider.Entries)
                    provider.Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }

    private RecordingProvider _provider = null!;
    private bool _started;

    [SetUp]
    public void SetUp()
    {
        _provider = new RecordingProvider();
        _started = false;
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    /// <summary>
    /// An App-only builder logging to the recording provider, with <paramref name="level"/> as the default level.
    /// </summary>
    private AppBuilder CreateApp(string level)
    {
        var app = AppBuilder.Create([]);
        app.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = level });
        app.Logging.AddProvider(_provider);
        app.OnStart(_ =>
        {
            _started = true;
            return Task.CompletedTask;
        });
        return app;
    }

    [Test]
    public async Task Configured_level_filters_entries()
    {
        var app = CreateApp("Warning");

        await using var provider = await app.BuildAsync();
        var logger = provider.GetRequiredService<ILogger<AppBuilderLoggingTests>>();
        logger.LogInformation("an information");
        logger.LogWarning("a warning");

        Assert.That(_provider.Entries, Is.EqualTo(new[] { (LogLevel.Warning, "a warning") }));
    }

    [Test]
    public void Unknown_level_fails_before_OnStart()
    {
        var app = CreateApp("Loud");

        Assert.Multiple(() =>
        {
            Assert.That(async () => await app.BuildAsync(), Throws.InvalidOperationException.With.Message.StartsWith(
                "Logging:LogLevel:Default is 'Loud', which is not a log level (").And.Message.EndsWith(")."));
            Assert.That(_started, Is.False);
        });
    }
}
