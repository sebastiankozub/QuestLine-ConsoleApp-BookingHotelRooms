using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Commands;
using Commandeer.Cqrs;

namespace Commandeer.Console.Tests;

public class DispatcherTests
{
    public record Ping(int Value) : IQuery<Guid>;

    public sealed class ScopeMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    public class PingHandler(ScopeMarker marker) : IQueryHandler<Ping, Guid>
    {
        public Task<Result<Guid>> HandleAsync(Ping query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Result.Success(marker.Id));
        }
    }

    public sealed class PositivePing : AbstractValidator<Ping>
    {
        public PositivePing() => RuleFor(p => p.Value).GreaterThan(0).WithMessage("Value must be positive.");
    }

    private readonly record struct DoubleQuery(int Value) : IQuery<int>;

    private sealed class DoubleHandler : IQueryHandler<DoubleQuery, int>
    {
        public Task<Result<int>> HandleAsync(DoubleQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(query.Value * 2));
    }

    private static ServiceProvider Build() => new ServiceCollection()
        .AddSingleton<IDispatcher, Dispatcher>()
        .AddScoped<ScopeMarker>()
        .AddTransient<IRequestHandler<Ping, Guid>, PingHandler>()
        .BuildServiceProvider();

    /// <summary>The bare dispatcher has no behaviours; validation is the built-in one of AddCommandeerCqrs.</summary>
    private static ServiceProvider BuildWithValidation() => new ServiceCollection()
        .AddCommandeerCqrs()
        .AddScoped<ScopeMarker>()
        .AddTransient<IRequestHandler<Ping, Guid>, PingHandler>()
        .AddTransient<IValidator<Ping>, PositivePing>()
        .BuildServiceProvider();

    [Test]
    public async Task EachRequest_GetsItsOwnScope()
    {
        using var services = Build();
        var dispatcher = services.GetRequiredService<IDispatcher>();

        var first = await dispatcher.SendAsync(new Ping(1));
        var second = await dispatcher.SendAsync(new Ping(1));

        Assert.That(first.Value, Is.Not.EqualTo(second.Value));
    }

    [Test]
    public async Task StructRequest_ReachesItsHandler()
    {
        using var services = new ServiceCollection()
            .AddSingleton<IDispatcher, Dispatcher>()
            .AddTransient<IRequestHandler<DoubleQuery, int>, DoubleHandler>()
            .BuildServiceProvider();
        var dispatcher = services.GetRequiredService<IDispatcher>();

        var typed = await dispatcher.SendAsync(new DoubleQuery(2));
        var untyped = await dispatcher.SendAsync((object)new DoubleQuery(3));

        Assert.Multiple(() =>
        {
            Assert.That(typed.Value, Is.EqualTo(4));
            Assert.That(untyped.Value, Is.EqualTo(6));
        });
    }

    [Test]
    public async Task FailedValidation_IsReturned()
    {
        using var services = BuildWithValidation();

        var result = await services.GetRequiredService<IDispatcher>().SendAsync(new Ping(0));

        Assert.That(result.Error, Is.EqualTo(
            Error.Validation("Value must be positive.", new ErrorDetail("value", "Value must be positive."))));
    }

    [Test]
    public void Cancellation_IsNotTurnedIntoAFailure()
    {
        using var services = Build();
        var dispatcher = services.GetRequiredService<IDispatcher>();

        Assert.ThrowsAsync<OperationCanceledException>(
            () => dispatcher.SendAsync(new Ping(1), new CancellationToken(canceled: true)));
    }

    private sealed record TimeoutQuery : IQuery<int>;

    private sealed class TimeoutHandler : IQueryHandler<TimeoutQuery, int>
    {
        public Task<Result<int>> HandleAsync(TimeoutQuery query, CancellationToken cancellationToken = default) =>
            throw new TaskCanceledException("The request timed out.");
    }

    [Test]
    public async Task CancellationNobodyAskedFor_IsUnexpected()
    {
        // a handler's own timeout throws TaskCanceledException while the caller's token is untouched
        using var services = new ServiceCollection()
            .AddCommandeerCqrs()
            .AddTransient<IRequestHandler<TimeoutQuery, int>, TimeoutHandler>()
            .BuildServiceProvider();

        var result = await services.GetRequiredService<IDispatcher>().SendAsync(new TimeoutQuery());

        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(result.Error.Message, Does.Match(@"^An unexpected error occurred \(id [0-9a-f]{8}\)\.$"));
        });
    }

    // ---- request type known only at run time ------------------------------------

    [Test]
    public async Task UntypedRequest_ReachesItsHandler()
    {
        using var services = Build();
        object request = new Ping(1);

        var result = await services.GetRequiredService<IDispatcher>().SendAsync(request);

        Assert.That(result.Value, Is.InstanceOf<Guid>());
    }

    [Test]
    public async Task UntypedRequest_StillRunsValidators()
    {
        using var services = BuildWithValidation();
        object request = new Ping(0);

        var result = await services.GetRequiredService<IDispatcher>().SendAsync(request);

        Assert.That(result.Error.Code, Is.EqualTo(Error.ValidationCode));
    }

    [Test]
    public async Task UntypedObjectThatIsNoRequest_Fails()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IDispatcher>().SendAsync(new object());

        Assert.That(result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
    }

    [Test]
    public async Task MissingHandler_Fails()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IDispatcher>().SendAsync(new ListRoomsQuery());

        Assert.That(result.Error.Message, Does.Contain(nameof(ListRoomsQuery)));
    }

    // ---- registry --------------------------------------------------------------

    // private: the registry gets them explicitly, and an app scanning this assembly must not see them
    private record ListRoomsQuery : IQuery<int>;
    [ConsoleCommand("ListRooms")]
    private record OtherListQuery : IQuery<int>;
    private record Unbindable(object Value) : ICommand;

    [Test]
    public void CommandName_DropsTheQuerySuffix()
    {
        Assert.That(new CommandRegistry([typeof(ListRoomsQuery)]).Names, Is.EqualTo(new[] { "ListRooms" }));
    }

    [Test]
    public void DuplicateNames_FailAtStartup()
    {
        Assert.Throws<InvalidOperationException>(() => _ = new CommandRegistry([typeof(ListRoomsQuery), typeof(OtherListQuery)]));
    }

    [Test]
    public void AliasForUnknownCommand_FailsAtStartup()
    {
        var aliases = new Dictionary<string, string> { ["Nope"] = "N" };

        Assert.Throws<InvalidOperationException>(() => _ = new CommandRegistry([typeof(ListRoomsQuery)], aliases));
    }

    [Test]
    public void ParameterThatCannotBeParsed_FailsAtStartup()
    {
        Assert.Throws<InvalidOperationException>(() => _ = new CommandRegistry([typeof(Unbindable)]));
    }
}
