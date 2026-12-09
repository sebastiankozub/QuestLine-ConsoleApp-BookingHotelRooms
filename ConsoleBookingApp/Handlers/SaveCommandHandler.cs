using BookingData;
using QuickConsole.Abstractions;
using QuickConsole.Handler;

namespace ConsoleBookingApp.Handlers;

/// <summary>Save(): writes the bookings back to their file.</summary>
public class SaveCommandHandler(IDataContext dataContext) : CommandHandler<Unit>("Save")
{
    protected override Task<Result<Dictionary<string, IEnumerable<object>>>> BuildParametersForHandleInternal(string[] parameters)
        => Task.FromResult(Result.Success(new Dictionary<string, IEnumerable<object>>()));

    protected override async Task<Result<Unit>> HandleInternalAsync(Dictionary<string, IEnumerable<object>> parametersDictionary)
    {
        await dataContext.SaveAsync();
        return Unit.Value;
    }

    public override CommandHandlerResult BuildResultFrom(Unit internalHandlerResult)
        => new() { ResultData = "Saved" };
}
