using QuickConsole.Abstractions;

namespace ConsoleBookingApp.CommandHandler;

/// <summary>Input rules shared by the booking commands.</summary>
internal static class CommandInputRules
{
    public static Result ValidateIdentifiers(string hotelId, string roomType)
    {
        if (hotelId.Length is > 10 or < 2)
            return Error.Validation("hotelId must be between 2 and 10 characters long.");

        if (roomType.Length is > 10 or < 2)
            return Error.Validation("roomType must be between 2 and 10 characters long.");

        return Result.Success();
    }
}
