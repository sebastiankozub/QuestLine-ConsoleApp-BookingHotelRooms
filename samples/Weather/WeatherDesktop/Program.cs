using Commandeer.Cmd;

namespace WeatherDesktop;

/// <summary>
/// Starts the weather desktop app: with <c>-r</c> as the client of a running window (<see cref="CommandeerAttach"/>),
/// otherwise one <see cref="ForecastForm"/> with an embedded Commandeer session.
/// </summary>
internal static class Program
{
    /// <summary>
    /// Runs the <c>-r</c> client before anything else, so it builds nothing of the app and opens no window (design
    /// D26); otherwise runs the window until it closes. It stays synchronous on the STA thread: no form or
    /// synchronization context exists yet while the client runs, so waiting for it cannot deadlock.
    /// </summary>
    /// <param name="args">The command line, handed to the client or to the form's Commandeer builder.</param>
    /// <returns>The client's exit code (design D27), or 0 once the window has closed.</returns>
    [STAThread]
    private static int Main(string[] args)
    {
        // a terminal drives the running window; nothing of this app is built (D26)
        if (CommandeerAttach.TryRunClientAsync(args).GetAwaiter().GetResult()) return Environment.ExitCode;

        ApplicationConfiguration.Initialize();
        Application.Run(new ForecastForm(args));
        return 0;
    }
}
