namespace Commandeer.Console;

/// <summary>
/// Where outcomes go: the session passes every <see cref="SessionOutcome"/> but blank lines to each attached
/// sink, in the order attached. A sink decides the format: text through an <see cref="IOutputFormatter"/>
/// (<see cref="TextSink"/>), or the C# objects directly (a form, a test).
/// </summary>
/// <remarks>
/// Attach one with <see cref="CommandeerApp.AddOutput"/>; with none attached, the console host writes JSON
/// (<see cref="JsonFormatter"/>). A sink that throws gets the outcome again without its request (it may be what
/// failed) and with an <see cref="Cqrs.Abstractions.Error.Unexpected"/> result; the other sinks and the session go on.
/// </remarks>
public interface IOutputSink
{
    /// <summary>
    /// Takes one outcome. Called for every line but blank ones, after the line was executed, and with one exit outcome
    /// at the end of input unless <c>Exit()</c> already closed the session. When it throws, it is called once more
    /// with the same line and kind, no request and an <see cref="Cqrs.Abstractions.Error.Unexpected"/> result.
    /// </summary>
    /// <param name="outcome">What the line led to; its <see cref="SessionOutcome.Result"/> holds the handler's C# value.</param>
    /// <param name="cancellationToken">
    /// The token the line was executed with. A sink may stop its own write on it; what it throws stays with this sink
    /// (it gets the outcome again as <see cref="Cqrs.Abstractions.Error.Unexpected"/>), and the other sinks still get the outcome.
    /// </param>
    /// <returns>A task that completes when the sink is done with the outcome.</returns>
    ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken);
}

/// <summary>
/// Turns an outcome into text, for a <see cref="TextSink"/>; it knows nothing about where the text goes.
/// Built in is <see cref="JsonFormatter"/>, the JSON standard; the app writes its own for its own text (attached
/// with <see cref="CommandeerApp.AddTextOutput"/>).
/// </summary>
public interface IOutputFormatter
{
    /// <summary>The text to show for <paramref name="outcome"/>, without a trailing newline.</summary>
    /// <param name="outcome">What a line led to; branch on <see cref="SessionOutcome.Kind"/> and <see cref="SessionOutcome.Result"/>.</param>
    /// <returns>The text; empty to show nothing.</returns>
    string Format(SessionOutcome outcome);
}
