using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// Where the attach pipe of an app is, per operating system (design D30): on Windows the named pipe
/// <c>commandeer.&lt;app&gt;.&lt;pid&gt;</c> with an ACL that admits the current user and denies NETWORK; elsewhere a
/// Unix domain socket <c>&lt;app&gt;.&lt;pid&gt;.sock</c> in <c>$XDG_RUNTIME_DIR/commandeer/</c> (or
/// <c>/tmp/commandeer-&lt;uid&gt;/</c>), folder 0700 and socket 0600. Opens the server side (<see cref="Listen"/>) and the
/// client side (<see cref="ConnectAsync"/>).
/// </summary>
internal static class AttachEndpoint
{
    /// <summary>The well-known SID of NETWORK (S-1-5-2): logons over the network, such as SMB, never reach the pipe.</summary>
    internal const string NetworkSid = "S-1-5-2";

    private const string PipeFolder = @"\\.\pipe\";

    /// <summary>The Windows pipe name of an app's instance.</summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <returns><c>commandeer.&lt;app&gt;.&lt;pid&gt;</c>.</returns>
    public static string PipeName(string appName, int processId) => $"commandeer.{appName}.{processId}";

    /// <summary>The socket path of an app's instance on Linux.</summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <param name="runtimeDirectory">The value of <c>XDG_RUNTIME_DIR</c>; null or empty for the <c>/tmp</c> fallback.</param>
    /// <param name="userId">The user's uid, which names the fallback folder.</param>
    /// <returns><c>$XDG_RUNTIME_DIR/commandeer/&lt;app&gt;.&lt;pid&gt;.sock</c>, or <c>/tmp/commandeer-&lt;uid&gt;/&lt;app&gt;.&lt;pid&gt;.sock</c>.</returns>
    public static string SocketPath(string appName, int processId, string? runtimeDirectory, uint userId)
    {
        var folder = string.IsNullOrEmpty(runtimeDirectory)
            ? $"/tmp/commandeer-{userId}"
            : Path.Combine(runtimeDirectory, "commandeer");

        return Path.Combine(folder, $"{appName}.{processId}.sock");
    }

    /// <summary>The longest socket path Linux binds, in UTF-8 bytes: <c>sun_path</c> holds 108 with the terminating NUL.</summary>
    internal const int MaxSocketPathBytes = 107;

    /// <summary>
    /// Checks that a socket path (<see cref="SocketPath"/>) fits the Unix limit (<see cref="MaxSocketPathBytes"/>), so a
    /// path too long fails with a message naming it instead of a bare <see cref="SocketException"/> from the bind.
    /// </summary>
    /// <param name="path">The socket path.</param>
    /// <exception cref="IOException">The path is longer than <see cref="MaxSocketPathBytes"/> UTF-8 bytes.</exception>
    internal static void CheckSocketPath(string path)
    {
        var bytes = System.Text.Encoding.UTF8.GetByteCount(path);
        if (bytes > MaxSocketPathBytes)
            throw new IOException(
                $"The attach socket path '{path}' is too long: {bytes} bytes, where at most {MaxSocketPathBytes} fit. "
                + "Give a shorter AttachOptions.AppName, or a shorter XDG_RUNTIME_DIR.");
    }

    /// <summary>The endpoint of an app's instance on this machine: the pipe name on Windows, the socket path elsewhere.</summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <returns>The pipe name or the socket path.</returns>
    public static string Describe(string appName, int processId) =>
        OperatingSystem.IsWindows()
            ? PipeName(appName, processId)
            : SocketPath(appName, processId, Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), UserId());

    /// <summary>Whether an app's instance has its attach pipe open now.</summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <returns>True when the pipe is listed in <c>\\.\pipe\</c>, or the socket file exists.</returns>
    public static bool Exists(string appName, int processId)
    {
        var endpoint = Describe(appName, processId);

        if (!OperatingSystem.IsWindows())
            return File.Exists(endpoint);

        // listing the pipes does not take an instance, as opening one would
        return Directory.EnumerateFiles(PipeFolder)
            .Any(path => string.Equals(Path.GetFileName(path), endpoint, StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, PipeFolder + endpoint, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Opens the server side of an app's attach pipe, ready to accept clients.</summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">This process's id.</param>
    /// <returns>The listener; disposing it closes the pipe (and removes the socket file).</returns>
    /// <exception cref="IOException">
    /// The pipe or socket exists already (another session of this process with the same app name, or another process
    /// that took the name), or cannot be created, or the socket path is too long (<see cref="CheckSocketPath"/>). A
    /// socket file nothing listens on is left over and is replaced.
    /// </exception>
    public static AttachListener Listen(string appName, int processId) =>
        OperatingSystem.IsWindows()
            ? new PipeListener(PipeName(appName, processId))
            : new SocketListener(Describe(appName, processId));

    /// <summary>
    /// The security of a Windows pipe: full control for the current user, a deny for NETWORK (S-1-5-2), and nobody else.
    /// </summary>
    /// <returns>The pipe's ACL.</returns>
    [SupportedOSPlatform("windows")]
    public static PipeSecurity PipeSecurity()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(NetworkSid), PipeAccessRights.FullControl, AccessControlType.Deny));
        return security;
    }

    /// <summary>Connects to an app's attach pipe as a client.</summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <param name="timeout">How long to wait for the pipe to accept.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The connected stream.</returns>
    /// <exception cref="TimeoutException">The pipe did not accept in time (Windows).</exception>
    /// <exception cref="SocketException">The socket does not exist or refused the connection (Linux).</exception>
    public static async Task<Stream> ConnectAsync(string appName, int processId, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", PipeName(appName, processId), PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync((int)timeout.TotalMilliseconds, cancellationToken);
                return pipe;
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(Describe(appName, processId)), cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>The current user's uid on Linux and other Unix systems.</summary>
    /// <returns>The uid.</returns>
    public static uint UserId() => OperatingSystem.IsWindows() ? 0 : getuid();

    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint getuid();

    /// <summary>The Windows side: a new pipe instance for each client, all with <see cref="PipeSecurity()"/>.</summary>
    [SupportedOSPlatform("windows")]
    private sealed class PipeListener : AttachListener
    {
        private readonly string _name;
        private readonly PipeSecurity _security = PipeSecurity();
        private NamedPipeServerStream? _waiting;

        // the first instance is created at once, so the pipe exists as soon as the server is started; it must be the
        // pipe's first instance, so a pipe that exists already (another session with this name, or a squatter) is
        // never joined
        public PipeListener(string name)
        {
            _name = name;
            try
            {
                _waiting = Create(PipeOptions.FirstPipeInstance);
            }
            catch (UnauthorizedAccessException ex)
            {
                // CreateNamedPipe answers ERROR_ACCESS_DENIED when the pipe has an instance already
                throw new IOException($"The attach pipe '{name}' exists already.", ex);
            }
        }

        public override async Task<Stream> AcceptAsync(CancellationToken cancellationToken)
        {
            var pipe = _waiting ?? throw new ObjectDisposedException(nameof(PipeListener));
            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken);
            }
            catch (IOException)
            {
                // a client that connected and left before the wait (ERROR_NO_DATA): that instance stays broken, so the
                // next wait gets a fresh one
                await pipe.DisposeAsync();
                _waiting = Create();
                throw;
            }

            // the next client gets a fresh instance; this one now belongs to the connection
            _waiting = Create();
            return pipe;
        }

        public override ValueTask DisposeAsync()
        {
            var waiting = _waiting;
            _waiting = null;
            waiting?.Dispose();
            return ValueTask.CompletedTask;
        }

        // later instances join the pipe this listener created first
        private NamedPipeServerStream Create(PipeOptions first = PipeOptions.None) =>
            NamedPipeServerStreamAcl.Create(
                _name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | first, inBufferSize: 0, outBufferSize: 0, _security);
    }

    /// <summary>The Linux side: a Unix domain socket in a folder only the user can open, the file itself 0600.</summary>
    [UnsupportedOSPlatform("windows")]
    private sealed class SocketListener : AttachListener
    {
        private const UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        private const UnixFileMode SocketMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        private readonly string _path;
        private readonly Socket _socket;

        public SocketListener(string path)
        {
            CheckSocketPath(path);
            _path = path;
            var folder = Path.GetDirectoryName(path)!;

            Directory.CreateDirectory(folder, FolderMode);
            File.SetUnixFileMode(folder, FolderMode);

            // a socket left by a process that had the same id before is removed; one that something listens on is not
            if (File.Exists(path))
            {
                if (IsListening(path))
                    throw new IOException($"The attach socket '{path}' exists already and is in use.");
                File.Delete(path);
            }

            _socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                _socket.Bind(new UnixDomainSocketEndPoint(path));
                File.SetUnixFileMode(path, SocketMode);
                _socket.Listen();
            }
            catch
            {
                _socket.Dispose();
                throw;
            }
        }

        // whether a server accepts connections on the socket file: a stale file refuses them
        private static bool IsListening(string path)
        {
            using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                probe.Connect(new UnixDomainSocketEndPoint(path));
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
        }

        public override async Task<Stream> AcceptAsync(CancellationToken cancellationToken)
        {
            var client = await _socket.AcceptAsync(cancellationToken);
            return new NetworkStream(client, ownsSocket: true);
        }

        public override ValueTask DisposeAsync()
        {
            _socket.Dispose();
            File.Delete(_path);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>The server side of an attach pipe (<see cref="AttachEndpoint.Listen"/>): accepts one client at a time.</summary>
internal abstract class AttachListener : IAsyncDisposable
{
    /// <summary>Waits for the next client.</summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The client's connection, owned by the caller.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="ObjectDisposedException">The listener was disposed.</exception>
    /// <exception cref="IOException">A client broke off while connecting; the next call waits for a new client.</exception>
    public abstract Task<Stream> AcceptAsync(CancellationToken cancellationToken);

    /// <summary>Closes the pipe so no new client can connect; on Linux the socket file is removed.</summary>
    /// <returns>A task that completes when it is closed.</returns>
    public abstract ValueTask DisposeAsync();
}
