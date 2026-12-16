using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ConsoleBookingApp.Configuration;
using BookingData;
using BookingApp.Service;
using Commandeer.App;
using Commandeer.Cmd;
using Commandeer.Console;

namespace ConsoleBookingApp;

/// <summary>
/// The booking console's entry point: the <c>-r</c> client line first, then the app built by <see cref="CreateApp"/>
/// and run with <see cref="CommandeerAppExtensions.RunOrProcessAsync(CommandeerApp, System.Reflection.Assembly[])"/>.
/// </summary>
internal class ConsoleBookingAppEntry
{
    /// <summary>
    /// Runs the booking console: with <c>-r</c> as the client of a running instance (<see cref="CommandeerAttach"/>),
    /// before anything is built or read; otherwise the prompt, or the lines of a <c>-p</c> run.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The exit code (design D27).</returns>
    public static async Task<int> Main(string[] args)
    {
        // a second window drives the running instance; nothing of this app is built (D26)
        if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;

        try
        {
            return await RunAsync(args);
        }
        catch (StartupException ex)
        {
            // missing, unknown or badly typed startup arguments: the problems and the usage line, as RunOrProcessAsync does
            Console.Error.WriteLine(ex.Message);
            return 64;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Application failed: {ex.GetBaseException().Message}");
            return 1;
        }
    }

    /// <summary>
    /// The prompt, or the lines of a <c>-p</c> run: builds the app with <see cref="CreateApp"/> for the environment in
    /// <c>DOTNET_ENVIRONMENT</c> and runs it.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The exit code.</returns>
    private static async Task<int> RunAsync(string[] args)
    {
        // the formatter writes check marks and crosses, which the default Windows code page shows as "?"
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var app = CreateApp(args, Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));

        return await app.RunOrProcessAsync(typeof(ConsoleBookingAppEntry).Assembly);
    }

    /// <summary>
    /// Configures the booking app as <see cref="Main"/> runs it: arguments, config files, services, the booking text
    /// (<see cref="BookingConsole"/>) and attach. Tests call it to run the app in process.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="environment">The environment name for <c>config.{environment}.json</c>.</param>
    /// <param name="output">Where the prompt, banner and booking text go; the console when null.</param>
    /// <returns>The configured app, not yet run.</returns>
    /// <exception cref="StartupException">A startup argument (<see cref="BookingArgs"/>) is missing, unknown or badly
    /// typed.</exception>
    /// <exception cref="InvalidOperationException">A required setting is missing.</exception>
    internal static CommandeerApp CreateApp(string[] args, string? environment, TextWriter? output = null)
    {
        var app = CommandeerApp.CreateBuilder(args);
        if (output is not null)
            app.Console.Output = output;

        // STARTUP ARGUMENTS
        var arguments = app.Arguments<BookingArgs>();

        // JSON CONFIG FILES
        app.Configuration
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("config.json", optional: false)
            .AddJsonFile($"config.{environment}.json", optional: false);

        app.Services.AddSingleton<IConfigurationRoot>(app.Configuration);

        // OPTIONS PATTERN & CONFIGURATION POCOS
        var myFirstClass = app.Configuration.GetSection(MyFirstClass.MyFirstClassSegmentName).Get<MyFirstClass>();
        if (myFirstClass is not null)
            app.Services.AddSingleton<MyFirstClass>(myFirstClass);

        var mySecondClass = app.Configuration.GetSection(SecondOptions.SecondSegmentName).Get<SecondOptions>();
        if (mySecondClass is not null)
            app.Services.AddSingleton<SecondOptions>(mySecondClass);

        // LOGGING: every line on stderr, so a -p run's stdout stays the outcomes only; levels in config.json
        app.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

        // BOOKING APP DOMAIN
        app.Services.AddSingleton<IDataContext>(_ => new DataContext(arguments.Hotels, arguments.Bookings));
        app.Services.AddTransient<IRoomAvailabilityService, RoomAvailabilityService>();
        app.Services.AddSingleton(TimeProvider.System);

        // USER INTERFACE
        var userInterface = app.Configuration.GetSection(UserInterfaceOptions.SectionName).Get<UserInterfaceOptions>()
            ?? new UserInterfaceOptions();
        BookingConsole.Configure(app, userInterface);

        // ATTACH: while the prompt is open, the same user can drive it from another terminal (MVP samples 1.5, D32)
        app.EnableAttach();
        app.MapAttachAll().Require(AttachChecks.SameUser);

        // loading finishes before the first prompt
        app.OnStart(services => services.GetRequiredService<IDataContext>().Initialization);

        return app;
    }
}
