using System.Text.Json;
using BookingData.Model;

namespace BookingData;

public interface IDataContext
{
    IList<Hotel> Hotels { get; }
    IList<Booking> Bookings { get; }
    Task Initialization { get; }
    Task SaveAsync();
}

public class DataContext : IDataContext
{
    // Plain in-memory lists for now. Persistence stays the app's business: plan slices S1 and S2 put a write
    // port (IBookingStore) and a read model in front of them, not a generic repository.
    public IList<Hotel> Hotels { get; private set; } = [];  
    public IList<Booking> Bookings { get; private set; } = [];
    
    public DataContext(string hotelRepositoryFilename, string bookingRepositoryFilename)
    {
        _hotelRepositoryFilename = hotelRepositoryFilename;
        _bookingRepositoryFilename = bookingRepositoryFilename;

        Initialization = InitializeAsync();
    }

    public Task Initialization { get; private set; }

    // Writes both lists next to the files they were loaded from (*.saved); the Save() command calls it.
    public async Task SaveAsync()
    {
        await Task.WhenAll(
            SaveHotelsToJsonAsync(),
            SaveBookingsToJsonAsync()
        );
    }

    private readonly string _hotelRepositoryFilename;
    private readonly string _bookingRepositoryFilename;

    private async Task InitializeAsync()
    {
        using var hotelsReaderr = new StreamReader(_hotelRepositoryFilename);    
        var hotels = await JsonSerializer.DeserializeAsync<List<Hotel>>(hotelsReaderr.BaseStream, JsonDataFileSerializerOptions());

        using var bookingsReader = new StreamReader(_bookingRepositoryFilename);
        var bookings = await JsonSerializer.DeserializeAsync<List<Booking>>(bookingsReader.BaseStream, JsonDataFileSerializerOptions());

        if (hotels is not null && bookings is not null)
        {
            Hotels = hotels;
            Bookings = bookings;
        }
    }

    private static JsonSerializerOptions JsonDataFileSerializerOptions()
    {
        var options =  new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,            
        };

        return options;
    }


    private async Task SaveHotelsToJsonAsync()
    {
        using var hotelsWriter = new StreamWriter(_hotelRepositoryFilename + ".saved");
        await hotelsWriter.WriteAsync(JsonSerializer.Serialize(Hotels, JsonDataFileSerializerOptions()));
    }

    private async Task SaveBookingsToJsonAsync()
    {
        using var bookingsWriter = new StreamWriter(_bookingRepositoryFilename + ".saved");
        await bookingsWriter.WriteAsync(JsonSerializer.Serialize(Bookings, JsonDataFileSerializerOptions()));
    }
}


