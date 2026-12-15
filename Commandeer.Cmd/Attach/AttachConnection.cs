using System.Text;
using System.Text.Json;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The client side of one attach connection (design D31): sends a line as <c>{"line":"..."}</c> and reads the one
/// JSON line that comes back. Used by the <c>-r</c> client (<see cref="AttachClient"/>, <see cref="AttachPrompt"/>) and
/// the attach tests.
/// </summary>
internal sealed class AttachConnection : IAsyncDisposable
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream _stream;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;

    private AttachConnection(Stream stream)
    {
        _stream = stream;
        _reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        _writer = new StreamWriter(stream, Utf8, leaveOpen: true) { NewLine = "\n", AutoFlush = true };
    }

    /// <summary>Connects to the attach pipe of an app's running instance.</summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <param name="processId">The running app's process id.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The open connection.</returns>
    /// <exception cref="TimeoutException">The pipe did not accept within five seconds (Windows).</exception>
    /// <exception cref="UnauthorizedAccessException">The pipe belongs to another user, whose ACL refuses this one (Windows).</exception>
    /// <exception cref="System.Net.Sockets.SocketException">The socket does not exist or refused the connection (Linux).</exception>
    public static Task<AttachConnection> ConnectAsync(string appName, int processId, CancellationToken cancellationToken = default) =>
        ConnectAsync(appName, processId, appAccount: null, cancellationToken);

    /// <summary>
    /// Connects to the attach pipe of an app's running instance, also trusting a pipe owned by
    /// <paramref name="appAccount"/> (R11,
    /// <see cref="AttachEndpoint.ConnectAsync(string, int, AttachAccount?, TimeSpan, CancellationToken)"/>).
    /// </summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <param name="processId">The running app's process id.</param>
    /// <param name="appAccount">The app account the client also trusts; none when null.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The open connection.</returns>
    /// <exception cref="TimeoutException">The pipe did not accept within five seconds (Windows).</exception>
    /// <exception cref="UnauthorizedAccessException">The pipe's ACL refuses this user (Windows).</exception>
    /// <exception cref="System.Net.Sockets.SocketException">The socket does not exist or refused the connection
    /// (Linux).</exception>
    /// <exception cref="UntrustedPipeException">The pipe is not held by that process for this user or the app
    /// account.</exception>
    public static async Task<AttachConnection> ConnectAsync(
        string appName, int processId, AttachAccount? appAccount, CancellationToken cancellationToken = default)
    {
        var stream = await AttachEndpoint.ConnectAsync(
            appName, processId, appAccount, TimeSpan.FromSeconds(5), cancellationToken);
        return new AttachConnection(stream);
    }

    /// <summary>Sends <paramref name="line"/> as one request and reads the reply.</summary>
    /// <param name="line">The command line, such as <c>Help()</c>.</param>
    /// <param name="cancellationToken">Cancels the write and the read.</param>
    /// <returns>The reply, one line of the JSON standard; null when the server closed the connection instead.</returns>
    public Task<string?> SendAsync(string line, CancellationToken cancellationToken = default) =>
        SendRawAsync(JsonSerializer.Serialize(new { line }), cancellationToken);

    /// <summary>
    /// Sends <paramref name="line"/> as one request, without reading its reply, so a caller that already has a read
    /// pending (<see cref="ReadReplyAsync"/>, as the prompt of <see cref="AttachPrompt"/> keeps one) gets the reply there.
    /// </summary>
    /// <param name="line">The command line, such as <c>Help()</c>.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>True when the request was written; false when the server had closed the connection.</returns>
    public Task<bool> WriteAsync(string line, CancellationToken cancellationToken = default) =>
        WriteRawAsync(JsonSerializer.Serialize(new { line }), cancellationToken);

    /// <summary>
    /// Sends <paramref name="request"/> as it is, as one line, and reads the reply. The read starts before the write: a
    /// request longer than the server's limit is answered (and the connection closed) before all of it is written, and
    /// a Windows pipe without a buffer would otherwise hold both sides in their writes.
    /// </summary>
    /// <param name="request">The request's text, without the newline.</param>
    /// <param name="cancellationToken">Cancels the write and the read.</param>
    /// <returns>The reply; null when the server closed the connection instead.</returns>
    public async Task<string?> SendRawAsync(string request, CancellationToken cancellationToken = default)
    {
        var reply = ReadReplyAsync(cancellationToken);

        // when the write fails, the server closed the connection; the read says whether it answered first
        await WriteRawAsync(request, cancellationToken);
        return await reply;
    }

    // writes one request line; false when the server had closed the connection
    private async Task<bool> WriteRawAsync(string request, CancellationToken cancellationToken)
    {
        try
        {
            await _writer.WriteLineAsync(request.AsMemory(), cancellationToken);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Reads the next reply line.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The line; null when the server closed the connection.</returns>
    public async Task<string?> ReadReplyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _reader.ReadLineAsync(cancellationToken);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Closes the connection.</summary>
    /// <returns>A task that completes when it is closed.</returns>
    public async ValueTask DisposeAsync()
    {
        _reader.Dispose();
        try
        {
            await _writer.DisposeAsync();
        }
        catch (IOException)
        {
            // the server closed it first
        }

        await _stream.DisposeAsync();
    }
}
