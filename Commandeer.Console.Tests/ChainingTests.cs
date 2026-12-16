using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Commandeer.Cqrs;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>
/// Chaining requests in code (C8, design 4.4): composing at the call site with
/// <see cref="ResultTaskExtensions.BindAsync"/>, and nested dispatch, where a request sent from inside a handler runs
/// in the caller's DI scope through every behaviour, has its events published with the outer command's, and is
/// refused past <see cref="CqrsOptions.MaxNestingDepth"/>.
/// </summary>
public sealed class ChainingTests
{
    private const string LoggingCategory = "Commandeer.Cqrs.LoggingBehavior";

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

    private ServiceProvider Build(
        Action<CqrsOptions>? options = null, Action<IServiceCollection>? configure = null, string tag = "A")
    {
        var services = new ServiceCollection()
            .AddSingleton(probe)
            .AddSingleton(new ContainerTag(tag))
            .AddScoped<UnitOfWork>()
            .AddScoped<Marker>()
            .AddSingleton<ILoggerFactory>(logs);
        if (options is null)
            services.AddCommandeerCqrs(typeof(ChainingTests).Assembly);
        else
            services.AddCommandeerCqrs(options, typeof(ChainingTests).Assembly);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static string Chain(params string[] names) => string.Join(" → ", names);

    [TestCase(true)]
    [TestCase(false)]
    public async Task Chain_at_the_call_site_stops_at_the_first_failure(bool exists)
    {
        using var services = Build();
        var commands = services.GetRequiredService<ICommandDispatcher>();
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var result = await commands.SendAsync(new CreateCommand(exists))
            .BindAsync(id => queries.QueryAsync(new ReadQuery(id)));

        if (exists)
            Assert.That(result.Value, Is.EqualTo("room 7"));
        else
            Assert.Multiple(() =>
            {
                Assert.That(result.Error, Is.EqualTo(Error.NotFound("no hotel")));
                Assert.That(probe.Calls, Does.Not.Contain("read"), "the query handler never ran");
            });
    }

    [Test]
    public async Task Nested_request_runs_in_the_callers_scope()
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new OuterCommand(OuterPlan.Scope));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.Units.Select(u => u.Who), Is.EqualTo(new[] { "outer", "inner query" }));
            Assert.That(probe.Units[1].Unit, Is.SameAs(probe.Units[0].Unit), "one UnitOfWork for both handlers");
            Assert.That(probe.Calls, Is.EqualTo(new[] { "inner query", "outer returns", "dispose A" }),
                "disposed once, after the outer request ended");
        });
    }

    [Test]
    public async Task Top_level_requests_get_their_own_scope()
    {
        using var services = Build();
        var commands = services.GetRequiredService<ICommandDispatcher>();

        await commands.SendAsync(new OuterCommand(OuterPlan.Scope));
        await commands.SendAsync(new OuterCommand(OuterPlan.Scope));
        await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new InnerQuery());

        var units = probe.Units.Select(u => u.Unit).Distinct().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(probe.Units, Has.Count.EqualTo(5));
            Assert.That(units, Has.Count.EqualTo(3), "each top-level request its own scope");
            Assert.That(probe.Calls.Count(c => c == "dispose A"), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task Behaviours_and_validators_run_for_the_nested_request()
    {
        using var services = Build(configure: s => s.AddCommandeerBehavior(typeof(RecordingBehavior<,>)));

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new OuterCommand(OuterPlan.Validate));

        var lines = logs.Entries.Where(e => e.Category == LoggingCategory).Select(e => e.Message).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(probe.Behaviour, Is.EqualTo(new[] { nameof(OuterCommand), nameof(InnerCommand) }));
            Assert.That(probe.Calls, Does.Not.Contain("inner"), "the nested handler never ran");
            Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
            Assert.That(result.Error.Details.Select(d => d.Message), Is.EqualTo(new[] { "name is required." }));
            Assert.That(lines, Has.Count.EqualTo(2));
        });
        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Does.StartWith("InnerCommand ended with Validation in "));
            Assert.That(lines[1], Does.StartWith("OuterCommand ended with Validation in "));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Nested_command_events_wait_for_the_outer_command(bool succeed)
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>()
            .SendAsync(new OuterCommand(OuterPlan.Events, succeed));

        Assert.That(result.IsSuccess, Is.EqualTo(succeed));
        Assert.That(probe.Calls, Is.EqualTo(succeed
            ? new[] { "inner", "outer returns", "A", "B", "C", "dispose A" }
            : new[] { "inner", "outer returns", "dispose A" }));
    }

    [TestCase(FailMode.Result)]
    [TestCase(FailMode.Throw)]
    public async Task Events_of_a_failed_nested_command_are_dropped(FailMode mode)
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>()
            .SendAsync(new OuterCommand(OuterPlan.FailingInner, Fail: mode));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(probe.InnerResults.Single().IsFailure, Is.True);
            Assert.That(probe.Calls, Is.EqualTo(new[] { "inner", "outer returns", "A", "C", "dispose A" }));
        });
    }

    [Test]
    public async Task Runaway_recursion_ends_in_an_Unexpected_failure_naming_the_chain()
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new RecurseCommand(0));

        var chain = Chain(Enumerable.Repeat(nameof(RecurseCommand), 18).ToArray());
        Assert.Multiple(() =>
        {
            Assert.That(probe.Calls.Count(c => c.StartsWith("recurse ")), Is.EqualTo(17));
            Assert.That(result.Error,
                Is.EqualTo(Error.Unexpected($"RecurseCommand is nested more than 16 requests deep ({chain}).")));
        });
    }

    [Test]
    public async Task MaxNestingDepth_is_honoured_and_checked_at_registration()
    {
        using (var depthTwo = Build(o => o.MaxNestingDepth = 2))
        {
            var result = await depthTwo.GetRequiredService<ICommandDispatcher>().SendAsync(new ACommand());

            Assert.Multiple(() =>
            {
                Assert.That(probe.Calls, Is.EqualTo(new[] { "ACommand", "BCommand", "CCommand" }));
                Assert.That(result.Error, Is.EqualTo(Error.Unexpected(
                    "DCommand is nested more than 2 requests deep (ACommand → BCommand → CCommand → DCommand).")));
            });
        }

        probe.Calls.Clear();
        using (var depthZero = Build(o => o.MaxNestingDepth = 0))
        {
            var result = await depthZero.GetRequiredService<ICommandDispatcher>().SendAsync(new ACommand());

            Assert.Multiple(() =>
            {
                Assert.That(probe.Calls, Is.EqualTo(new[] { "ACommand" }));
                Assert.That(result.Error, Is.EqualTo(Error.Unexpected(
                    "BCommand is nested more than 0 requests deep (ACommand → BCommand).")));
            });
        }

        Assert.That(
            () => new ServiceCollection().AddCommandeerCqrs(o => o.MaxNestingDepth = -1, typeof(ChainingTests).Assembly),
            Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public async Task Command_sent_from_an_event_handler_publishes_its_own_events()
    {
        using var services = Build();
        var commands = services.GetRequiredService<ICommandDispatcher>();

        var started = await commands.SendAsync(new StartCommand());

        Assert.Multiple(() =>
        {
            Assert.That(started.IsSuccess, Is.True);
            Assert.That(probe.Calls, Is.EqualTo(new[] { "start", "react", "R", "react returned", "dispose A" }));
            Assert.That(probe.Units.Select(u => u.Who), Is.EqualTo(new[] { "start", "started handler", "react" }));
            Assert.That(probe.Units.Select(u => u.Unit).Distinct().Count(), Is.EqualTo(1), "one shared UnitOfWork");
            Assert.That(probe.InnerResults.Single().IsSuccess, Is.True);
        });

        probe.Calls.Clear();
        var looped = await commands.SendAsync(new LoopCommand());

        var chain = Chain(Enumerable.Repeat(nameof(LoopCommand), 18).ToArray());
        Assert.Multiple(() =>
        {
            Assert.That(looped.IsSuccess, Is.True, "the first command still succeeds");
            Assert.That(probe.Calls.Count(c => c == "loop"), Is.EqualTo(17));
            Assert.That(probe.LoopResults, Has.Count.EqualTo(17));
            Assert.That(probe.LoopResults[0].Error,
                Is.EqualTo(Error.Unexpected($"LoopCommand is nested more than 16 requests deep ({chain}).")),
                "the innermost event handler got the failure");
            Assert.That(probe.LoopResults.Skip(1), Has.All.Matches<Result>(r => r.IsSuccess));
        });
    }

    [Test]
    public async Task Request_outside_the_callers_flow_or_container_gets_its_own_scope()
    {
        // depth 0: any request counted in the caller's chain would be refused
        using var first = Build(o => o.MaxNestingDepth = 0);
        using var second = Build(o => o.MaxNestingDepth = 0, tag: "B");
        probe.OtherContainer = second.GetRequiredService<ICommandDispatcher>();
        var commands = first.GetRequiredService<ICommandDispatcher>();

        var background = await commands.SendAsync(new BackgroundCommand());
        probe.OuterEnded.SetResult();
        var late = await probe.Background!;
        var cross = await commands.SendAsync(new CrossCommand());

        var outer = probe.Units.Single(u => u.Who == "background").Unit;
        var lateUnit = probe.Units.Single(u => u.Who == "late").Unit;
        var crossOuter = probe.Units.Single(u => u.Who == "cross").Unit;
        var crossInner = probe.Units.Single(u => u.Who == "cross inner").Unit;
        Assert.Multiple(() =>
        {
            Assert.That(background.IsSuccess, Is.True);
            Assert.That(late.IsSuccess, Is.True, "a top-level request, not refused as nested");
            Assert.That(lateUnit, Is.Not.SameAs(outer));
            Assert.That(probe.DisposedWhenSeen, Is.EqualTo(new[] { false, false, false, false }),
                "no handler got a disposed UnitOfWork");
            Assert.That(cross.IsSuccess, Is.True);
            Assert.That(probe.InnerResults.Single().IsSuccess, Is.True, "a top-level request of the second container");
            Assert.That(crossInner, Is.Not.SameAs(crossOuter));
            Assert.That(crossOuter.Tag, Is.EqualTo("A"));
            Assert.That(crossInner.Tag, Is.EqualTo("B"));
        });
    }

    [Test]
    public async Task Failed_configure_leaves_the_options_unchanged()
    {
        var services = new ServiceCollection()
            .AddSingleton(probe)
            .AddSingleton(new ContainerTag("A"))
            .AddScoped<UnitOfWork>()
            .AddCommandeerCqrs(o => o.MaxNestingDepth = 2, typeof(ChainingTests).Assembly);

        Assert.That(
            () => services.AddCommandeerCqrs(o => o.MaxNestingDepth = -1, typeof(ChainingTests).Assembly),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        using var provider = services.BuildServiceProvider();
        var result = await provider.GetRequiredService<ICommandDispatcher>().SendAsync(new ACommand());

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<CqrsOptions>().MaxNestingDepth, Is.EqualTo(2));
            Assert.That(result.Error, Is.EqualTo(Error.Unexpected(
                "DCommand is nested more than 2 requests deep (ACommand → BCommand → CCommand → DCommand).")));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Dispatcher_refuses_a_negative_depth(bool changedAfterRegistration)
    {
        var services = new ServiceCollection();
        if (changedAfterRegistration)
        {
            services.AddCommandeerCqrs(typeof(ChainingTests).Assembly);
            ((CqrsOptions)services.Single(d => d.ServiceType == typeof(CqrsOptions)).ImplementationInstance!)
                .MaxNestingDepth = -1;
        }
        else
        {
            services.AddSingleton(new CqrsOptions { MaxNestingDepth = -1 });
            services.AddCommandeerCqrs(typeof(ChainingTests).Assembly);
        }

        using var provider = services.BuildServiceProvider();

        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => provider.GetRequiredService<IDispatcher>());
        Assert.Multiple(() =>
        {
            Assert.That(thrown!.ParamName, Is.EqualTo("options"));
            Assert.That(thrown.ActualValue, Is.EqualTo(-1));
            Assert.That(thrown.Message, Does.StartWith("CqrsOptions.MaxNestingDepth must be 0 or more."));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Options_registered_by_factory_or_type_are_refused(bool byFactory)
    {
        const string message = "CqrsOptions is registered by the app with a factory or a type, so AddCommandeerCqrs " +
            "cannot set it; register an instance, or set the options with AddCommandeerCqrs(o => ...).";
        var services = new ServiceCollection();
        if (byFactory)
            services.AddSingleton(_ => new CqrsOptions());
        else
            services.AddSingleton<CqrsOptions>();

        Assert.Multiple(() =>
        {
            Assert.That(() => services.AddCommandeerCqrs(typeof(ChainingTests).Assembly),
                Throws.InvalidOperationException.With.Message.EqualTo(message));
            Assert.That(() => services.AddCommandeerCqrs(o => o.MaxNestingDepth = 2, typeof(ChainingTests).Assembly),
                Throws.InvalidOperationException.With.Message.EqualTo(message));
            Assert.That(services.Count(d => d.ServiceType == typeof(CqrsOptions)), Is.EqualTo(1));
        });
    }

    [Test]
    public void CqrsOptions_exposes_only_MaxNestingDepth()
    {
        var members = typeof(CqrsOptions)
            .GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => m is System.Reflection.FieldInfo or System.Reflection.PropertyInfo)
            .Select(m => m.Name)
            .ToArray();

        Assert.That(members, Is.EqualTo(new[] { nameof(CqrsOptions.MaxNestingDepth) }));
    }

    [Test]
    public async Task Captured_flow_does_not_keep_the_scope_alive()
    {
        using var services = Build(o => o.MaxNestingDepth = 0);
        var commands = services.GetRequiredService<ICommandDispatcher>();

        var marker = await CaptureAsync(commands);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var collected = !marker.IsAlive;

        Task<Result<Unit>>? late = null;
        ExecutionContext.Run(probe.Captured!, _ => late = commands.SendAsync(new LateCommand()), null);
        var result = await late!;

        Assert.Multiple(() =>
        {
            Assert.That(collected, Is.True, "the captured context no longer reaches the scope's provider");
            Assert.That(result.IsSuccess, Is.True, "a top-level request, not refused as nested");
            Assert.That(probe.Units.Single(u => u.Who == "late").Unit,
                Is.Not.SameAs(probe.Units.Single(u => u.Who == "capture").Unit), "a new scope");
            Assert.That(probe.DisposedWhenSeen, Is.EqualTo(new[] { false, false }));
        });
    }

    /// <summary>Sends <see cref="CaptureCommand"/> and returns its scoped marker by weak reference only.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private async Task<WeakReference> CaptureAsync(ICommandDispatcher commands)
    {
        var result = await commands.SendAsync(new CaptureCommand());
        Assert.That(result.IsSuccess, Is.True);
        return probe.Marker!;
    }

    public enum FailMode
    {
        None,
        Result,
        Throw,
    }

    private enum OuterPlan
    {
        Scope,
        Validate,
        Events,
        FailingInner,
    }

    /// <summary>What the handlers below share with the test.</summary>
    private sealed class Probe
    {
        public List<string> Calls { get; } = [];

        public List<(string Who, UnitOfWork Unit)> Units { get; } = [];

        public List<bool> DisposedWhenSeen { get; } = [];

        public List<string> Behaviour { get; } = [];

        public List<Result> InnerResults { get; } = [];

        public List<Result> LoopResults { get; } = [];

        public TaskCompletionSource OuterEnded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Result<Unit>>? Background { get; set; }

        public ICommandDispatcher? OtherContainer { get; set; }

        public ExecutionContext? Captured { get; set; }

        public WeakReference? Marker { get; set; }

        public void Saw(string who, UnitOfWork unit)
        {
            Units.Add((who, unit));
            DisposedWhenSeen.Add(unit.Disposed);
        }
    }

    /// <summary>Names the container a <see cref="UnitOfWork"/> came from.</summary>
    private sealed record ContainerTag(string Name);

    /// <summary>A scoped service, as a <c>DbContext</c> would be, that records its disposal.</summary>
    private sealed class UnitOfWork(Probe probe, ContainerTag tag) : IDisposable
    {
        public string Tag => tag.Name;

        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            probe.Calls.Add($"dispose {Tag}");
        }
    }

    private sealed record LogEntry(string Category, string Message);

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
            lock (entries)
                entries.Add(new LogEntry(category, formatter(state, exception)));
        }
    }

    /// <summary>
    /// An app behaviour that records every request it wraps; outside every built-in, so it also sees a request that
    /// validation refuses.
    /// </summary>
    private sealed class RecordingBehavior<TRequest, TResponse>(Probe probe) : IPipelineBehavior<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        public int Order => -500;

        public Task<Result<TResponse>> HandleAsync(
            TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
        {
            probe.Behaviour.Add(typeof(TRequest).Name);
            return next();
        }
    }

    private sealed record A : IEvent;

    private sealed record B : IEvent;

    private sealed record C : IEvent;

    private sealed record Started : IEvent;

    private sealed record R : IEvent;

    private sealed record Loop : IEvent;

    private sealed record CreateCommand(bool Exists) : ICommand<int>;

    private sealed record ReadQuery(int Id) : IQuery<string>;

    private sealed record OuterCommand(OuterPlan Plan, bool Succeed = true, FailMode Fail = FailMode.None) : ICommand;

    private sealed record InnerCommand(string Name, FailMode Fail = FailMode.None) : ICommand;

    private sealed record InnerQuery : IQuery<int>;

    private sealed record RecurseCommand(int N) : ICommand;

    private sealed record ACommand : ICommand;

    private sealed record BCommand : ICommand;

    private sealed record CCommand : ICommand;

    private sealed record DCommand : ICommand;

    private sealed record StartCommand : ICommand;

    private sealed record ReactCommand : ICommand;

    private sealed record LoopCommand : ICommand;

    private sealed record BackgroundCommand : ICommand;

    private sealed record LateCommand : ICommand;

    private sealed record CrossCommand : ICommand;

    private sealed record CrossInnerCommand : ICommand;

    private sealed record CaptureCommand : ICommand;

    private sealed class CreateHandler : ICommandHandler<CreateCommand, int>
    {
        public Task<Result<int>> HandleAsync(CreateCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult<Result<int>>(command.Exists ? 7 : Error.NotFound("no hotel"));
    }

    private sealed class ReadHandler(Probe probe) : IQueryHandler<ReadQuery, string>
    {
        public Task<Result<string>> HandleAsync(ReadQuery query, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add("read");
            return Task.FromResult(Result.Success($"room {query.Id}"));
        }
    }

    private sealed class InnerCommandValidator : AbstractValidator<InnerCommand>
    {
        public InnerCommandValidator() => RuleFor(c => c.Name).NotEmpty().WithMessage("name is required.");
    }

    private sealed class OuterHandler(
        Probe probe, ICommandDispatcher commands, IQueryDispatcher queries, IEventCollector events, UnitOfWork unit)
        : ICommandHandler<OuterCommand>
    {
        public async Task<Result<Unit>> HandleAsync(OuterCommand command, CancellationToken cancellationToken = default)
        {
            Result<Unit> result = Unit.Value;
            switch (command.Plan)
            {
                case OuterPlan.Scope:
                    probe.Saw("outer", unit);
                    await queries.QueryAsync(new InnerQuery(), cancellationToken);
                    break;
                case OuterPlan.Validate:
                    result = await commands.SendAsync(new InnerCommand(""), cancellationToken);
                    break;
                case OuterPlan.Events:
                    events.Raise(new A());
                    await commands.SendAsync(new InnerCommand("ok"), cancellationToken);
                    events.Raise(new C());
                    if (!command.Succeed)
                        result = Error.Conflict("full");
                    break;
                case OuterPlan.FailingInner:
                    events.Raise(new A());
                    probe.InnerResults.Add(await commands.SendAsync(new InnerCommand("ok", command.Fail), cancellationToken));
                    events.Raise(new C());
                    break;
            }

            probe.Calls.Add("outer returns");
            return result;
        }
    }

    private sealed class InnerCommandHandler(Probe probe, IEventCollector events) : ICommandHandler<InnerCommand>
    {
        public Task<Result<Unit>> HandleAsync(InnerCommand command, CancellationToken cancellationToken = default)
        {
            events.Raise(new B());
            probe.Calls.Add("inner");
            return command.Fail switch
            {
                FailMode.Throw => throw new InvalidOperationException("inner broke"),
                FailMode.Result => Task.FromResult<Result<Unit>>(Error.Conflict("inner failed")),
                _ => Task.FromResult<Result<Unit>>(Unit.Value),
            };
        }
    }

    private sealed class InnerQueryHandler(Probe probe, UnitOfWork unit) : IQueryHandler<InnerQuery, int>
    {
        public Task<Result<int>> HandleAsync(InnerQuery query, CancellationToken cancellationToken = default)
        {
            probe.Saw("inner query", unit);
            probe.Calls.Add("inner query");
            return Task.FromResult(Result.Success(1));
        }
    }

    private sealed class RecurseHandler(Probe probe, ICommandDispatcher commands) : ICommandHandler<RecurseCommand>
    {
        public Task<Result<Unit>> HandleAsync(RecurseCommand command, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add($"recurse {command.N}");
            return commands.SendAsync(new RecurseCommand(command.N + 1), cancellationToken);
        }
    }

    private sealed class AHandler(Probe probe, ICommandDispatcher commands) : ICommandHandler<ACommand>
    {
        public Task<Result<Unit>> HandleAsync(ACommand command, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add(nameof(ACommand));
            return commands.SendAsync(new BCommand(), cancellationToken);
        }
    }

    private sealed class BHandler(Probe probe, ICommandDispatcher commands) : ICommandHandler<BCommand>
    {
        public Task<Result<Unit>> HandleAsync(BCommand command, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add(nameof(BCommand));
            return commands.SendAsync(new CCommand(), cancellationToken);
        }
    }

    private sealed class CHandler(Probe probe, ICommandDispatcher commands) : ICommandHandler<CCommand>
    {
        public Task<Result<Unit>> HandleAsync(CCommand command, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add(nameof(CCommand));
            return commands.SendAsync(new DCommand(), cancellationToken);
        }
    }

    private sealed class DHandler(Probe probe) : ICommandHandler<DCommand>
    {
        public Task<Result<Unit>> HandleAsync(DCommand command, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add(nameof(DCommand));
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    private sealed class StartHandler(Probe probe, IEventCollector events, UnitOfWork unit) : ICommandHandler<StartCommand>
    {
        public Task<Result<Unit>> HandleAsync(StartCommand command, CancellationToken cancellationToken = default)
        {
            probe.Saw("start", unit);
            probe.Calls.Add("start");
            events.Raise(new Started());
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    /// <summary>Reacts to <see cref="Started"/> by sending another command.</summary>
    private sealed class StartedHandler(Probe probe, ICommandDispatcher commands, UnitOfWork unit) : IEventHandler<Started>
    {
        public async Task HandleAsync(Started @event, CancellationToken cancellationToken = default)
        {
            probe.Saw("started handler", unit);
            probe.InnerResults.Add(await commands.SendAsync(new ReactCommand(), cancellationToken));
            probe.Calls.Add("react returned");
        }
    }

    private sealed class ReactHandler(Probe probe, IEventCollector events, UnitOfWork unit) : ICommandHandler<ReactCommand>
    {
        public Task<Result<Unit>> HandleAsync(ReactCommand command, CancellationToken cancellationToken = default)
        {
            probe.Saw("react", unit);
            probe.Calls.Add("react");
            events.Raise(new R());
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    private sealed class LoopHandler(Probe probe, IEventCollector events) : ICommandHandler<LoopCommand>
    {
        public Task<Result<Unit>> HandleAsync(LoopCommand command, CancellationToken cancellationToken = default)
        {
            probe.Calls.Add("loop");
            events.Raise(new Loop());
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    /// <summary>Sends the command that raised <see cref="Loop"/> again: a loop only the depth limit ends.</summary>
    private sealed class LoopEventHandler(Probe probe, ICommandDispatcher commands) : IEventHandler<Loop>
    {
        public async Task HandleAsync(Loop @event, CancellationToken cancellationToken = default) =>
            probe.LoopResults.Add(await commands.SendAsync(new LoopCommand(), cancellationToken));
    }

    /// <summary>Records the events of rows 8, 9 and 12 in publishing order.</summary>
    private sealed class EventRecorder(Probe probe)
        : IEventHandler<A>, IEventHandler<B>, IEventHandler<C>, IEventHandler<R>
    {
        public Task HandleAsync(A @event, CancellationToken cancellationToken = default) => Record("A");

        public Task HandleAsync(B @event, CancellationToken cancellationToken = default) => Record("B");

        public Task HandleAsync(C @event, CancellationToken cancellationToken = default) => Record("C");

        public Task HandleAsync(R @event, CancellationToken cancellationToken = default) => Record("R");

        private Task Record(string name)
        {
            probe.Calls.Add(name);
            return Task.CompletedTask;
        }
    }

    /// <summary>Starts a send on a background task that waits until the test says this request has ended.</summary>
    private sealed class BackgroundHandler(Probe probe, ICommandDispatcher commands, UnitOfWork unit)
        : ICommandHandler<BackgroundCommand>
    {
        public Task<Result<Unit>> HandleAsync(BackgroundCommand command, CancellationToken cancellationToken = default)
        {
            probe.Saw("background", unit);
            probe.Background = Task.Run(async () =>
            {
                await probe.OuterEnded.Task;
                return await commands.SendAsync(new LateCommand());
            });
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    private sealed class LateHandler(Probe probe, UnitOfWork unit) : ICommandHandler<LateCommand>
    {
        public Task<Result<Unit>> HandleAsync(LateCommand command, CancellationToken cancellationToken = default)
        {
            probe.Saw("late", unit);
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    /// <summary>Calls the dispatcher of a second container from inside a request of the first.</summary>
    private sealed class CrossHandler(Probe probe, UnitOfWork unit) : ICommandHandler<CrossCommand>
    {
        public async Task<Result<Unit>> HandleAsync(CrossCommand command, CancellationToken cancellationToken = default)
        {
            probe.Saw("cross", unit);
            probe.InnerResults.Add(await probe.OtherContainer!.SendAsync(new CrossInnerCommand(), cancellationToken));
            return Unit.Value;
        }
    }

    private sealed class CrossInnerHandler(Probe probe, UnitOfWork unit) : ICommandHandler<CrossInnerCommand>
    {
        public Task<Result<Unit>> HandleAsync(CrossInnerCommand command, CancellationToken cancellationToken = default)
        {
            probe.Saw("cross inner", unit);
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }

    /// <summary>A scoped service that nothing but the request's scope holds.</summary>
    private sealed class Marker;

    /// <summary>Captures the request's <see cref="ExecutionContext"/>, as a timer or a background loop would.</summary>
    private sealed class CaptureHandler(Probe probe, UnitOfWork unit, Marker marker) : ICommandHandler<CaptureCommand>
    {
        public Task<Result<Unit>> HandleAsync(CaptureCommand command, CancellationToken cancellationToken = default)
        {
            probe.Saw("capture", unit);
            probe.Marker = new WeakReference(marker);
            probe.Captured = ExecutionContext.Capture();
            return Task.FromResult<Result<Unit>>(Unit.Value);
        }
    }
}
