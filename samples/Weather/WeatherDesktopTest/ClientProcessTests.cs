using System.Text;

namespace WeatherDesktopTest;

/// <summary>
/// How <see cref="ClientProcess"/> copies what the client writes: <c>\r\n</c> becomes <c>\n</c> once, as the text is
/// read, also when the pair is split across two reads (slice F17).
/// </summary>
public sealed class ClientProcessTests
{
    [Test]
    public async Task Crlf_split_across_reads_becomes_one_newline()
    {
        var text = new StringBuilder();

        await ClientProcess.ReadAsync(new ChunkedReader("a\r", "\nb\r\n"), text);

        Assert.That(text.ToString(), Is.EqualTo("a\nb\n"));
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
