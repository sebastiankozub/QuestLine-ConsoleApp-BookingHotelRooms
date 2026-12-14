using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary><see cref="TextSink"/>: a formatter's text, written as lines.</summary>
public class TextSinkTests
{
    // returns the texts in turn and keeps what it was given
    private sealed class ScriptedFormatter(params string[] texts) : IOutputFormatter
    {
        private int _next;

        public List<SessionOutcome> Seen { get; } = [];

        public string Format(SessionOutcome outcome)
        {
            Seen.Add(outcome);
            return texts[_next++];
        }
    }

    private static SessionOutcome Outcome(string line) =>
        new(line, OutcomeKind.Result, null, Result.Success<object>(Unit.Value));

    [Test]
    public async Task WritesTheFormattersText_AsLines()
    {
        var writer = new StringWriter();
        var formatter = new ScriptedFormatter("a" + Environment.NewLine + "b", "");
        var sink = new TextSink(writer, formatter);

        await sink.WriteAsync(Outcome("One()"), CancellationToken.None);
        await sink.WriteAsync(Outcome("Two()"), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(writer.ToString(), Is.EqualTo("a" + Environment.NewLine + "b" + Environment.NewLine));
            Assert.That(formatter.Seen, Is.EqualTo(new[] { Outcome("One()"), Outcome("Two()") }));
        });
    }
}
