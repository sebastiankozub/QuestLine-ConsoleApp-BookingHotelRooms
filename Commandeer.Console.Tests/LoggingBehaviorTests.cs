using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Commandeer.Cqrs;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>
/// The built-in logging behaviour (C5, design D37): with an <see cref="ILoggerFactory"/>, each request gives one line
/// "&lt;Request&gt; ended with &lt;Outcome&gt; in &lt;n&gt; ms." at Information on success, Warning for an expected
/// failure and Error for <see cref="Error.UnexpectedCode"/>, and never a field of the request.
/// </summary>
public sealed class LoggingBehaviorTests
{
    private const string Category = "Commandeer.Cqrs.LoggingBehavior";

    private const string ExceptionCategory = "Commandeer.Cqrs.ExceptionBehavior";

    private const string GuestSecret = "guest-secret-7f3";

    private const int PinSecret = 4711;

    private static readonly Regex IdMessage = new(@"^An unexpected error occurred \(id [0-9a-f]{8}\)\.$");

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
            .AddCommandeerCqrs(typeof(LoggingBehaviorTests).Assembly);
        if (logging)
            services.AddSingleton<ILoggerFactory>(logs);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>The entries of the logging behaviour's own category.</summary>
    private List<LogEntry> Lines => logs.Entries.Where(e => e.Category == Category).ToList();

    private static object? ValueOf(IEnumerable<KeyValuePair<string, object?>> pairs, string key) =>
        pairs.FirstOrDefault(p => p.Key == key).Value;

    [Test]
    public async Task Success_is_one_information_line()
    {
        using var services = Build();

        await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new OkQuery());
        await services.GetRequiredService<ICommandDispatcher>().SendAsync(new OkCommand());
        await services.GetRequiredService<ICommandDispatcher>().SendAsync(new OkValueCommand());
        await services.GetRequiredService<IDispatcher>().SendAsync((object)new OkQuery());

        var lines = Lines;
        Assert.That(lines, Has.Count.EqualTo(4));
        var names = new[] { nameof(OkQuery), nameof(OkCommand), nameof(OkValueCommand), nameof(OkQuery) };
        Assert.Multiple(() =>
        {
            for (var i = 0; i < names.Length; i++)
            {
                var line = lines[i];
                Assert.That(line.Level, Is.EqualTo(LogLevel.Information));
                Assert.That(line.Message, Does.Match($@"^{names[i]} ended with Succeeded in \d+ ms\.$"));
                Assert.That(ValueOf(line.State, "RequestName"), Is.EqualTo(names[i]));
                Assert.That(ValueOf(line.State, "Outcome"), Is.EqualTo("Succeeded"));
                Assert.That(ValueOf(line.State, "DurationMs"), Is.TypeOf<long>().And.GreaterThanOrEqualTo(0L));
            }
        });
    }

    [TestCase(Error.ValidationCode)]
    [TestCase(Error.NotFoundCode)]
    [TestCase(Error.ConflictCode)]
    [TestCase(Error.ForbiddenCode)]
    [TestCase(Error.ParseCode)]
    [TestCase(Error.CancelledCode)]
    [TestCase("PaymentDeclined")]
    public async Task Expected_failure_is_one_warning_line(string code)
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new FailingQuery(code));

        Assert.That(result.Error.Code, Is.EqualTo(code));
        var line = Lines.Single();
        Assert.Multiple(() =>
        {
            Assert.That(line.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(ValueOf(line.State, "Outcome"), Is.EqualTo(code));
            Assert.That(line.Message, Does.Not.Contain("detail-message"));
            Assert.That(line.Message, Does.Match($@"^{nameof(FailingQuery)} ended with {code} in \d+ ms\.$"));
        });
    }

    [Test]
    public async Task Failed_validation_is_logged_as_a_warning()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new CheckedQuery(0));

        var line = Lines.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
            Assert.That(probe.Handled, Is.Empty, "the handler was not called");
            Assert.That(line.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(ValueOf(line.State, "Outcome"), Is.EqualTo(Error.ValidationCode));
        });
    }

    [Test]
    public async Task Unexpected_result_is_an_error_line()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();

        await queries.QueryAsync(new UnexpectedQuery());
        await queries.QueryAsync(new UnhandledQuery());

        var lines = Lines;
        Assert.That(lines, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            foreach (var line in lines)
            {
                Assert.That(line.Level, Is.EqualTo(LogLevel.Error));
                Assert.That(ValueOf(line.State, "Outcome"), Is.EqualTo(Error.UnexpectedCode));
                Assert.That(line.Exception, Is.Null);
            }
            Assert.That(ValueOf(lines[0].State, "RequestName"), Is.EqualTo(nameof(UnexpectedQuery)));
            Assert.That(ValueOf(lines[1].State, "RequestName"), Is.EqualTo(nameof(UnhandledQuery)));
        });
    }

    [Test]
    public async Task Fault_is_an_error_line_and_the_exception_stays_with_the_exception_behaviour()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new FaultQuery());

        var line = Lines.Single();
        var exceptionEntry = logs.Entries.Single(e => e.Category == ExceptionCategory);
        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(result.Error.Message, Does.Match(IdMessage));
            Assert.That(line.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(ValueOf(line.State, "Outcome"), Is.EqualTo(Error.UnexpectedCode));
            Assert.That(line.Exception, Is.Null);
            Assert.That(line.Message, Does.Not.Contain("secret detail"));
            Assert.That(exceptionEntry.Exception, Is.SameAs(probe.Thrown));
        });
    }

    [Test]
    public async Task Only_the_callers_cancellation_is_a_cancelled_warning()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();
        using var caller = new CancellationTokenSource();

        var pending = queries.QueryAsync(new WaitingQuery(), caller.Token);
        await probe.Started.Task;
        await caller.CancelAsync();
        var cancelled = await pending;
        var timeout = await queries.QueryAsync(new TimeoutQuery());

        var lines = Lines;
        Assert.That(lines, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(cancelled.Error.Code, Is.EqualTo(Error.CancelledCode));
            Assert.That(lines[0].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(ValueOf(lines[0].State, "Outcome"), Is.EqualTo(Error.CancelledCode));
            Assert.That(ValueOf(lines[0].State, "RequestName"), Is.EqualTo(nameof(WaitingQuery)));
            Assert.That(timeout.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(lines[1].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(ValueOf(lines[1].State, "Outcome"), Is.EqualTo(Error.UnexpectedCode));
            Assert.That(ValueOf(lines[1].State, "RequestName"), Is.EqualTo(nameof(TimeoutQuery)));
        });
    }

    [Test]
    public async Task Line_carries_the_duration_inside_a_scope()
    {
        using var services = Build();

        await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new SlowQuery());

        var line = Lines.Single();
        var names = new[] { "RequestName", "Outcome", "DurationMs" };
        Assert.Multiple(() =>
        {
            Assert.That(ValueOf(line.State, "DurationMs"), Is.TypeOf<long>().And.GreaterThanOrEqualTo(40L));
            Assert.That(line.Scopes, Has.Some.Matches<IReadOnlyList<KeyValuePair<string, object?>>>(
                scope => names.All(n => scope.Any(p => p.Key == n) && Equals(ValueOf(scope, n), ValueOf(line.State, n)))),
                "a scope holds the line's request name, outcome and duration");
        });
    }

    [Test]
    public async Task No_request_field_appears_in_a_log_entry()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var valid = await queries.QueryAsync(new SecretQuery(GuestSecret, PinSecret));
        var invalid = await queries.QueryAsync(new RejectedSecretQuery(GuestSecret, PinSecret));

        Assert.Multiple(() =>
        {
            Assert.That(valid.IsSuccess, Is.True);
            Assert.That(invalid.Error.Message, Does.Contain(GuestSecret), "the validator quotes the value");
            Assert.That(Lines, Has.Count.EqualTo(2));
        });
        var texts = logs.Entries.SelectMany(e => new[] { e.Message }
            .Concat(e.State.Select(p => p.Value?.ToString() ?? ""))
            .Concat(e.Scopes.SelectMany(s => s.Select(p => p.Value?.ToString() ?? ""))));
        Assert.That(texts, Has.None.Contains(GuestSecret).And.None.Contains(PinSecret.ToString()));
    }

    [Test]
    public async Task Without_logging_requests_run_as_before()
    {
        using var services = Build(logging: false);
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var ok = await queries.QueryAsync(new OkQuery());
        var notFound = await queries.QueryAsync(new FailingQuery(Error.NotFoundCode));
        var fault = await queries.QueryAsync(new FaultQuery());

        Assert.Multiple(() =>
        {
            Assert.That(ok.Value, Is.EqualTo(1));
            Assert.That(notFound.Error.Code, Is.EqualTo(Error.NotFoundCode));
            Assert.That(fault.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(fault.Error.Message, Does.Match(IdMessage));
            Assert.That(logs.Entries, Is.Empty);
        });
    }

    [Test]
    public async Task Registered_once_and_outside_the_apps_behaviours()
    {
        using var services = Build(configure: s => s
            .AddCommandeerCqrs(typeof(LoggingBehaviorTests).Assembly)
            .AddCommandeerBehavior<ForbiddingBehavior>());

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new GuardedQuery());

        var line = Lines.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.ForbiddenCode));
            Assert.That(line.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(ValueOf(line.State, "Outcome"), Is.EqualTo(Error.ForbiddenCode));
        });
    }

    /// <summary>What the handlers below share with the test.</summary>
    private sealed class Probe
    {
        public InvalidOperationException Thrown { get; } = new("secret detail");

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Handled { get; } = [];
    }

    private sealed record LogEntry(
        string Category,
        LogLevel Level,
        string Message,
        IReadOnlyList<KeyValuePair<string, object?>> State,
        Exception? Exception,
        IReadOnlyList<IReadOnlyList<KeyValuePair<string, object?>>> Scopes);

    /// <summary>
    /// Records every entry of every logger it creates, with the state of each scope open when it was written;
    /// Logging Abstractions only.
    /// </summary>
    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public List<LogEntry> Entries { get; } = [];

        public List<IReadOnlyList<KeyValuePair<string, object?>>> OpenScopes { get; } = [];

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class RecordingLogger(RecordingLoggerFactory factory, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            var pairs = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToList()
                ?? [new KeyValuePair<string, object?>("", state)];
            lock (factory)
                factory.OpenScopes.Add(pairs);
            return new Scope(factory, pairs);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var pairs = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
            lock (factory)
                factory.Entries.Add(new LogEntry(
                    category, logLevel, formatter(state, exception), pairs.ToList(), exception, factory.OpenScopes.ToList()));
        }
    }

    private sealed class Scope(RecordingLoggerFactory factory, IReadOnlyList<KeyValuePair<string, object?>> pairs) : IDisposable
    {
        public void Dispose()
        {
            lock (factory)
                factory.OpenScopes.Remove(pairs);
        }
    }

    private sealed record OkQuery : IQuery<int>;

    private sealed record OkCommand : ICommand;

    private sealed record OkValueCommand : ICommand<int>;

    private sealed record FailingQuery(string Code) : IQuery<int>;

    private sealed record CheckedQuery(int Value) : IQuery<int>;

    private sealed record UnexpectedQuery : IQuery<int>;

    /// <summary>No handler answers it.</summary>
    private sealed record UnhandledQuery : IQuery<int>;

    private sealed record FaultQuery : IQuery<int>;

    private sealed record WaitingQuery : IQuery<int>;

    private sealed record TimeoutQuery : IQuery<int>;

    private sealed record SlowQuery : IQuery<int>;

    private sealed record SecretQuery(string Guest, int Pin) : IQuery<int>;

    private sealed record RejectedSecretQuery(string Guest, int Pin) : IQuery<int>;

    private sealed record GuardedQuery : IQuery<int>;

    private sealed class OkQueryHandler : IQueryHandler<OkQuery, int>
    {
        public Task<Result<int>> HandleAsync(OkQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(1));
    }

    private sealed class OkCommandHandler : ICommandHandler<OkCommand>
    {
        public Task<Result<Unit>> HandleAsync(OkCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult<Result<Unit>>(Unit.Value);
    }

    private sealed class OkValueCommandHandler : ICommandHandler<OkValueCommand, int>
    {
        public Task<Result<int>> HandleAsync(OkValueCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(2));
    }

    private sealed class FailingHandler : IQueryHandler<FailingQuery, int>
    {
        public Task<Result<int>> HandleAsync(FailingQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Failure<int>(new Error(query.Code, "detail-message")));
    }

    private sealed class CheckedHandler(Probe probe) : IQueryHandler<CheckedQuery, int>
    {
        public Task<Result<int>> HandleAsync(CheckedQuery query, CancellationToken cancellationToken = default)
        {
            probe.Handled.Add(nameof(CheckedQuery));
            return Task.FromResult(Result.Success(query.Value));
        }
    }

    private sealed class CheckedValidator : AbstractValidator<CheckedQuery>
    {
        public CheckedValidator() => RuleFor(q => q.Value).GreaterThan(0);
    }

    private sealed class UnexpectedHandler : IQueryHandler<UnexpectedQuery, int>
    {
        public Task<Result<int>> HandleAsync(UnexpectedQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Failure<int>(Error.Unexpected("handler said so")));
    }

    private sealed class FaultHandler(Probe probe) : IQueryHandler<FaultQuery, int>
    {
        public Task<Result<int>> HandleAsync(FaultQuery query, CancellationToken cancellationToken = default) =>
            throw probe.Thrown;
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

    private sealed class SlowHandler : IQueryHandler<SlowQuery, int>
    {
        public async Task<Result<int>> HandleAsync(SlowQuery query, CancellationToken cancellationToken = default)
        {
            await Task.Delay(50, cancellationToken);
            return Result.Success(1);
        }
    }

    private sealed class SecretHandler : IQueryHandler<SecretQuery, int>
    {
        public Task<Result<int>> HandleAsync(SecretQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(query.Pin));
    }

    private sealed class RejectedSecretHandler : IQueryHandler<RejectedSecretQuery, int>
    {
        public Task<Result<int>> HandleAsync(RejectedSecretQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(query.Pin));
    }

    /// <summary>Quotes the value it refuses, as a validator's message may.</summary>
    private sealed class RejectedSecretValidator : AbstractValidator<RejectedSecretQuery>
    {
        public RejectedSecretValidator() =>
            RuleFor(q => q.Guest).Must(_ => false).WithMessage("'{PropertyValue}' is not allowed.");
    }

    private sealed class GuardedHandler : IQueryHandler<GuardedQuery, int>
    {
        public Task<Result<int>> HandleAsync(GuardedQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(1));
    }

    /// <summary>Default order: an app behaviour that refuses without calling the handler.</summary>
    private sealed class ForbiddingBehavior : IPipelineBehavior<GuardedQuery, int>
    {
        public Task<Result<int>> HandleAsync(GuardedQuery request, Func<Task<Result<int>>> next, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<int>(Error.Forbidden("not you")));
    }
}
