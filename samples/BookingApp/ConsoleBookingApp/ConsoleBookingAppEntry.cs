using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using ConsoleBookingApp.Configuration;
using BookingData;
using BookingApp.Service;
using Commandeer.Console;

namespace ConsoleBookingApp;

internal class ConsoleBookingAppEntry
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            await RunAsync(args);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Application failed: {ex.GetBaseException().Message}");
            return 1;
        }
    }

    private static async Task RunAsync(string[] args)
    {
        var app = CommandeerApp.CreateBuilder(args);

        // STARTUP ARGUMENTS
        var hotelsFilename = app.RequiredArgument("hotels");
        var bookingsFilename = app.RequiredArgument("bookings");

        // JSON CONFIG FILES
        var appEnvironment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        app.Configuration
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("config.json", optional: false)
            .AddJsonFile($"config.{appEnvironment}.json", optional: false);

        app.Services.AddSingleton<IConfigurationRoot>(app.Configuration);

        // OPTIONS PATTERN & CONFIGURATION POCOS
        var myFirstClass = app.Configuration.GetSection(MyFirstClass.MyFirstClassSegmentName).Get<MyFirstClass>();
        if (myFirstClass is not null)
            app.Services.AddSingleton<MyFirstClass>(myFirstClass);

        var mySecondClass = app.Configuration.GetSection(SecondOptions.SecondSegmentName).Get<SecondOptions>();
        if (mySecondClass is not null)
            app.Services.AddSingleton<SecondOptions>(mySecondClass);

        // BOOKING APP DOMAIN
        app.Services.AddSingleton<IDataContext>(_ => new DataContext(hotelsFilename, bookingsFilename));
        app.Services.AddTransient<IRoomAvailabilityService, RoomAvailabilityService>();

        // USER INTERFACE
        var userInterface = app.Configuration.GetSection(UserInterfaceOptions.SectionName).Get<UserInterfaceOptions>();
        if (string.IsNullOrEmpty(userInterface?.CommandPrompt))
            throw new InvalidOperationException($"{UserInterfaceOptions.SectionName}:CommandPrompt is not configured.");

        foreach (var (command, alias) in userInterface.CommandsAliases)
            app.Aliases[command] = alias;

        app.Console.Prompt = BookingTextFormatter.Banner + userInterface.CommandPrompt;
        app.AddTextOutput(Console.Out, new BookingTextFormatter());

        // loading finishes before the first prompt
        app.OnStart(services => services.GetRequiredService<IDataContext>().Initialization);

        await app.RunAsync(typeof(ConsoleBookingAppEntry).Assembly);
    }
}
