using System.Collections.Concurrent;
using Commandeer.Console;
using Microsoft.Extensions.Logging;

namespace Commandeer.Cmd.Tests;

/// <summary>Every outcome an app's output gets, with the thread it got it on.</summary>
internal sealed class RecordingSink : IOutputSink
{
    private readonly ConcurrentQueue<(SessionOutcome Outcome, int Thread)> _written = new();

    public IReadOnlyList<SessionOutcome> Outcomes => _written.Select(w => w.Outcome).ToList();

    public IReadOnlyList<int> Threads => _written.Select(w => w.Thread).ToList();

    public IEnumerable<object> Requests => Outcomes.Where(o => o.Request is not null).Select(o => o.Request!);

    /// <summary>Called with each outcome before it is recorded, for example to look at the attach pipe meanwhile.</summary>
    public Action<SessionOutcome> OnWrite { get; set; } = _ => { };

    public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        OnWrite(outcome);
        _written.Enqueue((outcome, Environment.CurrentManagedThreadId));
        return ValueTask.CompletedTask;
    }
}

/// <summary>One event a <see cref="RecordingLoggerFactory"/> logger got, with its structured fields.</summary>
internal sealed record LogEvent(string Category, LogLevel Level, EventId Id, IReadOnlyDictionary<string, object?> Fields);

/// <summary>An app's <see cref="ILoggerFactory"/> that keeps every event of every category.</summary>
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

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();

            factory._events.Enqueue(new LogEvent(category, logLevel, eventId, fields));
        }
    }
}

/// <summary>A UI thread stand-in: one thread that runs everything posted to its <see cref="SynchronizationContext"/>.</summary>
internal sealed class SingleThreadContext : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
    private readonly Thread _thread;

    public SingleThreadContext()
    {
        _thread = new Thread(() =>
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                callback(state);
        })
        { IsBackground = true, Name = "test UI thread" };
        _thread.Start();
    }

    public int ThreadId => _thread.ManagedThreadId;

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    /// <summary>Runs <paramref name="work"/> on the thread, as a form's event handler would.</summary>
    public Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try
            {
                done.SetResult(await work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }, null);
        return done.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}

/// <summary>The prompt's input: <see cref="ReadLine"/> blocks until the test gives it a line.</summary>
internal sealed class BlockingInput : TextReader
{
    private readonly BlockingCollection<string?> _lines = new();

    public void Give(string? line) => _lines.Add(line);

    public override string? ReadLine() => _lines.Take();
}
