using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Commands;

namespace ConsoleBookingApp.Handlers;

// Placeholder commands without real logic behind them.

[ConsoleCommand("TestCommand")]
public record TestCommand : ICommand<bool>;

public class TestCommandHandler : ICommandHandler<TestCommand, bool>
{
    public Task<Result<bool>> HandleAsync(TestCommand command, CancellationToken cancellationToken = default)
        => Task.FromResult(Result.Success(true));
}

[ConsoleCommand("QueryAutoAdded")]
public record AutoQuery : IQuery<string[]>;

public class AutoQueryHandler : IQueryHandler<AutoQuery, string[]>
{
    public Task<Result<string[]>> HandleAsync(AutoQuery query, CancellationToken cancellationToken = default)
        => Task.FromResult(Result.Success<string[]>(["1", "1", "1", "4th line"]));
}
