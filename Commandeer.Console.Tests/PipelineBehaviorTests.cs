using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Cqrs;

namespace Commandeer.Console.Tests;

public sealed class PipelineBehaviorTests
{
    private TraceLog trace = null!;

    [SetUp]
    public void SetUp() => trace = new TraceLog();

    private ServiceProvider Build(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection()
            .AddSingleton(trace)
            .AddScoped<ScopeMarker>()
            .AddCommandeerCqrs(typeof(PipelineBehaviorTests).Assembly);
        configure(services);
        return services.BuildServiceProvider();
    }

    [Test]
    public async Task Behaviours_run_in_ascending_order_around_the_handler()
    {
        using var services = Build(s => s
            .AddCommandeerBehavior<B>()
            .AddCommandeerBehavior<A>()
            .AddCommandeerBehavior<C>());

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(1));

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(trace.Steps, Is.EqualTo(new[] { "A>", "B>", "C>", "handler", "<C", "<B", "<A" }));
    }

    [Test]
    public async Task Behaviour_sees_request_and_result()
    {
        using var services = Build(s => s.AddCommandeerBehavior<Replacer>());

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(5));

        var replacer = trace.Seen.OfType<(Ping Request, Result<int> Result)>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(replacer.Request, Is.EqualTo(new Ping(5)));
            Assert.That(replacer.Result.IsSuccess, Is.True);
            Assert.That(replacer.Result.Value, Is.EqualTo(5));
            Assert.That(result.Value, Is.EqualTo(500));
        });
    }

    [Test]
    public async Task Behaviour_that_skips_next_short_circuits()
    {
        using var services = Build(s => s
            .AddCommandeerBehavior<Forbidder>()
            .AddCommandeerBehavior<B>());

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(1));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsFailure, Is.True);
            Assert.That(result.Error.Code, Is.EqualTo(Error.Forbidden("no").Code));
            Assert.That(result.Error.Message, Is.EqualTo("no"));
            Assert.That(trace.Steps, Is.EqualTo(new[] { "forbid" }));
        });
    }

    [Test]
    public async Task Default_order_runs_inside_the_builtins_and_lower_outside()
    {
        using var services = Build(s => s
            .AddCommandeerBehavior<B>()
            .AddCommandeerBehavior<AtException>()
            .AddCommandeerBehavior<Outside>());

        await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(1));

        Assert.That(trace.Steps.Take(4), Is.EqualTo(new[] { "outside>", "exception>", "B>", "handler" }));
    }

    [Test]
    public async Task Unregistered_behaviour_in_a_scanned_assembly_does_not_run()
    {
        using var services = Build(_ => { });

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(1));

        Assert.Multiple(() =>
        {
            Assert.That(result.Value, Is.EqualTo(1));
            Assert.That(NeverRegistered.Calls, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task Open_generic_behaviour_wraps_every_request()
    {
        using var services = Build(s => s.AddCommandeerBehavior(typeof(TraceAll<,>)));
        var dispatcher = services.GetRequiredService<IDispatcher>();

        var query = await dispatcher.SendAsync(new Ping(1));
        var touch = await dispatcher.SendAsync(new Touch());
        var create = await dispatcher.SendAsync(new Create());
        var untyped = await dispatcher.SendAsync((object)new Ping(2));

        Assert.Multiple(() =>
        {
            Assert.That(new[] { query.IsSuccess, touch.IsSuccess, create.IsSuccess, untyped.IsSuccess }, Is.All.True);
            Assert.That(trace.Steps.Where(s => s.StartsWith("all ")),
                Is.EqualTo(new[] { "all Ping/Int32", "all Touch/Unit", "all Create/Int32", "all Ping/Int32" }));
        });
    }

    [Test]
    public async Task Behaviour_constrained_to_commands_skips_queries()
    {
        using var services = Build(s => s.AddCommandeerBehavior(typeof(CommandsOnly<,>)));
        var dispatcher = services.GetRequiredService<IDispatcher>();

        var touch = await dispatcher.SendAsync(new Touch());
        var query = await dispatcher.SendAsync(new Ping(1));

        Assert.Multiple(() =>
        {
            Assert.That(touch.IsSuccess && query.IsSuccess, Is.True);
            Assert.That(trace.Steps, Is.EqualTo(new[] { "commands Touch", "handler" }));
        });
    }

    [Test]
    public async Task Behaviour_is_resolved_in_the_request_scope()
    {
        using var services = Build(s => s.AddCommandeerBehavior<MarkerSpy>());
        var dispatcher = services.GetRequiredService<IQueryDispatcher>();

        var first = await dispatcher.QueryAsync(new Marked());
        var second = await dispatcher.QueryAsync(new Marked());

        var spies = trace.Seen.OfType<(MarkerSpy Spy, Guid Marker)>().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(spies, Has.Count.EqualTo(2));
            Assert.That(spies[0].Marker, Is.EqualTo(first.Value), "behaviour and handler share the scope");
            Assert.That(spies[1].Marker, Is.EqualTo(second.Value), "behaviour and handler share the scope");
            Assert.That(first.Value, Is.Not.EqualTo(second.Value), "each request gets a new scope");
            Assert.That(spies[0].Spy, Is.Not.SameAs(spies[1].Spy), "each request gets a new behaviour");
        });
    }

    [Test]
    public async Task Failed_validation_does_not_reach_behaviours()
    {
        using var services = Build(s => s.AddCommandeerBehavior<B>());

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(0));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsFailure, Is.True);
            Assert.That(result.Error.Code, Is.EqualTo(Error.Validation("x").Code));
            Assert.That(trace.Steps, Is.Empty);
        });
    }

    [Test]
    public async Task Exception_in_a_behaviour_is_handled_as_a_handlers()
    {
        using var throwing = Build(s => s.AddCommandeerBehavior<Thrower>());
        using var passing = Build(s => s.AddCommandeerBehavior<B>());
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var thrown = await throwing.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(1));
        var cancelledResult = await passing.GetRequiredService<IQueryDispatcher>().QueryAsync(new Ping(1), cancelled.Token);

        Assert.Multiple(() =>
        {
            Assert.That(thrown.IsFailure, Is.True);
            Assert.That(thrown.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(thrown.Error.Message, Does.Match(@"^An unexpected error occurred \(id [0-9a-f]{8}\)\.$"));
            Assert.That(cancelledResult.Error, Is.EqualTo(Error.Cancelled("Ping was cancelled.")));
        });
    }

    [Test]
    public void Type_that_is_not_a_behaviour_fails_at_registration()
    {
        var services = new ServiceCollection();

        var notAType = Assert.Throws<ArgumentException>(() => services.AddCommandeerBehavior(typeof(string)));
        var notABehaviour = Assert.Throws<ArgumentException>(() => services.AddCommandeerBehavior<NotABehaviour>());
        var oneParam = Assert.Throws<ArgumentException>(() => services.AddCommandeerBehavior(typeof(OneParam<>)));

        Assert.Multiple(() =>
        {
            Assert.That(notAType!.Message, Does.Contain("String").And.Contain("IPipelineBehavior<TRequest, TResponse>"));
            Assert.That(notABehaviour!.Message,
                Does.Contain(nameof(NotABehaviour)).And.Contain("IPipelineBehavior<TRequest, TResponse>"));
            Assert.That(oneParam!.Message,
                Does.Contain("OneParam").And.Contain("IPipelineBehavior<TRequest, TResponse>").And.Contain("two type parameters"));
            Assert.That(services, Is.Empty);
        });
    }

    [Test]
    public void AddCommandeerCqrs_replaces_an_app_dispatcher()
    {
        using var services = new ServiceCollection()
            .AddSingleton<IDispatcher, AppDispatcher>()
            .AddCommandeerCqrs()
            .BuildServiceProvider();

        var dispatcher = services.GetRequiredService<IDispatcher>();

        Assert.Multiple(() =>
        {
            Assert.That(dispatcher, Is.Not.InstanceOf<AppDispatcher>());
            Assert.That(dispatcher, Is.SameAs(services.GetRequiredService<ICommandDispatcher>()));
        });
    }

    private sealed class TraceLog
    {
        public List<string> Steps { get; } = [];

        public List<object> Seen { get; } = [];
    }

    private sealed class ScopeMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    private sealed record Ping(int Value) : IQuery<int>;

    private sealed record Touch : ICommand;

    private sealed record Create : ICommand<int>;

    private sealed record Marked : IQuery<Guid>;

    private sealed class PingHandler(TraceLog trace) : IQueryHandler<Ping, int>
    {
        public Task<Result<int>> HandleAsync(Ping query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            trace.Steps.Add("handler");
            return Task.FromResult(Result.Success(query.Value));
        }
    }

    private sealed class TouchHandler : ICommandHandler<Touch>
    {
        public Task<Result<Unit>> HandleAsync(Touch command, CancellationToken cancellationToken = default) =>
            Task.FromResult<Result<Unit>>(Unit.Value);
    }

    private sealed class CreateHandler : ICommandHandler<Create, int>
    {
        public Task<Result<int>> HandleAsync(Create command, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(7));
    }

    private sealed class MarkedHandler(ScopeMarker marker) : IQueryHandler<Marked, Guid>
    {
        public Task<Result<Guid>> HandleAsync(Marked query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(marker.Id));
    }

    private sealed class PositivePing : IValidator<Ping>
    {
        public Result Validate(Ping request) =>
            request.Value > 0 ? Result.Success() : Error.Validation("Value must be positive.");
    }

    private abstract class Tracing(TraceLog trace, string name) : IPipelineBehavior<Ping, int>
    {
        public virtual int Order => 0;

        public async Task<Result<int>> HandleAsync(Ping request, Func<Task<Result<int>>> next, CancellationToken cancellationToken)
        {
            trace.Steps.Add(name + ">");
            var result = await next();
            trace.Steps.Add("<" + name);
            return result;
        }
    }

    private sealed class A(TraceLog trace) : Tracing(trace, "A")
    {
        public override int Order => -10;
    }

    private sealed class B(TraceLog trace) : Tracing(trace, "B");

    private sealed class C(TraceLog trace) : Tracing(trace, "C");

    private sealed class AtException(TraceLog trace) : Tracing(trace, "exception")
    {
        public override int Order => BehaviorOrder.Exception;
    }

    private sealed class Outside(TraceLog trace) : Tracing(trace, "outside")
    {
        public override int Order => -500;
    }

    private sealed class Replacer(TraceLog trace) : IPipelineBehavior<Ping, int>
    {
        public async Task<Result<int>> HandleAsync(Ping request, Func<Task<Result<int>>> next, CancellationToken cancellationToken)
        {
            var result = await next();
            trace.Seen.Add((request, result));
            return Result.Success(result.Value * 100);
        }
    }

    private sealed class Forbidder(TraceLog trace) : IPipelineBehavior<Ping, int>
    {
        public int Order => -1;

        public Task<Result<int>> HandleAsync(Ping request, Func<Task<Result<int>>> next, CancellationToken cancellationToken)
        {
            trace.Steps.Add("forbid");
            return Task.FromResult(Result.Failure<int>(Error.Forbidden("no")));
        }
    }

    private sealed class Thrower : IPipelineBehavior<Ping, int>
    {
        public Task<Result<int>> HandleAsync(Ping request, Func<Task<Result<int>>> next, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class NeverRegistered : IPipelineBehavior<Ping, int>
    {
        public static int Calls;

        public NeverRegistered() => Interlocked.Increment(ref Calls);

        public Task<Result<int>> HandleAsync(Ping request, Func<Task<Result<int>>> next, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return next();
        }
    }

    private sealed class TraceAll<TRequest, TResponse>(TraceLog trace) : IPipelineBehavior<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        public Task<Result<TResponse>> HandleAsync(TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
        {
            trace.Steps.Add($"all {typeof(TRequest).Name}/{typeof(TResponse).Name}");
            return next();
        }
    }

    private sealed class CommandsOnly<TRequest, TResponse>(TraceLog trace) : IPipelineBehavior<TRequest, TResponse>
        where TRequest : ICommand, IRequest<TResponse>
    {
        public Task<Result<TResponse>> HandleAsync(TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
        {
            trace.Steps.Add($"commands {typeof(TRequest).Name}");
            return next();
        }
    }

    private sealed class MarkerSpy(ScopeMarker marker, TraceLog trace) : IPipelineBehavior<Marked, Guid>
    {
        public Task<Result<Guid>> HandleAsync(Marked request, Func<Task<Result<Guid>>> next, CancellationToken cancellationToken)
        {
            trace.Seen.Add((this, marker.Id));
            return next();
        }
    }

    private sealed class NotABehaviour;

    private sealed class OneParam<TRequest> : IPipelineBehavior<TRequest, Unit> where TRequest : IRequest<Unit>
    {
        public Task<Result<Unit>> HandleAsync(TRequest request, Func<Task<Result<Unit>>> next, CancellationToken cancellationToken) =>
            next();
    }

    private sealed class AppDispatcher : IDispatcher
    {
        public Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
