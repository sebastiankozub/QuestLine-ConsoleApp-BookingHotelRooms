using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Cqrs;

namespace Commandeer.Console.Tests;

/// <summary>
/// The standard CQRS entry points: <see cref="ICommandDispatcher"/> for commands and
/// <see cref="IQueryDispatcher"/> for queries, next to the general <see cref="IDispatcher"/>.
/// </summary>
public class CommandQueryDispatcherTests
{
    private sealed record CountQuery(int Of) : IQuery<int>;

    private sealed class CountHandler : IQueryHandler<CountQuery, int>
    {
        public Task<Result<int>> HandleAsync(CountQuery query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Result.Success(query.Of));
        }
    }

    private sealed class PositiveCount : AbstractValidator<CountQuery>
    {
        public PositiveCount() => RuleFor(q => q.Of).GreaterThan(0).WithMessage("Of must be positive.");
    }

    private sealed record ResetCommand : ICommand;

    private sealed class ResetHandler(Counter counter) : ICommandHandler<ResetCommand>
    {
        public Task<Result<Unit>> HandleAsync(ResetCommand command, CancellationToken cancellationToken = default)
        {
            counter.Value = 0;
            return Task.FromResult(Result.Success(Unit.Value));
        }
    }

    private sealed record AddCommand(int Amount) : ICommand<int>;

    private sealed class AddHandler(Counter counter) : ICommandHandler<AddCommand, int>
    {
        public Task<Result<int>> HandleAsync(AddCommand command, CancellationToken cancellationToken = default) =>
            command.Amount < 0
                ? throw new InvalidOperationException("Negative amounts are a bug.")
                : Task.FromResult(Result.Success(counter.Value += command.Amount));
    }

    private sealed class Counter
    {
        public int Value { get; set; } = 5;
    }

    private static ServiceProvider Build() => new ServiceCollection()
        .AddCommandeerCqrs()                                    // no assemblies: only the dispatchers
        .AddSingleton<Counter>()
        .AddTransient<IRequestHandler<CountQuery, int>, CountHandler>()
        .AddTransient<IValidator<CountQuery>, PositiveCount>()
        .AddTransient<IRequestHandler<ResetCommand, Unit>, ResetHandler>()
        .AddTransient<IRequestHandler<AddCommand, int>, AddHandler>()
        .BuildServiceProvider();

    [Test]
    public void AddCommandeerCqrs_RegistersOneDispatcherBehindAllThreeContracts()
    {
        using var services = Build();

        var general = services.GetRequiredService<IDispatcher>();

        Assert.Multiple(() =>
        {
            Assert.That(services.GetRequiredService<ICommandDispatcher>(), Is.SameAs(general));
            Assert.That(services.GetRequiredService<IQueryDispatcher>(), Is.SameAs(general));
        });
    }

    [Test]
    public async Task Query_ReachesItsHandler()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new CountQuery(3));

        Assert.That(result.Value, Is.EqualTo(3));
    }

    [Test]
    public async Task Query_RunsItsValidatorsFirst()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>().QueryAsync(new CountQuery(0));

        Assert.That(result.Error, Is.EqualTo(Error.Validation("Of must be positive.", new ErrorDetail("of", "Of must be positive."))));
    }

    [Test]
    public async Task CommandWithoutValue_ReturnsUnit()
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new ResetCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.Value, Is.EqualTo(Unit.Value));
            Assert.That(services.GetRequiredService<Counter>().Value, Is.Zero);
        });
    }

    [Test]
    public async Task CommandWithValue_ReturnsIt()
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new AddCommand(2));

        Assert.That(result.Value, Is.EqualTo(7));
    }

    [Test]
    public async Task CommandThatThrows_IsUnexpected_AsThroughTheGeneralDispatcher()
    {
        using var services = Build();

        var result = await services.GetRequiredService<ICommandDispatcher>().SendAsync(new AddCommand(-1));

        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(result.Error.Message, Does.Match(@"^An unexpected error occurred \(id [0-9a-f]{8}\)\.$"));
        });
    }

    [Test]
    public async Task CallersOwnCancellation_IsCancelled()
    {
        using var services = Build();

        var result = await services.GetRequiredService<IQueryDispatcher>()
            .QueryAsync(new CountQuery(1), new CancellationToken(canceled: true));

        Assert.That(result.Error, Is.EqualTo(Error.Cancelled("CountQuery was cancelled.")));
    }
}
