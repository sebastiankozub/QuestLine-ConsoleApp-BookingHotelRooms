using BookingData;
using BookingData.Model;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingApp.Handlers;

/// <summary>AddRoom(hotelId, roomId, roomType): adds a room of one of the hotel's types, in memory until Save().</summary>
public readonly record struct AddRoomCommand(string HotelId, string RoomId, string RoomType) : ICommand;

public class AddRoomCommandHandler(IDataContext data) : ICommandHandler<AddRoomCommand>
{
    public Task<Result<Unit>> HandleAsync(AddRoomCommand command, CancellationToken cancellationToken = default) =>
        Task.FromResult(Add(command));

    private Result<Unit> Add(AddRoomCommand command)
    {
        var hotel = data.Hotels.FirstOrDefault(h => h.Id == command.HotelId);
        if (hotel is null)
            return HotelErrors.NotFound(command.HotelId);

        if (hotel.RoomTypes.All(t => t.Code != command.RoomType))
            return Error.Validation($"Hotel {hotel.Id} has no room type {command.RoomType}.");

        if (hotel.Rooms.Any(r => r.RoomId == command.RoomId))
            return Error.Validation($"Room {command.RoomId} already exists in {hotel.Id}.");

        hotel.Rooms.Add(new Room { RoomId = command.RoomId, RoomType = command.RoomType });
        return Unit.Value;
    }
}
