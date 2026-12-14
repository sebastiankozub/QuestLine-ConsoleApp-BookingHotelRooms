using System.Reflection;
using Commandeer.Cmd;
using Commandeer.Console;
using WeatherSample;

namespace WeatherDesktop;

/// <summary>
/// Configures the <see cref="CommandeerApp"/> that <see cref="ForecastForm"/> runs: the weather requests, the attach
/// pipe with every request mapped (so <c>WeatherDesktop.exe -r "line"</c> drives the open window, see
/// <see cref="CommandeerAttach"/>) and an <see cref="EventSink"/> the form draws from. Tests build the same app.
/// </summary>
internal static class WeatherDesktopApp
{
    /// <summary>The assembly with the weather requests, handlers and validators, for <see cref="CommandeerApp.BuildSessionAsync"/>.</summary>
    public static readonly Assembly Requests = typeof(ForecastQuery).Assembly;

    /// <summary>
    /// Configures the app, not yet built. Remote lines run on the context the session is built on, the form's UI
    /// thread, so the event output sees them as it sees a typed line (design D30); a remote <c>Exit()</c> ends only that
    /// client (D31).
    /// </summary>
    /// <param name="args">The command line, passed to <see cref="CommandeerApp.CreateBuilder"/>.</param>
    /// <returns>The app, and its event output to subscribe to before the session is built.</returns>
    public static (CommandeerApp App, EventSink Events) Create(string[] args)
    {
        var app = CommandeerApp.CreateBuilder(args);
        app.Services.AddWeatherSample();

        // ATTACH: everything is mapped with no extra check; the pipe admits only this user's account (D30, D32, D33)
        app.EnableAttach();
        app.MapAttachAll();

        var events = app.AddEventOutput();
        return (app, events);
    }
}
