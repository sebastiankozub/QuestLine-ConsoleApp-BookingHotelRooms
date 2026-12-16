using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>
/// The built-in validation behaviour (C4): every FluentValidation validator found by the scan runs at
/// <c>Order</c> -200, and all failures come back in one <see cref="Error.ValidationCode"/> error with a detail per
/// failing field.
/// </summary>
public sealed class ValidationBehaviorTests
{
    private Trace trace = null!;

    [SetUp]
    public void SetUp() => trace = new Trace();

    private ServiceProvider Build(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(trace)
            .AddScoped<KnownHotels>()
            .AddCommandeerCqrs(typeof(ValidationBehaviorTests).Assembly);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    [Test]
    public async Task All_failures_come_back_in_one_validation_error()
    {
        using var services = Build();
        var sunday = new DateOnly(2026, 12, 20);

        var result = await services.GetRequiredService<IQueryDispatcher>()
            .QueryAsync(new Book("X", new Stay(sunday, sunday), 0));

        var expected = Error.Validation(
            "hotelId must be 2 to 10 characters. stay: at least one night guests must be at least 1. No bookings on Sundays.",
            new ErrorDetail("hotelId", "hotelId must be 2 to 10 characters."),
            new ErrorDetail("stay.to", "stay: at least one night"),
            new ErrorDetail("guests", "guests must be at least 1."),
            new ErrorDetail("", "No bookings on Sundays."));
        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.EqualTo(expected));
            Assert.That(trace.Steps, Has.None.EqualTo("Book handler"));
        });
    }

    [Test]
    public async Task Valid_request_and_request_without_validator_reach_the_handler()
    {
        using var services = Build();
        var monday = new DateOnly(2026, 12, 21);
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var booked = await queries.QueryAsync(new Book("H1", new Stay(monday, monday.AddDays(2)), 2));
        var plain = await queries.QueryAsync(new Plain(5));

        Assert.Multiple(() =>
        {
            Assert.That(booked.IsSuccess, Is.True, booked.IsFailure ? booked.Error.Message : "");
            Assert.That(plain.Value, Is.EqualTo(5));
            Assert.That(trace.Steps, Is.EqualTo(new[] { "Book handler", "Plain handler" }));
        });
    }

    [Test]
    public async Task Async_rule_runs_and_honours_the_callers_cancellation()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var taken = await queries.QueryAsync(new Named("taken"));

        using var cancel = new CancellationTokenSource();
        var waiting = queries.QueryAsync(new Named("slow"), cancel.Token);
        await trace.RuleStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancel.Cancel();
        var cancelled = await waiting.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Multiple(() =>
        {
            Assert.That(taken.Error, Is.EqualTo(Error.Validation(
                "name is already taken.", new ErrorDetail("name", "name is already taken."))));
            Assert.That(cancelled.Error, Is.EqualTo(Error.Cancelled("Named was cancelled.")));
            Assert.That(trace.Steps, Has.None.EqualTo("Named handler"));
        });
    }

    [Test]
    public async Task Validator_takes_services_from_the_request_scope()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var unknown = await queries.QueryAsync(new Stayover("nowhere"));
        trace.Hotels.Clear();
        var known = await queries.QueryAsync(new Stayover("H1"));

        Assert.Multiple(() =>
        {
            Assert.That(unknown.Error, Is.EqualTo(Error.Validation(
                "hotelId 'nowhere' is not one of ours.", new ErrorDetail("hotelId", "hotelId 'nowhere' is not one of ours."))));
            Assert.That(known.IsSuccess, Is.True);
            Assert.That(trace.Hotels, Has.Count.EqualTo(2), "the validator and the handler each saw one");
            Assert.That(trace.Hotels[0], Is.SameAs(trace.Hotels[1]), "the request's scope");
        });
    }

    [Test]
    public async Task Scanned_validator_runs_once_without_being_registered_by_hand()
    {
        using var services = Build(s => s.AddCommandeerCqrs(typeof(ValidationBehaviorTests).Assembly));
        var descriptors = new ServiceCollection()
            .AddCommandeerCqrs(typeof(ValidationBehaviorTests).Assembly)
            .AddCommandeerCqrs(typeof(ValidationBehaviorTests).Assembly);

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new Scanned(""));

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.EqualTo(Error.Validation(
                "scanned needs a name.", new ErrorDetail("name", "scanned needs a name."))));
            Assert.That(descriptors.Where(d => d.ImplementationType == typeof(NamedValidator<>)), Is.Empty);
            Assert.That(descriptors.Count(d => d.ImplementationType == typeof(ScannedValidator)), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Validator_faults_become_unexpected()
    {
        using var services = Build();
        var queries = services.GetRequiredService<IQueryDispatcher>();

        var throwing = await queries.QueryAsync(new Throwing(1));
        var unresolvable = await queries.QueryAsync(new Unresolvable(1));

        Assert.Multiple(() =>
        {
            foreach (var result in new[] { throwing, unresolvable })
            {
                Assert.That(result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
                Assert.That(result.Error.Message, Does.Match(@"^An unexpected error occurred \(id [0-9a-f]{8}\)\.$"));
                Assert.That(result.Error.Message, Does.Not.Contain("secret"));
            }
        });
    }

    [Test]
    public async Task Behaviour_outside_validation_sees_the_failure()
    {
        using var services = Build(s => s
            .AddCommandeerBehavior<OutsideValidation>()
            .AddCommandeerBehavior<InsideValidation>());

        var sunday = new DateOnly(2026, 12, 20);

        var result = await services.GetRequiredService<IQueryDispatcher>()
            .QueryAsync(new Book("H1", new Stay(sunday, sunday.AddDays(1)), 1));

        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
            Assert.That(trace.Steps, Is.EqualTo(new[] { "outside saw Validation" }));
        });
    }

    // ---- requests, handlers and validators -------------------------------------------

    private sealed class Trace
    {
        public List<string> Steps { get; } = [];

        public List<KnownHotels> Hotels { get; } = [];

        public TaskCompletionSource RuleStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class KnownHotels
    {
        public bool Contains(string id) => id is "H1" or "H2";
    }

    private sealed record Stay(DateOnly From, DateOnly To);

    private sealed record Book(string HotelId, Stay Stay, int Guests) : IQuery<int>;

    private sealed class BookHandler(Trace trace) : IQueryHandler<Book, int>
    {
        public Task<Result<int>> HandleAsync(Book query, CancellationToken cancellationToken = default)
        {
            trace.Steps.Add("Book handler");
            return Task.FromResult(Result.Success(1));
        }
    }

    private sealed class BookValidatorA : AbstractValidator<Book>
    {
        public BookValidatorA()
        {
            RuleFor(q => q.HotelId).Length(2, 10).WithMessage("hotelId must be 2 to 10 characters.");
            RuleFor(q => q.Stay.To).GreaterThan(q => q.Stay.From).WithMessage("stay: at least one night");
        }
    }

    private sealed class BookValidatorB : AbstractValidator<Book>
    {
        public BookValidatorB()
        {
            RuleFor(q => q.Guests).GreaterThan(0).WithMessage("guests must be at least 1.");
            RuleFor(q => q).Must(q => q.Stay.From.DayOfWeek != DayOfWeek.Sunday).WithMessage("No bookings on Sundays.");
        }
    }

    /// <summary>A request without a validator.</summary>
    private sealed record Plain(int Value) : IQuery<int>;

    private sealed class PlainHandler(Trace trace) : IQueryHandler<Plain, int>
    {
        public Task<Result<int>> HandleAsync(Plain query, CancellationToken cancellationToken = default)
        {
            trace.Steps.Add("Plain handler");
            return Task.FromResult(Result.Success(query.Value));
        }
    }

    private sealed record Named(string Name) : IQuery<string>;

    private sealed class NamedHandler(Trace trace) : IQueryHandler<Named, string>
    {
        public Task<Result<string>> HandleAsync(Named query, CancellationToken cancellationToken = default)
        {
            trace.Steps.Add("Named handler");
            return Task.FromResult(Result.Success(query.Name));
        }
    }

    private sealed class NamedRequestValidator : AbstractValidator<Named>
    {
        public NamedRequestValidator(Trace trace) =>
            RuleFor(q => q.Name)
                .MustAsync(async (name, ct) =>
                {
                    if (name == "slow")
                        trace.RuleStarted.TrySetResult();
                    await Task.Delay(name == "slow" ? Timeout.Infinite : 1, ct);
                    return name != "taken";
                })
                .WithMessage("name is already taken.");
    }

    private sealed record Stayover(string HotelId) : IQuery<string>;

    private sealed class StayoverHandler(KnownHotels hotels, Trace trace) : IQueryHandler<Stayover, string>
    {
        public Task<Result<string>> HandleAsync(Stayover query, CancellationToken cancellationToken = default)
        {
            trace.Hotels.Add(hotels);
            return Task.FromResult(Result.Success(query.HotelId));
        }
    }

    private sealed class StayoverValidator : AbstractValidator<Stayover>
    {
        public StayoverValidator(KnownHotels hotels, Trace trace)
        {
            trace.Hotels.Add(hotels);
            RuleFor(q => q.HotelId).Must(hotels.Contains).WithMessage(q => $"hotelId '{q.HotelId}' is not one of ours.");
        }
    }

    private sealed record Scanned(string Name) : IQuery<string>;

    private sealed class ScannedHandler : IQueryHandler<Scanned, string>
    {
        public Task<Result<string>> HandleAsync(Scanned query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(query.Name));
    }

    /// <summary>A generic base no scan may register: it is abstract and open.</summary>
    private abstract class NamedValidator<T> : AbstractValidator<T>
    {
        protected NamedValidator(System.Linq.Expressions.Expression<Func<T, string>> name, string label) =>
            RuleFor(name).NotEmpty().WithMessage($"{label} needs a name.");
    }

    private sealed class ScannedValidator() : NamedValidator<Scanned>(q => q.Name, "scanned");

    private sealed record Throwing(int Value) : IQuery<int>;

    private sealed class ThrowingHandler : IQueryHandler<Throwing, int>
    {
        public Task<Result<int>> HandleAsync(Throwing query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(query.Value));
    }

    private sealed class ThrowingValidator : AbstractValidator<Throwing>
    {
        public ThrowingValidator() =>
            RuleFor(q => q.Value).Must(_ => throw new InvalidOperationException("secret"));
    }

    private sealed record Unresolvable(int Value) : IQuery<int>;

    private sealed class UnresolvableHandler : IQueryHandler<Unresolvable, int>
    {
        public Task<Result<int>> HandleAsync(Unresolvable query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(query.Value));
    }

    /// <summary>Registered by nobody, so <see cref="UnresolvableValidator"/> cannot be built.</summary>
    private sealed class NobodyRegistersThis;

    private sealed class UnresolvableValidator : AbstractValidator<Unresolvable>
    {
        public UnresolvableValidator(NobodyRegistersThis missing) =>
            RuleFor(q => q.Value).Must(_ => missing is not null);
    }

    private sealed class OutsideValidation(Trace trace) : IPipelineBehavior<Book, int>
    {
        public int Order => -300;

        public async Task<Result<int>> HandleAsync(Book request, Func<Task<Result<int>>> next, CancellationToken cancellationToken)
        {
            var result = await next();
            trace.Steps.Add($"outside saw {(result.IsFailure ? result.Error.Code : "success")}");
            return result;
        }
    }

    private sealed class InsideValidation(Trace trace) : IPipelineBehavior<Book, int>
    {
        public Task<Result<int>> HandleAsync(Book request, Func<Task<Result<int>>> next, CancellationToken cancellationToken)
        {
            trace.Steps.Add("inside");
            return next();
        }
    }
}
