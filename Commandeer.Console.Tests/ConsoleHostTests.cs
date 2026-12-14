using Commandeer.Console;
using Commandeer.Console.Core;

namespace Commandeer.Console.Tests;

/// <summary>The console host on its own: the prompt loop over a session, with no app around it.</summary>
public class ConsoleHostTests
{
    // a session with a fault of its own: every line throws
    private sealed class ThrowingSession : ICommandSession
    {
        public List<string> Lines { get; } = [];
        public int Closes { get; private set; }

        public IReadOnlyList<CommandInfo> Commands => [];

        public bool IsClosed => false;

        public Task<SessionOutcome> ExecuteAsync(string line, CancellationToken cancellationToken = default)
        {
            Lines.Add(line);
            throw new InvalidOperationException("boom");
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            Closes++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // counts the lines the host read
    private sealed class CountingReader(params string[] lines) : TextReader
    {
        private int _next;

        public int Reads { get; private set; }

        public override string? ReadLine()
        {
            Reads++;
            return _next < lines.Length ? lines[_next++] : null;
        }
    }

    private ThrowingSession _session = null!;
    private CountingReader _input = null!;
    private StringWriter _output = null!;

    [SetUp]
    public void SetUp()
    {
        _session = new ThrowingSession();
        _input = new CountingReader("A()", "B()");
        _output = new StringWriter();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _session.DisposeAsync();
        _input.Dispose();
        _output.Dispose();
    }

    [Test]
    public void SessionFault_EndsRunAsync()
    {
        var host = new ConsoleHost(_input, _session, new ConsoleHostOptions { Output = _output, Prompt = "> " });

        var thrown = Assert.ThrowsAsync<InvalidOperationException>(host.RunAsync);

        Assert.Multiple(() =>
        {
            Assert.That(thrown!.Message, Is.EqualTo("boom"));
            Assert.That(_session.Lines, Is.EqualTo(new[] { "A()" }));
            Assert.That(_input.Reads, Is.EqualTo(1));
            Assert.That(_session.Closes, Is.Zero);
            Assert.That(_output.ToString(), Is.EqualTo("> "));
        });
    }
}
