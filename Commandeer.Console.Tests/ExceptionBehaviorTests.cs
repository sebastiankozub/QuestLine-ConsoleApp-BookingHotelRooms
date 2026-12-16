using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Commandeer.Console.Core;
using Commandeer.Cqrs;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>
/// The built-in exception behaviour (C3): a fault becomes <see cref="Error.UnexpectedCode"/> with a short id that
/// matches the logged entry, and the caller's own cancellation becomes <see cref="Error.CancelledCode"/>.
/// </summary>
public sealed class ExceptionBehaviorTests
{
    private static readonly Regex IdMessage = new(@"^An unexpected error occurred \(id ([0-9a-f]{8})\)\.$");

    private Probe probe = null!;
    private RecordingLoggerFactory logs = null!;

    [SetUp]
    public void SetUp()
    {
        probe = new Probe();
        logs = new RecordingLoggerFactory();
    }

    [TearDown]
    public void TearDown() => logs.Dispose();

    private ServiceProvider Build(bool logging = true, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(probe)
            .AddCommandeerCqrs(typeof(ExceptionBehaviorTests).Assembly);
        if (logging)
            services.AddSingleton<ILoggerFactory>(logs);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>The id in an Unexpected reply; fails the test when the reply does not follow the rule.</summary>
    private static string IdOf<T>(Result<T> result)
    {
        Assert.That(result.IsFailure, Is.True, "expected a failure");
        Assert.That(result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
        var match = IdMessage.Match(result.Error.Message);
        Assert.That(match.Success, Is.True, $"not the id message: {result.Error.Message}");
        return match.Groups[1].Value;
    }

    [Test]
    public async Task Fault_becomes_unexpected_with_an_id_and_no_exception_message()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();
        var commands = services.GetRequiredService<ICommandDispatcher>();

        var first = await queries.QueryAsync(new FaultQuery());
        var second = await queries.QueryAsync(new FaultQuery());
        var command = await commands.SendAsync(new FaultCommand());
        var withValue = await commands.SendAsync(new FaultValueCommand());
        var untyped = await services.GetRequiredService<IDispatcher>().SendAsync((object)new FaultQuery());

        var firstId = IdOf(first);
        var secondId = IdOf(second);
        IdOf(command);
        IdOf(withValue);
        IdOf(untyped);
        Assert.Multiple(() =>
        {
            Assert.That(new[] { first.Error, second.Error, command.Error, withValue.Error, untyped.Error }
                .Select(e => e.Message), Has.None.Contains("secret detail"));
            Assert.That(firstId, Is.Not.EqualTo(secondId));
        });
    }

    [Test]
    public async Task Logged_entry_has_the_reply_id_and_the_exception()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new FaultQuery());

        var id = IdOf(result);
        var entry = logs.Entries.Single(e => e.Category == ExceptionBehavior<FaultQuery, int>.Category && e.Level == LogLevel.Error);
        Assert.Multiple(() =>
        {
            Assert.That(entry.Exception, Is.SameAs(probe.Thrown));
            Assert.That(entry.Message, Does.Contain(id).And.Contain(nameof(FaultQuery)));
            Assert.That(entry.State, Does.Contain(new KeyValuePair<string, object?>("ErrorId", id)));
        });
    }

    [Test]
    public async Task Without_logging_the_reply_still_has_an_id()
    {
        using var services = Build(logging: false);

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new FaultQuery());

        IdOf(result);
        Assert.That(logs.Entries, Is.Empty);
    }

    [Test]
    public async Task Callers_cancellation_becomes_cancelled()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();
        using var waiting = new CancellationTokenSource();

        var early = await queries.QueryAsync(new CheckQuery(), new CancellationToken(canceled: true));
        var pending = queries.QueryAsync(new WaitingQuery(), waiting.Token);
        await probe.Started.Task;
        await waiting.CancelAsync();
        var late = await pending;

        Assert.Multiple(() =>
        {
            Assert.That(early.Error, Is.EqualTo(Error.Cancelled("CheckQuery was cancelled.")));
            Assert.That(late.Error, Is.EqualTo(Error.Cancelled("WaitingQuery was cancelled.")));
            Assert.That(logs.Entries.Where(e => e.Level == LogLevel.Error), Is.Empty);
        });
    }

    [Test]
    public async Task Only_the_callers_cancellation_is_cancelled()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var timeout = await queries.QueryAsync(new TimeoutQuery());
        var fault = await queries.QueryAsync(new FaultQuery(), new CancellationToken(canceled: true));

        var timeoutId = IdOf(timeout);
        var faultId = IdOf(fault);
        Assert.That(logs.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.State),
            Has.Exactly(1).Contains(new KeyValuePair<string, object?>("ErrorId", timeoutId))
                .And.Exactly(1).Contains(new KeyValuePair<string, object?>("ErrorId", faultId)));
    }

    [Test]
    public async Task Behaviour_and_handler_resolution_faults_are_caught()
    {
        using var services = Build(configure: s => s.AddCommandeerBehavior<ThrowingBehavior>());
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var fromBehaviour = await queries.QueryAsync(new GuardedQuery());
        var fromResolution = await queries.QueryAsync(new UnresolvableQuery());

        IdOf(fromBehaviour);
        IdOf(fromResolution);
    }

    [Test]
    public async Task Behaviour_outside_the_builtin_sees_the_failure_and_its_own_throw_escapes()
    {
        using var services = Build(configure: s => s
            .AddCommandeerBehavior<OutsideRecorder>()
            .AddCommandeerBehavior<OutsideThrower>());
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var result = await queries.QueryAsync(new FaultQuery());
        var escaped = Assert.ThrowsAsync<InvalidOperationException>(() => queries.QueryAsync(new OutsideQuery()));

        var id = IdOf(result);
        Assert.Multiple(() =>
        {
            Assert.That(probe.SeenOutside, Has.Count.EqualTo(1));
            Assert.That(probe.SeenOutside[0].Error.Message, Does.Contain(id));
            Assert.That(escaped, Is.SameAs(probe.ThrownOutside));
        });
    }

    [Test]
    public async Task Registering_cqrs_twice_adds_the_behaviour_once()
    {
        using var services = Build(configure: s => s.AddCommandeerCqrs());

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new FaultQuery());

        IdOf(result);
        Assert.That(logs.Entries.Count(e => e.Category == ExceptionBehavior<FaultQuery, int>.Category && e.Level == LogLevel.Error),
            Is.EqualTo(1));
    }

    [Test]
    public void Dispatcher_without_the_behaviour_catches_nothing()
    {
        using var services = new ServiceCollection()
            .AddSingleton(probe)
            .AddSingleton<IDispatcher, Dispatcher>()
            .AddTransient<IRequestHandler<FaultQuery, int>, FaultQueryHandler>()
            .BuildServiceProvider();

        var thrown = Assert.ThrowsAsync<InvalidOperationException>(
            () => services.GetRequiredService<IDispatcher>().SendAsync(new FaultQuery()));

        Assert.That(thrown, Is.SameAs(probe.Thrown));
    }

    [Test]
    public async Task Session_line_cancelled_while_running_is_a_cancelled_outcome()
    {
        using var services = Build();
        var sink = new RecordingSink();
        await using var session = new CommandSession(
            new ConsoleCommands([typeof(SlowCommand), typeof(HelpCommand), typeof(ExitCommand)]),
            services.GetRequiredService<IDispatcher>(),
            [sink]);
        using var caller = new CancellationTokenSource();

        var running = session.ExecuteAsync("Slow()", caller.Token);
        await probe.Started.Task;
        await caller.CancelAsync();
        var outcome = await running;

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            // the dispatcher says SlowCommand; the session names the command as typed (A2, D37)
            Assert.That(outcome.Result.Error, Is.EqualTo(Error.Cancelled("Slow was cancelled.")));
            Assert.That(sink.Outcomes, Is.EqualTo(new[] { outcome }));
        });
    }

    [Test]
    public async Task Throwing_provider_on_the_fault_entry_keeps_the_unexpected_reply()
    {
        var recording = new RecordingLoggerProvider();
        using var factory = new LoggerFactory(
            [new ThrowingLoggerProvider(ExceptionBehavior<FaultQuery, int>.Category), recording]);
        await using var services = new ServiceCollection()
            .AddSingleton(probe)
            .AddSingleton<ILoggerFactory>(factory)
            .AddCommandeerCqrs(typeof(ExceptionBehaviorTests).Assembly)
            .BuildServiceProvider();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new FaultQuery());

        IdOf(result);
        var lines = recording.Entries.Where(e => e.Category == LoggingBehavior<FaultQuery, int>.Category).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Count.EqualTo(1));
            Assert.That(lines.Select(l => l.Level), Has.All.EqualTo(LogLevel.Error));
            Assert.That(lines.Select(l => l.Message), Has.All.Contains(Error.UnexpectedCode));
        });
    }

    /// <summary>What the handlers and behaviours below share with the test.</summary>
    private sealed class Probe
    {
        public InvalidOperationException Thrown { get; } = new("secret detail");

        public InvalidOperationException ThrownOutside { get; } = new("outside");

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<Result<int>> SeenOutside { get; } = [];
    }

    private sealed record LogEntry(
        string Category, LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> State, Exception? Exception);

    /// <summary>Records every entry of every logger it creates; Logging Abstractions only.</summary>
    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public List<LogEntry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Entries, categoryName);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class RecordingLogger(List<LogEntry> entries, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var pairs = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            lock (entries)
                entries.Add(new LogEntry(category, logLevel, formatter(state, exception), pairs.ToList(), exception));
        }
    }

    private sealed class RecordingSink : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            return ValueTask.CompletedTask;
        }
    }

    private sealed record FaultQuery : IQuery<int>;

    private sealed record FaultCommand : ICommand;

    private sealed record FaultValueCommand : ICommand<int>;

    private sealed record CheckQuery : IQuery<int>;

    private sealed record WaitingQuery : IQuery<int>;

    private sealed record TimeoutQuery : IQuery<int>;

    private sealed record GuardedQuery : IQuery<int>;

    private sealed record UnresolvableQuery : IQuery<int>;

    private sealed record OutsideQuery : IQuery<int>;

    private sealed record SlowCommand : ICommand;

    /// <summary>Never registered: a handler that needs it cannot be resolved.</summary>
    private sealed class MissingService;

    private sealed class FaultQueryHandler(Probe probe) : IQueryHandler<FaultQuery, int>
    {
        public Task<Result<int>> HandleAsync(FaultQuery query, CancellationToken cancellationToken = default) =>
            throw probe.Thrown;
    }

    private sealed class FaultCommandHandler : ICommandHandler<FaultCommand>
    {
        public Task<Result<Unit>> HandleAsync(FaultCommand command, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("secret detail");
    }

    private sealed class FaultValueCommandHandler : ICommandHandler<FaultValueCommand, int>
    {
        public Task<Result<int>> HandleAsync(FaultValueCommand command, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("secret detail");
    }

    private sealed class CheckHandler : IQueryHandler<CheckQuery, int>
    {
        public Task<Result<int>> HandleAsync(CheckQuery query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Result.Success(1));
        }
    }

    private sealed class WaitingHandler(Probe probe) : IQueryHandler<WaitingQuery, int>
    {
        public async Task<Result<int>> HandleAsync(WaitingQuery query, CancellationToken cancellationToken = default)
        {
            probe.Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Result.Success(1);
        }
    }

    /// <summary>A handler's own timeout: the caller's token is untouched.</summary>
    private sealed class TimeoutHandler : IQueryHandler<TimeoutQuery, int>
    {
        public Task<Result<int>> HandleAsync(TimeoutQuery query, CancellationToken cancellationToken = default) =>
            throw new TaskCanceledException("The request timed out.");
    }

    private sealed class GuardedHandler : IQueryHandler<GuardedQuery, int>
    {
        public Task<Result<int>> HandleAsync(GuardedQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(1));
    }

    private sealed class UnresolvableHandler(MissingService missing) : IQueryHandler<UnresolvableQuery, int>
    {
        public Task<Result<int>> HandleAsync(UnresolvableQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(missing.GetHashCode()));
    }

    private sealed class OutsideHandler : IQueryHandler<OutsideQuery, int>
    {
        public Task<Result<int>> HandleAsync(OutsideQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(1));
    }

    private sealed class SlowHandler(Probe probe) : ICommandHandler<SlowCommand>
    {
        public async Task<Result<Unit>> HandleAsync(SlowCommand command, CancellationToken cancellationToken = default)
        {
            probe.Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Unit.Value;
        }
    }

    /// <summary>Default order: inside the built-in.</summary>
    private sealed class ThrowingBehavior : IPipelineBehavior<GuardedQuery, int>
    {
        public Task<Result<int>> HandleAsync(GuardedQuery request, Func<Task<Result<int>>> next, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("behaviour fault");
    }

    /// <summary>Below -400: outside the built-in, so it sees the built-in's reply.</summary>
    private sealed class OutsideRecorder(Probe probe) : IPipelineBehavior<FaultQuery, int>
    {
        public int Order => -500;

        public async Task<Result<int>> HandleAsync(FaultQuery request, Func<Task<Result<int>>> next, CancellationToken cancellationToken)
        {
            var result = await next();
            probe.SeenOutside.Add(result);
            return result;
        }
    }

    /// <summary>Below -400: what it throws itself nobody catches.</summary>
    private sealed class OutsideThrower(Probe probe) : IPipelineBehavior<OutsideQuery, int>
    {
        public int Order => -500;

        public Task<Result<int>> HandleAsync(OutsideQuery request, Func<Task<Result<int>>> next, CancellationToken cancellationToken) =>
            throw probe.ThrownOutside;
    }
}
