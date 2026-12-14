namespace Commandeer.Console;

/// <summary>
/// An <see cref="IOutputSink"/> that writes what an <see cref="IOutputFormatter"/> makes of each outcome to a
/// <see cref="TextWriter"/>, such as <see cref="System.Console.Out"/> or a file.
/// </summary>
/// <remarks>
/// Attach one with <see cref="CommandeerApp.AddTextOutput"/>, or with <see cref="CommandeerApp.AddJsonOutput"/> for
/// one that uses <see cref="JsonFormatter"/>.
/// </remarks>
/// <param name="writer">Where the text goes.</param>
/// <param name="formatter">Turns each outcome into text.</param>
public sealed class TextSink(TextWriter writer, IOutputFormatter formatter) : IOutputSink
{
    /// <summary>
    /// Where the text goes, so <c>Commandeer.Cmd</c> can tell a text output on the console
    /// (<see cref="ConsoleHostOptions.Output"/> or <see cref="System.Console.Out"/>) from one on a file:
    /// <c>--output json</c> replaces only the first kind (design D29).
    /// </summary>
    internal TextWriter Writer { get; } = writer;

    /// <summary>
    /// Writes the formatter's text followed by a newline, then flushes, so a file shows each line at once.
    /// Empty text writes nothing.
    /// </summary>
    /// <param name="outcome">The outcome to format.</param>
    /// <param name="cancellationToken">Not used: writing to a <see cref="TextWriter"/> cannot be cancelled.</param>
    /// <returns>A task that completes when the text is written and flushed.</returns>
    public async ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        var text = formatter.Format(outcome);

        if (text.Length == 0)
            return;

        await Writer.WriteLineAsync(text);
        await Writer.FlushAsync();
    }
}
