using BookingData;
using QuickConsole.Abstractions;

namespace ConsoleBookingApp.Handlers;

/// <summary>Save(): writes the bookings back to their file.</summary>
public record SaveCommand : ICommand;

public class SaveCommandHandler(IDataContext dataContext) : ICommandHandler<SaveCommand>
{
    public async Task<Result<Unit>> HandleAsync(SaveCommand command, CancellationToken cancellationToken = default)
    {
        await dataContext.SaveAsync();
        return Unit.Value;
    }
}
