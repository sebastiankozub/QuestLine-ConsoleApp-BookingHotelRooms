using Commandeer.Cqrs.Abstractions;
using WeatherSample;

namespace WeatherSampleTest;

public class WeatherHandlersTests
{
    private GeneratedWeatherStore _store = null!;
    private RecordingEvents _events = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new GeneratedWeatherStore(Clock.At());
        _events = new RecordingEvents();
    }

    // ---- Cities ----------------------------------------------------------------

    [Test]
    public async Task Cities_ListsTheKnownCities_Sorted()
    {
        var result = await new CitiesHandler(_store).HandleAsync(new CitiesQuery());

        Assert.That(result.Value, Is.EqualTo(new[] { "Bergen", "Oslo", "Stavanger", "Tromso", "Trondheim" }));
    }

    // ---- Forecast --------------------------------------------------------------

    [Test]
    public async Task Forecast_OneDay_Gives24HoursFromLocalMidnight()
    {
        var result = await new ForecastHandler(_store).HandleAsync(new ForecastQuery("Oslo", 1));

        Assert.Multiple(() =>
        {
            Assert.That(result.Value.City, Is.EqualTo("Oslo"));
            Assert.That(result.Value.Hours.Select(h => h.Time),
                Is.EqualTo(Enumerable.Range(0, 24).Select(h => Clock.Midnight.AddHours(h))));
        });
    }

    [Test]
    public async Task Forecast_CityIgnoresCase()
    {
        var result = await new ForecastHandler(_store).HandleAsync(new ForecastQuery("oslo", 3));

        Assert.Multiple(() =>
        {
            Assert.That(result.Value.City, Is.EqualTo("Oslo"));
            Assert.That(result.Value.Hours, Has.Count.EqualTo(72));
        });
    }

    [Test]
    public async Task Forecast_UnknownCity_IsNotFound()
    {
        var result = await new ForecastHandler(_store).HandleAsync(new ForecastQuery("Paris", 3));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Code, Is.EqualTo(Error.NotFoundCode));
            Assert.That(result.Error.Message, Is.EqualTo("Unknown city Paris."));
        });
    }

    // ---- AddReading ------------------------------------------------------------

    [TestCase(0)]
    [TestCase(30)]
    public async Task AddReading_ReplacesTheHourItFallsIn(int minute)
    {
        var before = _store.Forecast("Oslo", 1).Hours;
        var noon = Clock.Midnight.AddHours(12);

        var added = await new AddReadingHandler(_store, _events).HandleAsync(
            new AddReadingCommand("Oslo", noon.AddMinutes(minute), 3.5, 0.2, 80));
        var after = await new ForecastHandler(_store).HandleAsync(new ForecastQuery("Oslo", 1));

        Assert.Multiple(() =>
        {
            Assert.That(added.IsSuccess, Is.True);
            Assert.That(after.Value.Hours[12], Is.EqualTo(new HourlyWeather(noon, 3.5, 0.2, 80)));
            Assert.That(after.Value.Hours.Where((_, i) => i != 12), Is.EqualTo(before.Where((_, i) => i != 12)));
        });
    }

    [Test]
    public async Task AddReading_UnknownCity_IsNotFound()
    {
        var result = await new AddReadingHandler(_store, _events).HandleAsync(
            new AddReadingCommand("Paris", Clock.Midnight.AddHours(12), 3.5, 0.2, 80));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Code, Is.EqualTo(Error.NotFoundCode));
            Assert.That(result.Error.Message, Is.EqualTo("Unknown city Paris."));
            Assert.That(_store.Cities, Is.EqualTo(new[] { "Bergen", "Oslo", "Stavanger", "Tromso", "Trondheim" }));
            Assert.That(_events.Raised, Is.Empty, "a failed reading raises nothing");
        });
    }

    [Test]
    public async Task AddReading_RaisesReadingAdded()
    {
        var noon = Clock.Midnight.AddHours(12);

        var added = await new AddReadingHandler(_store, _events).HandleAsync(
            new AddReadingCommand("Oslo", noon, 3.5, 0.2, 80));

        Assert.Multiple(() =>
        {
            Assert.That(added.IsSuccess, Is.True);
            Assert.That(_events.Raised,
                Is.EqualTo(new IEvent[] { new ReadingAdded("Oslo", new HourlyWeather(noon, 3.5, 0.2, 80)) }));
        });
    }

    /// <summary>Keeps what a handler raises, in order.</summary>
    private sealed class RecordingEvents : IEventCollector
    {
        public List<IEvent> Raised { get; } = [];

        public void Raise(IEvent @event) => Raised.Add(@event);
    }
}
