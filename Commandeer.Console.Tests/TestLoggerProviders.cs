using Microsoft.Extensions.Logging;

namespace Commandeer.Console.Tests;

/// <summary>One entry a <see cref="RecordingLoggerProvider"/> received.</summary>
/// <param name="Category">The logger's category.</param>
/// <param name="Level">The entry's level.</param>
/// <param name="Message">The formatted message.</param>
/// <param name="State">The entry's structured values.</param>
/// <param name="Exception">The exception attached to the entry, if any.</param>
internal sealed record ProviderEntry(
    string Category,
    LogLevel Level,
    string Message,
    IReadOnlyList<KeyValuePair<string, object?>> State,
    Exception? Exception);

/// <summary>
/// An <see cref="ILoggerProvider"/> that records every entry of every category; used next to a
/// <see cref="ThrowingLoggerProvider"/> in a real <see cref="LoggerFactory"/>, so the factory's own error handling
/// is what the pipeline meets (F26).
/// </summary>
internal sealed class RecordingLoggerProvider : ILoggerProvider
{
    /// <summary>The entries received so far, in order.</summary>
    public List<ProviderEntry> Entries { get; } = [];

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <summary>Adds each entry to the provider's list.</summary>
    private sealed class Logger(RecordingLoggerProvider provider, string category) : ILogger
    {
        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var pairs = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToList() ?? [];
            lock (provider.Entries)
                provider.Entries.Add(new ProviderEntry(category, logLevel, formatter(state, exception), pairs, exception));
        }
    }
}

/// <summary>
/// An <see cref="ILoggerProvider"/> whose loggers of one category throw from <see cref="ILogger.Log{TState}"/>, and
/// optionally from <see cref="ILogger.BeginScope{TState}"/>: a broken logging provider (F26).
/// </summary>
/// <param name="category">The category whose loggers throw; other categories do nothing.</param>
/// <param name="throwOnScope">Whether <see cref="ILogger.BeginScope{TState}"/> throws too.</param>
internal sealed class ThrowingLoggerProvider(string category, bool throwOnScope = false) : ILoggerProvider
{
    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new Logger(categoryName == category, throwOnScope);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <summary>Throws from the calls the provider names, when its category is the chosen one.</summary>
    private sealed class Logger(bool broken, bool throwOnScope) : ILogger
    {
        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull =>
            broken && throwOnScope ? throw new InvalidOperationException("broken scope") : null;

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (broken)
                throw new InvalidOperationException("broken provider");
        }
    }
}
