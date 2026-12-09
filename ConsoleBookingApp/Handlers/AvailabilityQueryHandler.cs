using BookingApp.Service;
using ConsoleBookingApp.CommandHandler;
using QuickConsole.Abstractions;
using QuickConsole.Handler;

namespace ConsoleBookingApp.Handlers;

/// <summary>Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType): free rooms per day.</summary>
public class AvailabilityQueryHandler(IRoomAvailabilityService roomAvailabilityService)
    : QueryHandler<IReadOnlyList<RoomAvaialabilityServiceResult>>("Availability")
{
    private const string HotelId = "hotelId";
    private const string Period = "period";
    private const string RoomType = "roomType";

    protected override Task<Result<Dictionary<string, IEnumerable<object>>>> BuildParametersForHandleInternal(string[] parameters)
    {
        var parsed = AvailabilityCommandValidator.Parse(parameters);
        if (parsed.IsFailure)
            return Task.FromResult(Result.Failure<Dictionary<string, IEnumerable<object>>>(parsed.Error));

        var (hotelId, period, roomType) = parsed.Value;

        var validated = AvailabilityCommandValidator.Validate(hotelId, period, roomType);
        if (validated.IsFailure)
            return Task.FromResult(Result.Failure<Dictionary<string, IEnumerable<object>>>(validated.Error));

        return Task.FromResult(Result.Success(new Dictionary<string, IEnumerable<object>>
        {
            [HotelId] = [hotelId],
            [Period] = [period],
            [RoomType] = [roomType],
        }));
    }

    protected override async Task<Result<IReadOnlyList<RoomAvaialabilityServiceResult>>> HandleInternalAsync(
        Dictionary<string, IEnumerable<object>> parametersDictionary)
    {
        var result = await roomAvailabilityService.GetRoomAvailabilityByRoomType(
            (string)parametersDictionary[HotelId].First(),
            ((DateOnly from, DateOnly to))parametersDictionary[Period].First(),
            (string)parametersDictionary[RoomType].First());

        return result.Map<IReadOnlyList<RoomAvaialabilityServiceResult>>(x => x.ToList());
    }

    public override IHandlerResult BuildResultFrom(IReadOnlyList<RoomAvaialabilityServiceResult> roomAvailabilities)
    {
        var lines = roomAvailabilities
            .Select(a => $"{a.Day:yyyyMMdd} - {a.RoomAvailabilityCount}")
            .ToArray();

        return new QueryHandlerResult { ResultData = lines };
    }
}
