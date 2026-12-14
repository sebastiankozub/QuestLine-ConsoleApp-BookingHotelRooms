using System.Text;

namespace ConsoleBookingAppTest;

/// <summary>
/// How <see cref="AppProcess"/> copies what a process writes: <c>\r\n</c> becomes <c>\n</c> as the text is read, also
/// when the pair is split across two reads, and a <c>\r</c> on its own is kept (slice F17).
/// </summary>
public class AppProcessTests
{
    [Test]
    public async Task Crlf_split_across_reads_becomes_one_newline()
    {
        var text = new StringBuilder();

        await AppProcess.ReadAsync(new ChunkedReader("a\r", "\nb\r\n"), text);

        Assert.That(text.ToString(), Is.EqualTo("a\nb\n"));
    }

    [Test]
    public async Task Lone_carriage_return_is_kept()
    {
        var text = new StringBuilder();

        await AppProcess.ReadAsync(new ChunkedReader("a\rb", "c\r"), text);

        Assert.That(text.ToString(), Is.EqualTo("a\rbc\r"));
    }

    /// <summary>A reader that returns each of its chunks in one read, then the end of the stream.</summary>
    /// <param name="chunks">What each read returns, in order.</param>
    private sealed class ChunkedReader(params string[] chunks) : TextReader
    {
        private int _next;

        /// <inheritdoc />
        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            if (_next == chunks.Length)
                return ValueTask.FromResult(0);

            var chunk = chunks[_next++];
            chunk.AsSpan().CopyTo(buffer.Span);
            return ValueTask.FromResult(chunk.Length);
        }
    }
}
