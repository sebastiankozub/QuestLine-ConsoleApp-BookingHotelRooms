using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Commandeer.Cqrs;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>
/// The built-in event behaviour (C6, design 4.3 and D37): a command handler raises events through
/// <see cref="IEventCollector"/>, and once the command has succeeded they are published in raise order to every
/// scanned <see cref="IEventHandler{TEvent}"/> of their exact type; a failed command or a query publishes nothing,
/// and a throwing event handler is logged without undoing the command.
/// </summary>
public sealed class EventBehaviorTests
{
    private const string Category = "Commandeer.Cqrs.EventBehavior";

    private Probe probe = null!;
    private RecordingLoggerFactory logs = null!;

    [SetUp]
    public void SetUp()
    {
        probe = new Probe();
        logs = new RecordingLoggerFactory();
    }

    [TearDown]
    public void TearDown()
    {
        probe.Caller.Dispose();
        logs.Dispose();
    }

    private ServiceProvider Build(bool logging = true, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(probe)
            .AddScoped<UnitOfWork>()
            .AddCommandeerCqrs(typeof(EventBehaviorTests).Assembly);
        if (logging)
            services.AddSingleton<ILoggerFactory>(logs);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>The entries of the event behaviour's own category.</summary>
    private List<LogEntry> Lines => logs.Entries.Where(e => e.Category == Category).ToList();

    private static object? ValueOf(IEnumerable<KeyValuePair<string, object?>> pairs, string key) =>
        pairs.FirstOrDefault(p => p.Key == key).Value;

    [Test]
    public async Task Event_is_published_after_the_command_succeeds()
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new RaiseOneCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value, Is.EqualTo("ok"));
            Assert.That(probe.Calls, Is.EqualTo(new[] { "handler", "First:A(1)", "Second:A(1)" }));
        });
    }

    [Test]
    public async Task Events_are_published_in_raise_order_to_handlers_in_registration_order()
    {
        using var services = Build();
        string[] aHandlers;
        using (var scope = services.CreateScope())
            aHandlers = scope.ServiceProvider.GetServices<IEventHandler<A>>().Select(h => h.GetType().Name).ToArray();
        Assert.That(aHandlers, Has.Length.EqualTo(2));
        var first = Label(aHandlers[0]);
        var second = Label(aHandlers[1]);

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new RaiseManyCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.Calls, Is.EqualTo(new[]
            {
                "handler", $"{first}:A(1)", $"{second}:A(1)", "B(2)", $"{first}:A(3)", $"{second}:A(3)",
            }));
        });

        static string Label(string handlerType) => handlerType == nameof(FirstAHandler) ? "First" : "Second";
    }

    [TestCase(FailMode.Conflict, Error.ConflictCode)]
    [TestCase(FailMode.Throw, Error.UnexpectedCode)]
    [TestCase(FailMode.RaiseNull, Error.UnexpectedCode)]
    public async Task Failed_command_publishes_nothing(FailMode mode, string code)
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new FailingCommand(mode));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Code, Is.EqualTo(code));
            if (code == Error.UnexpectedCode)
                Assert.That(result.Error.Message, Does.Match(@"^An unexpected error occurred \(id [0-9a-f]{8}\)\.$"));
            Assert.That(probe.Calls, Is.EqualTo(new[] { "handler" }), "no event handler ran");
        });
        if (mode == FailMode.RaiseNull)
            Assert.That(logs.Entries.Single(e => e.Category == "Commandeer.Cqrs.ExceptionBehavior").Exception,
                Is.TypeOf<ArgumentNullException>());
    }

    [Test]
    public async Task Failure_from_an_app_behaviour_inside_drops_the_events()
    {
        using var services = Build(configure: s => s.AddCommandeerBehavior<SaveFailsBehavior>());

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new SaveFailsCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Code, Is.EqualTo(Error.ConflictCode));
            Assert.That(result.Error.Message, Is.EqualTo("save failed"));
            Assert.That(probe.Calls, Is.EqualTo(new[] { "handler", "save" }), "no event handler ran");
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Failing_event_handler_is_logged_and_does_not_undo_the_command(bool logging)
    {
        probe.FirstAThrows = true;
        using var services = Build(logging);

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new RaiseTwoCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.Calls, Does.Contain("Second:A(1)"));
            Assert.That(probe.Calls, Does.Contain("B(2)"));
            Assert.That(probe.Calls, Does.Not.Contain("First:A(1)"));
        });
        if (!logging)
        {
            Assert.That(logs.Entries, Is.Empty);
            return;
        }

        var line = Lines.Single();
        Assert.Multiple(() =>
        {
            Assert.That(line.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(line.Exception, Is.SameAs(probe.Thrown));
            Assert.That(ValueOf(line.State, "EventHandler"), Is.EqualTo(nameof(FirstAHandler)));
            Assert.That(ValueOf(line.State, "EventName"), Is.EqualTo(nameof(A)));
            Assert.That(ValueOf(line.State, "RequestName"), Is.EqualTo(nameof(RaiseTwoCommand)));
            Assert.That(line.Message,
                Is.EqualTo($"{nameof(FirstAHandler)} failed handling A raised by {nameof(RaiseTwoCommand)}."));
        });
    }

    [Test]
    public async Task Events_raised_by_a_query_are_not_published()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new RaisingQuery());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.Calls, Is.EqualTo(new[] { "query" }), "no event handler ran");
        });
    }

    [Test]
    public async Task Event_handlers_run_in_the_commands_scope_and_each_send_publishes_its_own_events()
    {
        using var services = Build();
        var commands = services.GetRequiredService<ICommandDispatcher>();

        await commands.SendAsync(new UnitOfWorkCommand());
        await commands.SendAsync(new UnitOfWorkCommand());

        Assert.That(probe.UnitsSeen, Has.Count.EqualTo(4), "two sends, each by the command handler and one event handler");
        Assert.Multiple(() =>
        {
            Assert.That(probe.Calls.Count(c => c == "First:A(1)"), Is.EqualTo(2), "2 deliveries, not 3");
            Assert.That(probe.UnitsSeen[0].Who, Is.EqualTo("handler"));
            Assert.That(probe.UnitsSeen[1].Who, Is.EqualTo("First"));
            Assert.That(probe.UnitsSeen[1].Unit, Is.SameAs(probe.UnitsSeen[0].Unit), "same scope in the first send");
            Assert.That(probe.UnitsSeen[3].Unit, Is.SameAs(probe.UnitsSeen[2].Unit), "same scope in the second send");
            Assert.That(probe.UnitsSeen[2].Unit, Is.Not.SameAs(probe.UnitsSeen[0].Unit), "each send its own scope");
        });
    }

    [Test]
    public async Task Raising_from_an_event_handler_is_refused()
    {
        probe.FirstARaisesB = true;
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new RaiseOneCommand());

        var line = Lines.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.Calls, Does.Not.Contain("B(2)"));
            Assert.That(line.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(line.Exception, Is.TypeOf<InvalidOperationException>());
            Assert.That(line.Exception!.Message,
                Is.EqualTo("B was raised while events were being published; raise events from a command handler."));
        });
    }

    [Test]
    public async Task Events_of_a_succeeded_command_are_delivered_after_the_caller_cancels()
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>()
            .SendAsync(new CancellingCommand(), probe.Caller.Token);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.Caller.IsCancellationRequested, Is.True);
            Assert.That(probe.Calls, Does.Contain("First:A(1)"));
            Assert.That(probe.TokensSeen, Is.Not.Empty);
            Assert.That(probe.TokensSeen, Has.All.Matches<CancellationToken>(t => !t.CanBeCanceled && !t.IsCancellationRequested));
        });
    }

    [Test]
    public async Task Registering_cqrs_twice_publishes_once()
    {
        using var services = Build(configure: s => s.AddCommandeerCqrs(typeof(EventBehaviorTests).Assembly));

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new RaiseOneCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.Calls, Is.EqualTo(new[] { "handler", "First:A(1)", "Second:A(1)" }));
        });
    }

    public enum FailMode
    {
        Conflict,
        Throw,
        RaiseNull,
    }

    /// <summary>What the handlers below share with the test.</summary>
    private sealed class Probe
    {
        public InvalidOperationException Thrown { get; } = new("projection broke");

        public CancellationTokenSource Caller { get; } = new();

        public bool FirstAThrows { get; set; }

        public bool FirstARaisesB { get; set; }

        public List<string> Calls { get; } = [];

        public List<(string Who, UnitOfWork Unit)> UnitsSeen { get; } = [];

        public List<CancellationToken> TokensSeen { get; } = [];
    }

    /// <summary>A scoped service the command handler and an event handler both take.</summary>
    private sealed class UnitOfWork;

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

    private sealed record A(int N) : IEvent;

    private sealed record B(int N) : IEvent;

    private sealed record RaiseOneCommand : ICommand<string>;

    private sealed record RaiseManyCommand : ICommand;

    private sealed record RaiseTwoCommand : ICommand;

    private sealed record FailingCommand(FailMode Mode) : ICommand;

    private sealed record SaveFailsCommand : ICommand;

    private sealed record RaisingQuery : IQuery<int>;

    private sealed record UnitOfWorkCommand : ICommand;

    private sealed record CancellingCommand : ICommand;

    private sealed class RaiseOneHandler(Probe probe, IEventCollector events) : ICommandHandler<RaiseOneCommand, string>
    {
        public Task<Result<string>> HandleAsync(RaiseOneCommand command, CancellationToken cancellationToken = default)
        {
            events.Raise(new A(1));
            probe.Calls.Add("handler");
            return Task.FromResult(Result.Success("ok"));
        }
    }

    private sealed class RaiseManyHandler(Probe probe, IEventCollector events) : ICommandHandler<RaiseManyCommand>
    {
        public Task<Result<Unit>> HandleAsync(RaiseManyCommand command, CancellationToken cancellationToken = default)
        {
            events.Raise(new A(1));
            events.Raise(new B(2));
            events.Raise(new A(3));
            probe.Calls.Add("handler");
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    private sealed class RaiseTwoHandler(Probe probe, IEventCollector events) : ICommandHandler<RaiseTwoCommand>
    {
        public Task<Result<Unit>> HandleAsync(RaiseTwoCommand command, CancellationToken cancellationToken = default)
        {
            events.Raise(new A(1));
            events.Raise(new B(2));
            probe.Calls.Add("handler");
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    private sealed class FailingHandler(Probe probe, IEventCollector events) : ICommandHandler<FailingCommand>
    {
        public Task<Result<Unit>> HandleAsync(FailingCommand command, CancellationToken cancellationToken = default)
        {
            events.Raise(new A(1));
            probe.Calls.Add("handler");
            switch (command.Mode)
            {
                case FailMode.Throw:
                    throw new InvalidOperationException("handler broke");
                case FailMode.RaiseNull:
                    events.Raise(null!);
                    break;
            }

            return Task.FromResult<Result<Unit>>(Error.Conflict("full"));
        }
    }

    private sealed class SaveFailsHandler(Probe probe, IEventCollector events) : ICommandHandler<SaveFailsCommand>
    {
        public Task<Result<Unit>> HandleAsync(SaveFailsCommand command, CancellationToken cancellationToken = default)
        {
            events.Raise(new A(1));
            probe.Calls.Add("handler");
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    /// <summary>Default order: an app's "save after the command" step whose save fails.</summary>
    private sealed class SaveFailsBehavior(Probe probe) : IPipelineBehavior<SaveFailsCommand, Unit>
    {
        public async Task<Result<Unit>> HandleAsync(
            SaveFailsCommand request, Func<Task<Result<Unit>>> next, CancellationToken cancellationToken)
        {
            await next();
            probe.Calls.Add("save");
            return Error.Conflict("save failed");
        }
    }

    private sealed class RaisingQueryHandler(Probe probe, IServiceProvider services) : IQueryHandler<RaisingQuery, int>
    {
        public Task<Result<int>> HandleAsync(RaisingQuery query, CancellationToken cancellationToken = default)
        {
            services.GetRequiredService<IEventCollector>().Raise(new A(1));
            probe.Calls.Add("query");
            return Task.FromResult(Result.Success(1));
        }
    }

    private sealed class UnitOfWorkHandler(Probe probe, IEventCollector events, UnitOfWork unit)
        : ICommandHandler<UnitOfWorkCommand>
    {
        public Task<Result<Unit>> HandleAsync(UnitOfWorkCommand command, CancellationToken cancellationToken = default)
        {
            probe.UnitsSeen.Add(("handler", unit));
            events.Raise(new A(1));
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    private sealed class CancellingHandler(Probe probe, IEventCollector events) : ICommandHandler<CancellingCommand>
    {
        public async Task<Result<Unit>> HandleAsync(CancellingCommand command, CancellationToken cancellationToken = default)
        {
            events.Raise(new A(1));
            await probe.Caller.CancelAsync();
            return Unit.Value;
        }
    }

    /// <summary>
    /// The first handler of <see cref="A"/>: records what it got, the scope's <see cref="UnitOfWork"/> and its token,
    /// and throws or raises <see cref="B"/> when the probe says so.
    /// </summary>
    private sealed class FirstAHandler(Probe probe, UnitOfWork unit, IEventCollector events) : IEventHandler<A>
    {
        public Task HandleAsync(A @event, CancellationToken cancellationToken = default)
        {
            probe.TokensSeen.Add(cancellationToken);
            if (probe.FirstAThrows)
                throw probe.Thrown;
            if (probe.FirstARaisesB)
                events.Raise(new B(2));
            probe.UnitsSeen.Add(("First", unit));
            probe.Calls.Add($"First:A({@event.N})");
            return Task.CompletedTask;
        }
    }

    private sealed class SecondAHandler(Probe probe) : IEventHandler<A>
    {
        public Task HandleAsync(A @event, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add($"Second:A({@event.N})");
            return Task.CompletedTask;
        }
    }

    private sealed class BHandler(Probe probe) : IEventHandler<B>
    {
        public Task HandleAsync(B @event, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add($"B({@event.N})");
            return Task.CompletedTask;
        }
    }
}
