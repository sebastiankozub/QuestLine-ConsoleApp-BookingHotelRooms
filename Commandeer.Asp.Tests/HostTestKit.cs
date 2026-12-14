using System.Collections.Concurrent;
using Commandeer.Console;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Commandeer.Asp.Tests;

/// <summary>Every outcome a sink from the host's container gets.</summary>
internal sealed class RecordingSink : IOutputSink
{
    private readonly ConcurrentQueue<SessionOutcome> _written = new();

    /// <summary>The outcomes written so far, in order.</summary>
    public IReadOnlyList<SessionOutcome> Outcomes => [.. _written];

    /// <summary>Records <paramref name="outcome"/>.</summary>
    /// <param name="outcome">The outcome the session delivered.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        _written.Enqueue(outcome);
        return ValueTask.CompletedTask;
    }
}

/// <summary>A formatter that records each outcome it is asked to format, for a text sink on the console.</summary>
internal sealed class RecordingFormatter : IOutputFormatter
{
    private readonly ConcurrentQueue<SessionOutcome> _formatted = new();

    /// <summary>The outcomes formatted so far, in order.</summary>
    public IReadOnlyList<SessionOutcome> Formatted => [.. _formatted];

    /// <summary>Records <paramref name="outcome"/>.</summary>
    /// <param name="outcome">The outcome to format.</param>
    /// <returns>An empty text.</returns>
    public string Format(SessionOutcome outcome)
    {
        _formatted.Enqueue(outcome);
        return string.Empty;
    }
}

/// <summary>One event a <see cref="RecordingLoggerFactory"/> logger got, with its structured fields.</summary>
/// <param name="Category">The logger's category.</param>
/// <param name="Level">The event's level.</param>
/// <param name="Id">The event's id.</param>
/// <param name="Fields">The structured fields of the event's state; none when the state has none.</param>
/// <param name="Exception">The exception logged with the event; null when none.</param>
internal sealed record LogEvent(
    string Category, LogLevel Level, EventId Id, IReadOnlyDictionary<string, object?> Fields, Exception? Exception = null);

/// <summary>A host's <see cref="ILoggerFactory"/> that keeps every event of every category.</summary>
internal sealed class RecordingLoggerFactory : ILoggerFactory
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    /// <summary>The events logged so far, in order, of every category.</summary>
    public IReadOnlyList<LogEvent> Events => [.. _events];

    /// <summary>Creates a logger that records into <see cref="Events"/>.</summary>
    /// <param name="categoryName">The logger's category.</param>
    /// <returns>The logger.</returns>
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    /// <summary>Ignores <paramref name="provider"/>: the events are only recorded.</summary>
    /// <param name="provider">The provider the host adds.</param>
    public void AddProvider(ILoggerProvider provider)
    {
    }

    /// <summary>Nothing to release.</summary>
    public void Dispose()
    {
    }

    /// <summary>A logger of one category that records every event into its factory.</summary>
    /// <param name="factory">The factory whose <see cref="Events"/> it fills.</param>
    /// <param name="category">The logger's category.</param>
    private sealed class Logger(RecordingLoggerFactory factory, string category) : ILogger
    {
        /// <summary>No scopes.</summary>
        /// <typeparam name="TState">The scope's state.</typeparam>
        /// <param name="state">Not used.</param>
        /// <returns>Null.</returns>
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        /// <summary>Every level is recorded.</summary>
        /// <param name="logLevel">Not used.</param>
        /// <returns>True.</returns>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <summary>Records the event with its structured fields and exception.</summary>
        /// <typeparam name="TState">The event's state.</typeparam>
        /// <param name="logLevel">The event's level.</param>
        /// <param name="eventId">The event's id.</param>
        /// <param name="state">The event's state, read for its fields.</param>
        /// <param name="exception">The exception logged with it, or null.</param>
        /// <param name="formatter">Not used.</param>
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();

            factory._events.Enqueue(new LogEvent(category, logLevel, eventId, fields, exception));
        }
    }
}

/// <summary>A hosted service that records whether the host started and stopped it.</summary>
internal sealed class ProbeHostedService : IHostedService
{
    /// <summary>True once the host started it.</summary>
    public bool Started { get; private set; }

    /// <summary>True once the host stopped it.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Marks <see cref="Started"/>.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Started = true;
        return Task.CompletedTask;
    }

    /// <summary>Marks <see cref="Stopped"/>.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Stopped = true;
        return Task.CompletedTask;
    }
}

/// <summary>A hosted service whose start waits until the test releases it, so the host is not started meanwhile.</summary>
internal sealed class GateHostedService : IHostedService
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once the host called <see cref="StartAsync"/>.</summary>
    public Task Entered => _entered.Task;

    /// <summary>Lets the host's start go on.</summary>
    public void Release() => _released.TrySetResult();

    /// <summary>Marks <see cref="Entered"/> and waits until <see cref="Release"/> is called.</summary>
    /// <param name="cancellationToken">Not used: only the test releases it.</param>
    /// <returns>A task that completes once released.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _entered.TrySetResult();
        await _released.Task;
    }

    /// <summary>Nothing to stop.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Waits for what the tests look at in the background.</summary>
internal static class Wait
{
    /// <summary>How long a test waits for anything.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Polls <paramref name="condition"/> until it is true, at most <see cref="Patience"/>.</summary>
    /// <param name="condition">What the test waits for.</param>
    /// <param name="what">Names the condition in the failure message.</param>
    /// <returns>A task that completes once the condition is true.</returns>
    /// <exception cref="AssertionException">The condition stayed false for <see cref="Patience"/>.</exception>
    public static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new AssertionException($"Timed out waiting until {what}.");
            await Task.Delay(10);
        }
    }
}
