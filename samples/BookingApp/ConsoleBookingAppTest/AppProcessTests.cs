using System.Text;

namespace ConsoleBookingAppTest;

/// <summary>
/// How <see cref="AppProcess"/> copies what a process writes: <c>\r\n</c> becomes <c>\n</c> as the text is read, also
/// when the pair is split across two reads, and a <c>\r</c> on its own is kept (slice F17); and the booking app's
/// startup arguments checked in a real process (P2), a setting overridden on its command line (P8), and a setting its
/// validator refuses (P9).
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

    [Test]
    public async Task Process_run_without_hotels_exits_64()
    {
        using var run = AppProcess.Start(["--bookings", "bookings.json", "-p", "Hotels()"]);

        var code = await run.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64), run.Error);
            Assert.That(run.Error, Is.EqualTo(
                "Startup arguments are not valid:\n" +
                "  --hotels is missing.\n" +
                "Usage: ConsoleBookingApp --hotels <hotels> --bookings <bookings>\n"));
            Assert.That(run.Output, Is.Empty);
        });
    }

    [Test]
    public async Task Process_run_with_an_invalid_setting_exits_64()
    {
        using var run = AppProcess.Start(
            ["--hotels", "hotels.json", "--bookings", "bookings.json", "--UserInterface:CommandPrompt=", "-p", "Hotels()"]);

        var code = await run.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64), run.Error);
            Assert.That(run.Error, Is.EqualTo(
                "Startup arguments are not valid:\n" +
                "  UserInterface: 'Command Prompt' must not be empty.\n" +
                "Usage: ConsoleBookingApp --hotels <hotels> --bookings <bookings>\n"));
            Assert.That(run.Output, Is.Empty);
        });
    }

    [Test]
    public async Task Command_line_overrides_a_setting()
    {
        using var run = AppProcess.Start(
            ["--hotels", "hotels.json", "--bookings", "bookings.json", "--UserInterface:CommandPrompt", "hi> "]);

        await run.WaitForOutputAsync("hi> ");
        await run.WriteLineAsync("Exit()");
        var code = await run.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), run.Error);
            Assert.That(run.Output, Does.Contain("hi> ").And.Not.Contain("booking> "));
        });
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
