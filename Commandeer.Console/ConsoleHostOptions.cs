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

    private TextWriter? _output;

    /// <summary>
    /// Where <see cref="Prompt"/> is written, and the JSON default when no output is attached. Until set, it is
    /// whatever <see cref="System.Console.Out"/> is when read, so a <see cref="System.Console.SetOut"/> before
    /// <see cref="CommandeerApp.RunAsync"/> counts; the prompt also follows one made while the app runs, the JSON
    /// default keeps the writer it got when the run started. Set it to capture both in tests.
    /// </summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    public TextWriter Output
    {
        get => _output ?? System.Console.Out;
        set => _output = value ?? throw new ArgumentNullException(nameof(value));
    }
}
