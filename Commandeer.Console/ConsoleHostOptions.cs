namespace Commandeer.Console;

/// <summary>
/// Settings of the console host, the prompt loop that <see cref="CommandeerApp.RunAsync"/> runs: what it
/// writes before each line is read, and where. Outcomes go to the app's <see cref="IOutputSink"/>s; only when the
/// app attached none are they written here too, as JSON (<see cref="JsonFormatter"/>).
/// </summary>
/// <remarks>Reached through <see cref="CommandeerApp.Console"/>.</remarks>
public sealed class ConsoleHostOptions
{
    /// <summary>
    /// Written to <see cref="Output"/> before each line is read, as it is: it may span several lines (a banner)
    /// and usually ends without a newline. Empty by default: nothing is written.
    /// </summary>
    public string Prompt { get; set; } = string.Empty;

    /// <summary>
    /// Where <see cref="Prompt"/> is written, and the JSON default when no output is attached;
    /// <see cref="System.Console.Out"/> by default. Set it to capture both in tests.
    /// </summary>
    public TextWriter Output { get; set; } = System.Console.Out;
}
