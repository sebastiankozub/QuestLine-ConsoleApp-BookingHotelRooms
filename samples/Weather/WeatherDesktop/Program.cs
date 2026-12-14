namespace WeatherDesktop;

/// <summary>Starts the weather desktop app: one <see cref="ForecastForm"/> with an embedded Commandeer session.</summary>
internal static class Program
{
    /// <summary>Runs the window until it closes.</summary>
    /// <param name="args">The command line, handed to the form's Commandeer builder.</param>
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new ForecastForm(args));
    }
}
