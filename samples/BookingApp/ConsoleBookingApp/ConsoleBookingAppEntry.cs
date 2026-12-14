using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using ConsoleBookingApp.Configuration;
using BookingData;
using BookingApp.Service;
using Commandeer.Cmd;
using Commandeer.Console;

namespace ConsoleBookingApp;

internal class ConsoleBookingAppEntry
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            return await RunAsync(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Application failed: {ex.GetBaseException().Message}");
            return 1;
        }
    }

    // the prompt, or the lines of a -p run; returns the exit code
    private static async Task<int> RunAsync(string[] args)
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
        app.Services.AddSingleton(TimeProvider.System);

        // USER INTERFACE
        // the formatter writes check marks and crosses, which the default Windows code page shows as "?"
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var userInterface = app.Configuration.GetSection(UserInterfaceOptions.SectionName).Get<UserInterfaceOptions>()
            ?? new UserInterfaceOptions();
        BookingConsole.Configure(app, userInterface);

        // ATTACH: while the prompt is open, the same user can drive it from another terminal (MVP samples 1.5, D32)
        app.EnableAttach();
        app.MapAttachAll().Require(AttachChecks.SameUser);

        // loading finishes before the first prompt
        app.OnStart(services => services.GetRequiredService<IDataContext>().Initialization);

        return await app.RunOrProcessAsync(typeof(ConsoleBookingAppEntry).Assembly);
    }
}
