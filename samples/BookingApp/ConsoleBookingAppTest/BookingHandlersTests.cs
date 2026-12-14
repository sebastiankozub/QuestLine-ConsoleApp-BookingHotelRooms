using BookingApp.Service;
using ConsoleBookingApp.Handlers;
using Commandeer.Cqrs.Abstractions;

namespace ConsoleBookingAppTest;

public class BookingHandlersTests
{
    // midday in UTC, so the local and the UTC date agree
    private static readonly FakeTimeProvider Noon = new(new DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero), TimeSpan.Zero);
    private static readonly DateOnly Tomorrow = new(2027, 1, 11);

    private static Result<IEnumerable<RoomAvailabilityServiceResult>> Ok(params RoomAvailabilityServiceResult[] items)
        => Result.Success<IEnumerable<RoomAvailabilityServiceResult>>(items);

    // ---- Search ----------------------------------------------------------------

    [Test]
    public async Task Search_AsksForTheNextDays_Aggregated()
    {
        var period = new RoomAvailabilityServiceResult(new DateOnly(2027, 1, 1), 1, 3);
        var service = new FakeAvailabilityService(Ok(period));

        var result = await new SearchQueryHandler(service, Noon).HandleAsync(new SearchQuery("H1", 5, "SGL"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Value.Periods, Is.EqualTo(new[] { period }));
            Assert.That(service.LastCall!.Value.aggregated, Is.True);
            Assert.That(service.LastCall!.Value.period, Is.EqualTo((Tomorrow, Tomorrow.AddDays(4))));
        });
    }

    [Test]
    public async Task Search_ServiceFailure_IsPassedThrough()
    {
        var service = new FakeAvailabilityService(Result.Failure<IEnumerable<RoomAvailabilityServiceResult>>(Error.NotFound("Hotel X not found")));

        var result = await new SearchQueryHandler(service, Noon).HandleAsync(new SearchQuery("X1", 3, "SGL"));

        Assert.That(result.Error, Is.EqualTo(Error.NotFound("Hotel X not found")));
    }

    [Test]
    public async Task Search_StartsTomorrowInLocalTime()
    {
        // 00:30 on the 10th in UTC+2, still the 9th in UTC
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 1, 9, 22, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(2));
        var service = new FakeAvailabilityService(Ok());

        await new SearchQueryHandler(service, time).HandleAsync(new SearchQuery("H1", 3, "SGL"));

        Assert.That(service.LastCall!.Value.period, Is.EqualTo((new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 13))));
    }

    // ---- Availability ----------------------------------------------------------

    [Test]
    public async Task Availability_AsksForThePeriod_PerDay()
    {
        var day = new DateOnly(2027, 1, 15);
        var service = new FakeAvailabilityService(Ok(new RoomAvailabilityServiceResult(day, 1, 2)));

        var query = new AvailabilityQuery("H1", new DateRange(day, day.AddDays(1)), "DBL");
        var result = await new AvailabilityQueryHandler(service).HandleAsync(query);

        Assert.Multiple(() =>
        {
            Assert.That(result.Value.Days, Has.Count.EqualTo(1));
            Assert.That(service.LastCall!.Value.aggregated, Is.False);
            Assert.That(service.LastCall!.Value.period, Is.EqualTo((day, day.AddDays(1))));
        });
    }

    // ---- Save ------------------------------------------------------------------

    [Test]
    public async Task Save_SavesDataContext_AndSucceeds()
    {
        var dataContext = new FakeDataContext();

        var result = await new SaveCommandHandler(dataContext).HandleAsync(new SaveCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(dataContext.SaveCalls, Is.EqualTo(1));
        });
    }

    // ---- Hotels, room types, bookings, rooms (struct requests) -----------------

    private FakeDataContext _data = null!;

    [SetUp]
    public void SetUp() => _data = TestData.WithHotelCalifornia();

    [Test]
    public async Task Hotels_ListsEachHotelWithItsRooms()
    {
        var hotels = (await new HotelsQueryHandler(_data).HandleAsync(new HotelsQuery())).Value;

        Assert.Multiple(() =>
        {
            Assert.That(hotels, Has.Count.EqualTo(1));
            Assert.That((hotels[0].Id, hotels[0].Name, hotels[0].Rooms), Is.EqualTo(("H1", "HotelCalifornia", 4)));
            Assert.That(hotels[0].RoomTypes, Is.EqualTo(new[] { "SGL", "DBL" }));
        });
    }

    [Test]
    public async Task RoomTypes_DescribesEachType()
    {
        var types = (await new RoomTypesQueryHandler(_data).HandleAsync(new RoomTypesQuery("H1"))).Value;

        Assert.Multiple(() =>
        {
            Assert.That(types.Select(t => (t.Code, t.Description, t.Rooms)),
                Is.EqualTo(new[] { ("SGL", "Single Room", 2), ("DBL", "Double Room", 2) }));
            Assert.That(types[1].Amenities, Is.EqualTo(new[] { "WiFi", "TV", "Minibar" }));
            Assert.That(types[1].Features, Is.EqualTo(new[] { "Non-smoking", "Sea View" }));
        });
    }

    [Test]
    public async Task RoomTypes_UnknownHotel_IsNotFound()
    {
        var result = await new RoomTypesQueryHandler(_data).HandleAsync(new RoomTypesQuery("ZZ"));

        Assert.That(result.Error.Code, Is.EqualTo(Error.NotFoundCode));
    }

    [TestCase(null, new[] { "20270101 SGL", "20270105 DBL", "20270110 SGL" })]
    [TestCase("DBL", new[] { "20270105 DBL" })]
    public async Task Bookings_ListsTheHotelsBookings_OptionallyByRoomType(string? roomType, string[] expected)
    {
        var day = new DateOnly(2027, 1, 1);
        _data.Bookings.Add(TestData.Booking("H1", "SGL", day.AddDays(9), 2));
        _data.Bookings.Add(TestData.Booking("H1", "SGL", day, 2, "Prepaid"));
        _data.Bookings.Add(TestData.Booking("H2", "SGL", day, 1));
        _data.Bookings.Add(TestData.Booking("H1", "DBL", day.AddDays(4), 3));

        var bookings = (await new BookingsQueryHandler(_data).HandleAsync(new BookingsQuery("H1", roomType))).Value;

        Assert.That(bookings.Select(b => $"{b.Arrival:yyyyMMdd} {b.RoomType}"), Is.EqualTo(expected));
    }

    [Test]
    public async Task Bookings_UnknownHotel_IsNotFound()
    {
        var result = await new BookingsQueryHandler(_data).HandleAsync(new BookingsQuery("ZZ"));

        Assert.That(result.Error.Code, Is.EqualTo(Error.NotFoundCode));
    }

    [Test]
    public async Task AddRoom_AddsTheRoom()
    {
        var result = await new AddRoomCommandHandler(_data).HandleAsync(new AddRoomCommand("H1", "103", "SGL"));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(_data.Hotels[0].Rooms.Select(r => (r.RoomId, r.RoomType)), Does.Contain(("103", "SGL")));
        });
    }

    [TestCase("ZZ", "1", "SGL", "NotFound", "Hotel ZZ not found.")]
    [TestCase("H1", "103", "XXL", "Validation", "Hotel H1 has no room type XXL.")]
    [TestCase("H1", "101", "SGL", "Validation", "Room 101 already exists in H1.")]
    public async Task AddRoom_RejectsBadRooms(string hotelId, string roomId, string roomType, string code, string message)
    {
        var result = await new AddRoomCommandHandler(_data).HandleAsync(new AddRoomCommand(hotelId, roomId, roomType));

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.EqualTo(new Error(code, message)));
            Assert.That(_data.Hotels[0].Rooms, Has.Count.EqualTo(4));
        });
    }
}
