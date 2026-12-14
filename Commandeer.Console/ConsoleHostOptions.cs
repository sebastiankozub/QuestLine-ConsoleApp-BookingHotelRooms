namespace Commandeer.Console;

/// <summary>
/// Settings of the console host, the prompt loop that <see cref="CommandeerApp.RunAsync"/> runs: what it
/// writes before each line is read, and where. Outcomes do not go here: they go to the app's
/// <see cref="IOutputSink"/>s.
/// </summary>
/// <remarks>Reached through <see cref="CommandeerApp.Console"/>.</remarks>
public sealed class ConsoleHostOptions
{
    /// <summary>
    /// Written to <see cref="Output"/> before each line is read, as it is: it may span several lines (a banner)
    /// and usually ends without a newline. Empty by default: nothing is written.
    /// </summary>
    public string Prompt { get; set; } = string.Empty;

    /// <summary>Where <see cref="Prompt"/> is written; <see cref="System.Console.Out"/> by default. Set it to capture the prompt in tests.</summary>
    public TextWriter Output { get; set; } = System.Console.Out;
}
