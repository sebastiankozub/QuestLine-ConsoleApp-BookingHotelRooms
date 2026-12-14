using System.Diagnostics;
using System.Text;

namespace Commandeer.Cmd.Attach;

/// <summary>How one read of <see cref="AttachLineReader"/> ended.</summary>
internal enum LineReadStatus
{
    /// <summary>A whole line arrived.</summary>
    Line,

    /// <summary>The client closed the connection between lines.</summary>
    End,

    /// <summary>The line is longer than the limit; its text is cut to the limit.</summary>
    TooLong,

    /// <summary>The line started but did not end within the line timeout; its text is what arrived.</summary>
    TimedOut,

    /// <summary>No byte of a next line arrived within the idle timeout.</summary>
    Idle,
}

/// <summary>One read of <see cref="AttachLineReader"/>.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="Text">The line without its newline, or what arrived of it; empty for <see cref="LineReadStatus.End"/> and <see cref="LineReadStatus.Idle"/>.</param>
/// <param name="Started">The <see cref="Stopwatch"/> timestamp of the line's first byte.</param>
internal readonly record struct LineRead(LineReadStatus Status, string Text, long Started);

/// <summary>
/// Reads the requests of one attach connection, one line each, within the pipe's limits (design D31,
/// <see cref="AttachOptions"/>): never more than <c>maxLength + 1</c> bytes are buffered, a line must end within the line
/// timeout of its first byte, and the next line must start within the idle timeout.
/// </summary>
internal sealed class AttachLineReader
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream _stream;
    private readonly int _maxLength;
    private readonly TimeSpan _lineTimeout;
    private readonly TimeSpan _idleTimeout;
    private readonly byte[] _buffer;
    private int _start;
    private int _end;

    /// <summary>Creates the reader of a connection.</summary>
    /// <param name="stream">The connection.</param>
    /// <param name="maxLength">The longest line, in bytes without its newline.</param>
    /// <param name="lineTimeout">How long a line may take from its first byte to its newline.</param>
    /// <param name="idleTimeout">How long the connection may wait for a line's first byte.</param>
    public AttachLineReader(Stream stream, int maxLength, TimeSpan lineTimeout, TimeSpan idleTimeout)
    {
        _stream = stream;
        _maxLength = maxLength;
        _lineTimeout = lineTimeout;
        _idleTimeout = idleTimeout;
        _buffer = new byte[maxLength + 1];
    }

    /// <summary>Reads the next line.</summary>
    /// <param name="cancellationToken">Stops the read (the server stops).</param>
    /// <returns>The line, or why there is none.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="IOException">The connection broke.</exception>
    public async Task<LineRead> ReadAsync(CancellationToken cancellationToken)
    {
        var waitingSince = Stopwatch.GetTimestamp();

        // bytes left from the read before belong to a line that has started now
        long? started = _end > _start ? waitingSince : null;

        while (true)
        {
            var newline = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
            if (newline >= 0)
            {
                var length = newline - _start;
                if (length > _maxLength)
                    return new LineRead(LineReadStatus.TooLong, Decode(_start, _maxLength), started!.Value);

                if (length > 0 && _buffer[newline - 1] == (byte)'\r')
                    length--;

                var line = Decode(_start, length);
                _start = newline + 1;
                return new LineRead(LineReadStatus.Line, line, started!.Value);
            }

            if (_end - _start > _maxLength)
                return new LineRead(LineReadStatus.TooLong, Decode(_start, _maxLength), started!.Value);

            Compact();

            var remaining = started is { } since
                ? _lineTimeout - Stopwatch.GetElapsedTime(since)
                : _idleTimeout - Stopwatch.GetElapsedTime(waitingSince);
            if (remaining <= TimeSpan.Zero)
                return Expired(started);

            int read;
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timer.CancelAfter(remaining);
                try
                {
                    read = await _stream.ReadAsync(_buffer.AsMemory(_end, _buffer.Length - _end), timer.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException
                    && timer.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    return Expired(started);
                }
            }

            if (read == 0)
            {
                // a last line without its newline still counts, as StreamReader.ReadLine would give it
                if (_end > _start)
                {
                    var last = Decode(_start, _end - _start);
                    _start = _end;
                    return new LineRead(LineReadStatus.Line, last, started!.Value);
                }

                return new LineRead(LineReadStatus.End, string.Empty, waitingSince);
            }

            started ??= Stopwatch.GetTimestamp();
            _end += read;
        }
    }

    private LineRead Expired(long? started) =>
        started is { } since
            ? new LineRead(LineReadStatus.TimedOut, Decode(_start, _end - _start), since)
            : new LineRead(LineReadStatus.Idle, string.Empty, Stopwatch.GetTimestamp());

    // what is left of the buffer moves to its start, so the next read has the rest of it
    private void Compact()
    {
        if (_start == 0)
            return;

        Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
        _end -= _start;
        _start = 0;
    }

    private string Decode(int index, int count) => Utf8.GetString(_buffer, index, count);
}
