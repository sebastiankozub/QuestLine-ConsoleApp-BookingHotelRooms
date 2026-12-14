using System.Collections.Concurrent;
using Commandeer.Console;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Commandeer.Asp.Tests;

/// <summary>Every outcome a sink from the host's container gets.</summary>
internal sealed class RecordingSink : IOutputSink
{
    private readonly ConcurrentQueue<SessionOutcome> _written = new();

    public IReadOnlyList<SessionOutcome> Outcomes => [.. _written];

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

    public IReadOnlyList<SessionOutcome> Formatted => [.. _formatted];

    public string Format(SessionOutcome outcome)
    {
        _formatted.Enqueue(outcome);
        return string.Empty;
    }
}

/// <summary>One event a <see cref="RecordingLoggerFactory"/> logger got, with its structured fields.</summary>
internal sealed record LogEvent(string Category, LogLevel Level, EventId Id, IReadOnlyDictionary<string, object?> Fields);

/// <summary>A host's <see cref="ILoggerFactory"/> that keeps every event of every category.</summary>
internal sealed class RecordingLoggerFactory : ILoggerFactory
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyList<LogEvent> Events => [.. _events];

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private sealed class Logger(RecordingLoggerFactory factory, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();

            factory._events.Enqueue(new LogEvent(category, logLevel, eventId, fields));
        }
    }
}

/// <summary>A hosted service that records whether the host started and stopped it.</summary>
internal sealed class ProbeHostedService : IHostedService
{
    public bool Started { get; private set; }

    public bool Stopped { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Started = true;
        return Task.CompletedTask;
    }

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

    public void Release() => _released.TrySetResult();

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _entered.TrySetResult();
        await _released.Task;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Waits for what the tests look at in the background.</summary>
internal static class Wait
{
    /// <summary>How long a test waits for anything.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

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
