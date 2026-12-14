using BookingUtils.FrameworkExtensions;
using System.Text.Json.Serialization;

namespace BookingData.Model;

public class Room
{

    public required string RoomId { get; set; }

    public required string RoomType { get; set; }
}

public class RoomType
{
    public required string Code { get; set; }
    public required string Description { get; set; }
    public required List<string> Amenities { get; set; }
    public required List<string> Features { get; set; }
}

/// <summary>A hotel as stored in <c>hotels.json</c>: its rooms and the room types they belong to.</summary>
public class Hotel
{
    [BookingAppIdentifierLength(2, 10)]
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required List<Room> Rooms { get; set; }
    public required List<RoomType> RoomTypes { get; set; }
}
