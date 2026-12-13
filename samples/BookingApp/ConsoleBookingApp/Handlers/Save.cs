using BookingData;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingApp.Handlers;

/// <summary>Save(): writes hotels and bookings to <c>*.saved</c> files next to the loaded ones.</summary>
public record SaveCommand : ICommand;

public class SaveCommandHandler(IDataContext dataContext) : ICommandHandler<SaveCommand>
{
    public async Task<Result<Unit>> HandleAsync(SaveCommand command, CancellationToken cancellationToken = default)
    {
        await dataContext.SaveAsync();
        return Unit.Value;
    }
}
