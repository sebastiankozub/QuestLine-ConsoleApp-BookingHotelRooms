using BookingApp.Service;
using ConsoleBookingApp.CommandHandler;
using QuickConsole.Abstractions;
using QuickConsole.Handler;

namespace ConsoleBookingApp.Handlers;

/// <summary>Search(hotelId, daysAhead, roomType): room availability for the next days, as aggregated periods.</summary>
public class SearchQueryHandler(IRoomAvailabilityService roomAvailabilityService)
    : QueryHandler<IReadOnlyList<RoomAvaialabilityServiceResult>>("Search")
{
    private const string HotelId = "hotelId";
    private const string Period = "period";
    private const string RoomType = "roomType";

    protected override Task<Result<Dictionary<string, IEnumerable<object>>>> BuildParametersForHandleInternal(string[] parameters)
    {
        var parsed = SearchCommandValidator.Parse(parameters);
        if (parsed.IsFailure)
            return Task.FromResult(Result.Failure<Dictionary<string, IEnumerable<object>>>(parsed.Error));

        var (hotelId, period, roomType) = parsed.Value;

        var validated = SearchCommandValidator.Validate(hotelId, period, roomType);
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
            (string)parametersDictionary[RoomType].First(),
            aggregated: true);

        return result.Map<IReadOnlyList<RoomAvaialabilityServiceResult>>(x => x.ToList());
    }

    public override IHandlerResult BuildResultFrom(IReadOnlyList<RoomAvaialabilityServiceResult> roomAvailabilities)
    {
        var lines = new List<string>();
        var emptyLineAdded = false;

        for (int i = 0; i < roomAvailabilities.Count;)
        {
            var roomAvailability = roomAvailabilities[i];

            if (roomAvailability.RoomAvailabilityCount > 0)
            {
                if (roomAvailability.SameCountPeriod == 1)
                {
                    lines.Add($"({roomAvailability.Day:yyyyMMdd},{roomAvailability.RoomAvailabilityCount}),");
                    i += 1;
                }
                else
                {
                    lines.Add($"({roomAvailability.Day:yyyyMMdd} - {roomAvailability.Day.AddDays((int)roomAvailability.SameCountPeriod - 1):yyyyMMdd},{roomAvailability.RoomAvailabilityCount}),");
                    i += (int)roomAvailability.SameCountPeriod;
                }
                emptyLineAdded = false;
            }
            else
            {
                if (!emptyLineAdded)
                {
                    lines.Add("");
                    emptyLineAdded = true;
                }
                i += 1;
            }
        }

        return new QueryHandlerResult { ResultData = lines.ToArray() };
    }
}
