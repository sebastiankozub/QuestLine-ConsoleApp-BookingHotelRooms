using System.Text;
using Commandeer.Cmd.Attach;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// The reader of one attach connection (design D31, D34): its buffer starts small and grows only as bytes arrive, never
/// past the limit.
/// </summary>
public class AttachLineReaderTests
{
    private const int SixteenMiB = 16 * 1024 * 1024;

    private static readonly TimeSpan Long = TimeSpan.FromSeconds(10);

    [Test]
    public async Task Buffer_grows_as_bytes_arrive()
    {
        var shortReader = new AttachLineReader(new MemoryStream("{\"line\":\"Note(a)\"}\n"u8.ToArray()), SixteenMiB, Long, Long);
        var shortRead = await shortReader.ReadAsync(CancellationToken.None);

        var tooLong = new byte[SixteenMiB + 2];
        Array.Fill(tooLong, (byte)'a');
        tooLong[^1] = (byte)'\n';
        var longReader = new AttachLineReader(new MemoryStream(tooLong), SixteenMiB, Long, Long);
        var longRead = await longReader.ReadAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(shortRead.Status, Is.EqualTo(LineReadStatus.Line));
            Assert.That(shortRead.Text, Is.EqualTo("{\"line\":\"Note(a)\"}"));
            Assert.That(shortReader.BufferLength, Is.LessThanOrEqualTo(4096), "it starts small");
            Assert.That(longRead.Status, Is.EqualTo(LineReadStatus.TooLong), "maxLength + 1 bytes are still too long");
            Assert.That(Encoding.UTF8.GetByteCount(longRead.Text), Is.EqualTo(SixteenMiB), "cut to the limit");
            Assert.That(longReader.BufferLength, Is.EqualTo(SixteenMiB + 1), "it grew to the limit, not past it");
        });
    }
}
