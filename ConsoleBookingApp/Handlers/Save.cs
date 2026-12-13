using BookingData;
using QuickConsole.Abstractions;

namespace ConsoleBookingApp.Handlers;

/// <summary>Save(): writes the bookings back to their file.</summary>
public record SaveCommand : ICommand<string>;

public class SaveCommandHandler(IDataContext dataContext) : ICommandHandler<SaveCommand, string>
{
    public async Task<Result<string>> HandleAsync(SaveCommand command, CancellationToken cancellationToken = default)
    {
        await dataContext.SaveAsync();
        return "Saved";
    }
}
