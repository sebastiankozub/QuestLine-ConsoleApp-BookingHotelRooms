using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// Where the attach pipe of an app is, per operating system (design D30): on Windows the named pipe
/// <c>commandeer.&lt;app&gt;.&lt;pid&gt;</c>, owned by the current user, with an ACL that admits that user (and the
/// operators group, if set) and denies NETWORK; elsewhere a Unix domain socket <c>&lt;app&gt;.&lt;pid&gt;.sock</c> in
/// <c>$XDG_RUNTIME_DIR/commandeer/</c> (or <c>/tmp/commandeer-&lt;uid&gt;/</c>), folder 0700 and socket 0600, or 0750
/// and 0660 with the operators group as their group; a folder that exists already is never tightened (D34). Only
/// Windows and Linux are targets: elsewhere every caller is anonymous and the client trusts no socket. Opens the server
/// side (<see cref="Listen(string, int, string?)"/>) and the client side
/// (<see cref="ConnectAsync(AttachInstance, AttachAccount?, TimeSpan, CancellationToken)"/>), which only talks to a pipe
/// its app's process holds for this user (R8).
/// </summary>
internal static class AttachEndpoint
{
    /// <summary>The well-known SID of NETWORK (S-1-5-2): logons over the network, such as SMB, never reach the pipe.</summary>
    internal const string NetworkSid = "S-1-5-2";

    private const string PipeFolder = @"\\.\pipe\";

    /// <summary>The error <c>WaitNamedPipe</c> gives when the pipe exists but no instance came free in time.</summary>
    private const int ErrorSemaphoreTimeout = 121;

    /// <summary>
    /// Lists <c>\\.\pipe\</c> in as few pieces as a buffer of 1 MiB allows, so other pipes have less time to come and
    /// go during a listing (F22). It skips no attributes, as the listing before F22 did.
    /// </summary>
    private static readonly EnumerationOptions PipeListing = new() { BufferSize = 1 << 20, AttributesToSkip = 0 };

    /// <summary>The Windows pipe name of an app's instance.</summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <returns><c>commandeer.&lt;app&gt;.&lt;pid&gt;</c>.</returns>
    public static string PipeName(string appName, int processId) => $"{PipePrefix(appName)}{processId}";

    /// <summary>
    /// The start of the Windows pipe names of an app's instances, before the pid (<see cref="PipeName"/>), for listing
    /// them (<see cref="Instances(string)"/>).
    /// </summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <returns><c>commandeer.&lt;app&gt;.</c>.</returns>
    internal static string PipePrefix(string appName) => $"commandeer.{appName}.";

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

    /// <summary>Whether an app's instance has its attach pipe open now, at its endpoint for this user.</summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <returns>
    /// True when the pipe exists (<see cref="PipeExists"/>), or the socket file exists in the user's own folder.
    /// </returns>
    public static bool Exists(string appName, int processId) => Exists(AttachInstance.Of(appName, processId));

    /// <summary>
    /// Whether an instance the client found (<see cref="Find"/>) still has its attach pipe open, at the endpoint it was
    /// found at: on Linux that may be the app account's folder (R11, F21).
    /// </summary>
    /// <param name="instance">The instance.</param>
    /// <returns>True when the pipe exists (<see cref="PipeExists"/>), or the socket file exists.</returns>
    internal static bool Exists(AttachInstance instance) =>
        OperatingSystem.IsWindows() ? PipeExists(instance.Endpoint) : File.Exists(instance.Endpoint);

    /// <summary>
    /// Whether a Windows pipe exists now, looked up by its name (<c>WaitNamedPipe</c> with a wait of 1 ms), not found in
    /// the listing of <c>\\.\pipe\</c>: that listing comes in pieces and can skip a pipe while other pipes on the
    /// machine come and go (F22). The lookup takes no instance, as opening the pipe would; a pipe whose instances are all
    /// busy exists.
    /// </summary>
    /// <param name="pipeName">The pipe's name (<see cref="PipeName"/>).</param>
    /// <returns>True when the pipe has an instance, free or busy; false when no pipe has that name.</returns>
    [SupportedOSPlatform("windows")]
    internal static bool PipeExists(string pipeName)
    {
        if (WaitNamedPipe(PipeFolder + pipeName, 1))
            return true;

        return Marshal.GetLastPInvokeError() == ErrorSemaphoreTimeout;
    }

    /// <summary>Waits until an instance of a pipe is free; fails at once when no pipe has that name.</summary>
    /// <param name="name">The pipe's full name, <c>\\.\pipe\&lt;name&gt;</c>.</param>
    /// <param name="timeout">How long to wait, in milliseconds; 0 means the pipe's default wait.</param>
    /// <returns>True when an instance is free.</returns>
    [DllImport("kernel32.dll", EntryPoint = "WaitNamedPipeW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WaitNamedPipe(string name, uint timeout);

    /// <summary>
    /// The instance of process <paramref name="processId"/> among those <see cref="Find"/> listed; on Windows a pipe the
    /// listing missed is looked up by its name (<see cref="PipeExists"/>), so <c>--pid</c> never depends on the listing
    /// of <c>\\.\pipe\</c>, which can skip a pipe while others come and go (F22). A pipe found by name passes the same
    /// check of who may connect as a listed one (<see cref="AdmitsUser"/>, F25), so another user's pipe is no instance.
    /// </summary>
    /// <param name="listed">The instances <see cref="Find"/> gave.</param>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <param name="processId">The pid the client chose.</param>
    /// <returns>
    /// The instance; null when that process has no pipe that admits this user (on Linux: none was listed for it).
    /// </returns>
    internal static AttachInstance? Chosen(IReadOnlyList<AttachInstance> listed, string appName, int processId)
    {
        if (listed.FirstOrDefault(found => found.ProcessId == processId) is { } instance)
            return instance;

        if (!OperatingSystem.IsWindows())
            return null;

        var named = new AttachInstance(appName, processId, PipeName(appName, processId));
        return PipeExists(named.Endpoint) && AdmitsUser(named.Endpoint) ? named : null;
    }

    /// <summary>
    /// The process ids of an app's instances whose attach pipe is open now and open to this user, for the <c>-r</c>
    /// client (R2). On Windows the pipes <c>commandeer.&lt;app&gt;.&lt;pid&gt;</c> listed in <c>\\.\pipe\</c> (the name
    /// case-insensitive, the pid all digits) that do not refuse this user (<see cref="AdmitsUser"/>): pipe names are
    /// machine-wide, so on a shared host the list holds other users' instances, whose ACL (<see cref="PipeSecurity(SecurityIdentifier)"/>)
    /// shuts this user out. Elsewhere the files <c>&lt;app&gt;.&lt;pid&gt;.sock</c> in the user's own socket folder that
    /// accept a connection (<see cref="IsListening"/>), so a file left by a process that is gone does not count.
    /// </summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <returns>The process ids, in ascending order; empty when none listens.</returns>
    public static IReadOnlyList<int> Instances(string appName) =>
        Find(appName, appAccount: null, out _).Select(instance => instance.ProcessId).ToList();

    /// <summary>
    /// An app's instances as <see cref="Instances(string)"/> lists them, each with the endpoint it was found at, and on
    /// Linux also those in the socket folder of <paramref name="appAccount"/> (<see cref="AttachAccount.SocketFolder"/>,
    /// R11): an app under another account keeps its socket there. The client connects to that endpoint, so a stale file
    /// of the same pid in the user's own folder never hides an instance found in the app account's (F21); when both
    /// folders hold a listening socket of one pid, the own one counts. A folder of that account that does not exist
    /// holds nothing; one that exists but cannot be listed is reported in <paramref name="unreadable"/>, and the own
    /// folder's instances are still returned. On Windows the app account changes nothing here: the pipes listed are
    /// those that admit this user.
    /// </summary>
    /// <param name="appName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
    /// <param name="appAccount">The app account the client also trusts; none when null.</param>
    /// <param name="unreadable">
    /// <c>cannot open &lt;folder&gt;: &lt;reason&gt;</c> when the app account's folder exists but cannot be listed
    /// (<c>permission denied</c>, or the system's message); otherwise null.
    /// </param>
    /// <returns>The instances, by ascending process id; empty when none listens.</returns>
    internal static IReadOnlyList<AttachInstance> Find(string appName, AttachAccount? appAccount, out string? unreadable)
    {
        unreadable = null;

        if (OperatingSystem.IsWindows())
        {
            // the listing comes in pieces and can skip a pipe while other pipes come and go (F22): two listings, joined,
            // each in as few pieces as the buffer allows; a pipe gone in between is refused by the connect
            var pipes = Pids(PipeNames().Concat(PipeNames()), PipePrefix(appName), suffix: "",
                StringComparison.OrdinalIgnoreCase);
            var admitted = new List<AttachInstance>(pipes.Count);
            foreach (var pid in pipes)
            {
                if (AdmitsUser(PipeName(appName, pid)))
                    admitted.Add(new AttachInstance(appName, pid, PipeName(appName, pid)));
            }

            return admitted;
        }

        var own = Listening(appName, Path.GetDirectoryName(Describe(appName, 0))!);
        if (appAccount?.SocketFolder is not { } folder)
            return own;

        try
        {
            return own.Concat(Listening(appName, folder)).DistinctBy(instance => instance.ProcessId)
                .OrderBy(instance => instance.ProcessId).ToList();
        }
        catch (UnauthorizedAccessException)
        {
            unreadable = $"cannot open {folder}: permission denied";
        }
        catch (IOException ex)
        {
            unreadable = $"cannot open {folder}: {ex.Message}";
        }

        return own;
    }

    /// <summary>The names of the pipes listed in <c>\\.\pipe\</c>, read with a large buffer.</summary>
    /// <returns>The pipe names, without the folder.</returns>
    private static IEnumerable<string?> PipeNames() =>
        Directory.GetFiles(PipeFolder, "*", PipeListing).Select(Path.GetFileName);

    /// <summary>An app's sockets in one folder that accept a connection (<see cref="IsListening"/>).</summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="folder">The socket folder.</param>
    /// <returns>The instances at their socket paths, by ascending pid; empty when the folder does not exist.</returns>
    /// <exception cref="UnauthorizedAccessException">The folder exists but cannot be listed.</exception>
    /// <exception cref="IOException">The folder cannot be read for another reason.</exception>
    private static List<AttachInstance> Listening(string appName, string folder)
    {
        if (!Directory.Exists(folder))
            return [];

        var candidates = Pids(Directory.EnumerateFiles(folder).Select(Path.GetFileName), appName + ".", ".sock",
            StringComparison.Ordinal);
        return candidates.Select(pid => new AttachInstance(appName, pid, Path.Combine(folder, $"{appName}.{pid}.sock")))
            .Where(instance => IsListening(instance.Endpoint))
            .ToList();
    }

    // the pids of the names that are prefix, digits, suffix
    private static List<int> Pids(IEnumerable<string?> names, string prefix, string suffix, StringComparison comparison) =>
        names
            .Where(name => name is not null && name.Length > prefix.Length + suffix.Length
                && name.StartsWith(prefix, comparison) && name.EndsWith(suffix, comparison))
            .Select(name => name![prefix.Length..^suffix.Length])
            .Where(digits => digits.All(char.IsAsciiDigit))
            .Select(digits => int.TryParse(digits, out var pid) ? pid : -1)
            .Where(pid => pid >= 0)
            .Distinct()
            .Order()
            .ToList();

    /// <summary>Whether a server accepts connections on a Unix socket file: a file left by a process that is gone refuses them.</summary>
    /// <param name="path">The socket path.</param>
    /// <returns>True when a connection was accepted; the probe is closed at once.</returns>
    internal static bool IsListening(string path)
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

    /// <summary>How long <see cref="AdmitsUser"/> waits for a pipe whose instances are all busy, in milliseconds.</summary>
    private const int ProbeTimeoutMilliseconds = 200;

    /// <summary>
    /// Whether a Windows pipe lets this user in: a probe connects and leaves at once, as <see cref="IsListening"/> does
    /// on Linux (the server reads no request and closes that connection). A pipe of another user refuses with
    /// <see cref="UnauthorizedAccessException"/>; a pipe whose instances are all busy, or that is gone by now, counts,
    /// and the client's own connect
    /// (<see cref="ConnectAsync(AttachInstance, AttachAccount?, TimeSpan, CancellationToken)"/>) decides.
    /// </summary>
    /// <param name="pipeName">The pipe's name (<see cref="PipeName"/>).</param>
    /// <returns>False only when the pipe refused this user.</returns>
    [SupportedOSPlatform("windows")]
    internal static bool AdmitsUser(string pipeName)
    {
        using var probe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
        try
        {
            probe.Connect(ProbeTimeoutMilliseconds);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            return true;
        }
    }

    /// <summary>Opens the server side of an app's attach pipe, ready to accept clients.</summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">This process's id.</param>
    /// <param name="operatorsGroup">A group admitted besides the user (<see cref="AttachOptions.OperatorsGroup"/>); none when null.</param>
    /// <returns>The listener; disposing it closes the pipe (and removes the socket file).</returns>
    /// <exception cref="IOException">
    /// The pipe or socket exists already (another session of this process with the same app name, or another process
    /// that took the name), or cannot be created, or the socket path is too long (<see cref="CheckSocketPath"/>). A
    /// socket file nothing listens on is left over and is replaced.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="operatorsGroup"/> names no group the system knows.</exception>
    public static AttachListener Listen(string appName, int processId, string? operatorsGroup = null) =>
        OperatingSystem.IsWindows()
            ? Listen(appName, processId, operatorsGroup, runtimeDirectory: null)
            : Listen(appName, processId, operatorsGroup, Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"));

    /// <summary>
    /// Opens the server side of an app's attach pipe as <see cref="Listen(string, int, string?)"/> does, with the socket
    /// in the folder of <paramref name="runtimeDirectory"/> (<see cref="SocketPath"/>) instead of
    /// <c>XDG_RUNTIME_DIR</c>'s, so tests on Linux have a socket folder of their own. Ignored on Windows.
    /// </summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">This process's id.</param>
    /// <param name="operatorsGroup">A group admitted besides the user; none when null.</param>
    /// <param name="runtimeDirectory">Stands for <c>XDG_RUNTIME_DIR</c>; null or empty for the <c>/tmp</c> fallback.</param>
    /// <returns>The listener; disposing it closes the pipe (and removes the socket file).</returns>
    /// <exception cref="IOException">As for <see cref="Listen(string, int, string?)"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="operatorsGroup"/> names no group the system knows.</exception>
    internal static AttachListener Listen(string appName, int processId, string? operatorsGroup, string? runtimeDirectory)
    {
        if (OperatingSystem.IsWindows())
        {
            var group = operatorsGroup is null ? null : (SecurityIdentifier)ResolveGroup(operatorsGroup);
            return new PipeListener(PipeName(appName, processId), group);
        }

        uint? gid = operatorsGroup is null ? null : (uint)ResolveGroup(operatorsGroup);
        return new SocketListener(SocketPath(appName, processId, runtimeDirectory, UserId()), gid);
    }

    /// <summary>
    /// Finds the operators group (<see cref="AttachOptions.OperatorsGroup"/>) on this system: on Windows its SID (a name
    /// such as <c>CONTOSO\ops</c> or <c>BUILTIN\Users</c>, or a SID such as <c>S-1-5-32-545</c>), elsewhere its gid.
    /// </summary>
    /// <param name="group">The group's name.</param>
    /// <returns>A <see cref="SecurityIdentifier"/> on Windows, the gid as a <see cref="uint"/> elsewhere.</returns>
    /// <exception cref="InvalidOperationException">The system knows no such group.</exception>
    public static object ResolveGroup(string group)
    {
        var unknown = $"AttachOptions.OperatorsGroup '{group}' names no group this system knows.";

        if (string.IsNullOrWhiteSpace(group))
            throw new InvalidOperationException(unknown);

        if (OperatingSystem.IsWindows())
        {
            try
            {
                return group.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)
                    ? new SecurityIdentifier(group)
                    : (SecurityIdentifier)new NTAccount(group).Translate(typeof(SecurityIdentifier));
            }
            catch (Exception ex) when (ex is IdentityNotMappedException or ArgumentException or SystemException)
            {
                throw new InvalidOperationException(unknown, ex);
            }
        }

        return UnixAccounts.GroupId(group) ?? throw new InvalidOperationException(unknown);
    }

    /// <summary>
    /// Finds the app account the <c>-r</c> client also trusts (<see cref="AttachOptions.AppAccount"/>, <c>--app-account</c>,
    /// R11): on Windows its SID and kind through <c>LookupAccountNameW</c> (a name such as <c>CONTOSO\svc-orders</c> or
    /// <c>IIS AppPool\orders</c>), accepted only when it is one user or service account (<see cref="IsAccountKind"/>,
    /// F21); on Linux its uid through <c>getpwnam_r</c> (<see cref="UnixAccounts.UserId(string)"/>), which knows only
    /// users, and its socket folder (<see cref="AccountFolder"/>).
    /// </summary>
    /// <param name="name">The account's name, as given.</param>
    /// <param name="notAnAccount">
    /// True when the name resolves but to a group or another SID that is not a user or service account (Windows); the
    /// result is then null too.
    /// </param>
    /// <returns>
    /// The account; null when the system knows no such account or <paramref name="notAnAccount"/> (the client's 64,
    /// design D35).
    /// </returns>
    internal static AttachAccount? ResolveAccount(string name, out bool notAnAccount)
    {
        notAnAccount = false;
        if (string.IsNullOrWhiteSpace(name))
            return null;

        if (OperatingSystem.IsWindows())
        {
            if (LookupAccount(name) is not { } found)
                return null;

            var (sid, kind) = found;
            notAnAccount = !IsAccountKind(kind, sid);
            return notAnAccount ? null : new AttachAccount(name, sid, SocketFolder: null);
        }

        return UnixAccounts.UserId(name) is { } uid
            ? new AttachAccount(name, uid.ToString(CultureInfo.InvariantCulture), AccountFolder(uid))
            : null;
    }

    /// <summary>
    /// Whether a Windows SID is one account the client may trust as the app account (F21, design D35): a user, or one of
    /// the well-known service accounts an app runs under, LocalSystem (<c>S-1-5-18</c>), LocalService
    /// (<c>S-1-5-19</c>), NetworkService (<c>S-1-5-20</c>), a service's virtual account (<c>S-1-5-80-...</c>, not
    /// <c>S-1-5-80-0</c>, all services) and an IIS pool (<c>S-1-5-82-...</c>). Groups, aliases such as
    /// <c>BUILTIN\Administrators</c>, other well-known groups, domains and computers are refused: a pipe owned by any of
    /// them is not one account's.
    /// </summary>
    /// <param name="sidNameUse">The SID's kind, as <c>LookupAccountNameW</c> gives it (<see cref="SidNameUse"/>).</param>
    /// <param name="sid">The SID's value, such as <c>S-1-5-20</c>.</param>
    /// <returns>True for a user or a well-known service account.</returns>
    internal static bool IsAccountKind(int sidNameUse, string sid) =>
        (SidNameUse)sidNameUse switch
        {
            SidNameUse.User => true,
            SidNameUse.WellKnownGroup => IsServiceAccount(sid),
            _ => false,
        };

    /// <summary>Whether a SID is a well-known service account (<see cref="IsAccountKind"/>).</summary>
    /// <param name="sid">The SID's value.</param>
    /// <returns>True for LocalSystem, LocalService, NetworkService, a service's virtual account or an IIS pool.</returns>
    private static bool IsServiceAccount(string sid) =>
        sid is "S-1-5-18" or "S-1-5-19" or "S-1-5-20"
        || (sid.StartsWith("S-1-5-80-", StringComparison.Ordinal) && sid != "S-1-5-80-0")
        || sid.StartsWith("S-1-5-82-", StringComparison.Ordinal);

    /// <summary>
    /// The kind of a Windows SID (<c>SID_NAME_USE</c>), as <c>LookupAccountNameW</c> reports it; only
    /// <see cref="User"/> and some <see cref="WellKnownGroup"/> SIDs are app accounts (<see cref="IsAccountKind"/>).
    /// </summary>
    internal enum SidNameUse
    {
        /// <summary>A user account.</summary>
        User = 1,

        /// <summary>A group account.</summary>
        Group = 2,

        /// <summary>A domain.</summary>
        Domain = 3,

        /// <summary>An alias, such as <c>BUILTIN\Administrators</c>.</summary>
        Alias = 4,

        /// <summary>A well-known SID, a group such as Everyone or a service account such as NetworkService.</summary>
        WellKnownGroup = 5,

        /// <summary>A deleted account.</summary>
        DeletedAccount = 6,

        /// <summary>An invalid SID.</summary>
        Invalid = 7,

        /// <summary>A SID of unknown kind.</summary>
        Unknown = 8,

        /// <summary>A computer account.</summary>
        Computer = 9,

        /// <summary>A mandatory integrity label.</summary>
        Label = 10,

        /// <summary>A logon session.</summary>
        LogonSession = 11,
    }

    /// <summary>
    /// Looks a Windows account name up with <c>LookupAccountNameW</c>: a first call learns the buffer sizes, a second
    /// fills them. A failure is a return code, never an exception.
    /// </summary>
    /// <param name="name">The account's name, such as <c>CONTOSO\svc-orders</c>.</param>
    /// <returns>The SID's value and its kind (<see cref="SidNameUse"/>); null when the system knows no such name.</returns>
    [SupportedOSPlatform("windows")]
    private static (string Sid, int Kind)? LookupAccount(string name)
    {
        uint sidSize = 0;
        uint domainSize = 0;
        if (LookupAccountNameW(null, name, null, ref sidSize, null, ref domainSize, out _)
            || Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer)
            return null;

        var sid = new byte[sidSize];
        var domain = new char[domainSize];
        if (!LookupAccountNameW(null, name, sid, ref sidSize, domain, ref domainSize, out var kind))
            return null;

        return (new SecurityIdentifier(sid, 0).Value, kind);
    }

    /// <summary>The Win32 error of a buffer too small: <c>LookupAccountNameW</c>'s answer to the sizing call.</summary>
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupAccountNameW(
        string? systemName, string accountName, byte[]? sid, ref uint sidSize, char[]? domainName, ref uint domainSize,
        out int sidNameUse);

    /// <summary>
    /// The socket folder of another account on Linux, which the client lists beside its own when it trusts that account:
    /// <c>/tmp/commandeer-&lt;uid&gt;</c> (design D35). Replaced by tests that need a folder they cannot open.
    /// </summary>
    internal static Func<uint, string> AccountFolder { get; set; } = uid => $"/tmp/commandeer-{uid}";

    /// <summary>
    /// The security of a Windows pipe: owned by the current user, full control for that user, read and write for the
    /// operators group if given, a deny for NETWORK (S-1-5-2), and nobody else.
    /// </summary>
    /// <param name="operators">The operators group's SID; none when null.</param>
    /// <returns>The pipe's ACL.</returns>
    [SupportedOSPlatform("windows")]
    public static PipeSecurity PipeSecurity(SecurityIdentifier? operators = null)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.SetOwner(identity.User!);
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (operators is not null)
        {
            // read and write, never CreateNewInstance: a member can talk to the app, not stand in for it
            security.AddAccessRule(new PipeAccessRule(
                operators, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        }

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(NetworkSid), PipeAccessRights.FullControl, AccessControlType.Deny));
        return security;
    }

    /// <summary>
    /// Connects to an app's attach pipe as a client, and checks that the pipe is the app's before anything is sent
    /// (<see cref="IsTrusted(Stream, int, uint, AttachAccount?)"/>): Windows pipe names are visible machine-wide, so
    /// another user could create one by the app's name first.
    /// </summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <param name="timeout">How long to wait for the pipe to accept.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The connected stream.</returns>
    /// <exception cref="TimeoutException">The pipe did not accept in time (Windows).</exception>
    /// <exception cref="UnauthorizedAccessException">The pipe belongs to another user, whose ACL refuses this one (Windows).</exception>
    /// <exception cref="SocketException">The socket does not exist or refused the connection (Linux).</exception>
    /// <exception cref="UntrustedPipeException">The pipe is not held by that process, or not for this user.</exception>
    public static Task<Stream> ConnectAsync(string appName, int processId, TimeSpan timeout, CancellationToken cancellationToken) =>
        ConnectAsync(AttachInstance.Of(appName, processId), appAccount: null, timeout, cancellationToken);

    /// <summary>
    /// Connects to an instance's attach pipe as <see cref="ConnectAsync(string, int, TimeSpan, CancellationToken)"/> does,
    /// at the endpoint it was found at (<see cref="Find"/>; on Linux that may be the app account's folder), and also
    /// trusts a pipe owned by <paramref name="appAccount"/> (R11, F21).
    /// </summary>
    /// <param name="instance">The instance and its endpoint.</param>
    /// <param name="appAccount">The app account the client also trusts; none when null.</param>
    /// <param name="timeout">How long to wait for the pipe to accept.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The connected stream.</returns>
    /// <exception cref="TimeoutException">The pipe did not accept in time (Windows).</exception>
    /// <exception cref="UnauthorizedAccessException">The pipe's ACL refuses this user (Windows).</exception>
    /// <exception cref="SocketException">The socket does not exist or refused the connection (Linux).</exception>
    /// <exception cref="UntrustedPipeException">
    /// The pipe is not held by that process, or its owner is neither this user nor <paramref name="appAccount"/>.
    /// </exception>
    internal static async Task<Stream> ConnectAsync(
        AttachInstance instance, AttachAccount? appAccount, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Stream stream;
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", instance.Endpoint, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync((int)timeout.TotalMilliseconds, cancellationToken);
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }

            stream = pipe;
        }
        else
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(instance.Endpoint), cancellationToken);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            stream = new NetworkStream(socket, ownsSocket: true);
        }

        if (!IsTrusted(stream, instance.ProcessId, TrustedUserId(), appAccount))
        {
            await stream.DisposeAsync();
            throw new UntrustedPipeException(instance.AppName, instance.ProcessId);
        }

        return stream;
    }

    /// <summary>
    /// Whether a connected client stream is the attach pipe of process <paramref name="processId"/> for this user or the
    /// app account: on Windows the pipe's server process (<c>GetNamedPipeServerProcessId</c>) is that process and the
    /// pipe's owner is the current user or <paramref name="appAccount"/>; on Linux the socket's peer
    /// (<c>SO_PEERCRED</c>) is that process and runs as <paramref name="userId"/> or as <paramref name="appAccount"/>. The
    /// decision itself is <see cref="IsTrusted(int, string, int, string, string?)"/>.
    /// </summary>
    /// <param name="stream">The client side of the connection.</param>
    /// <param name="processId">The pid the client chose.</param>
    /// <param name="userId">The uid the peer must have on Linux (the current user's; another in tests); unused on Windows.</param>
    /// <param name="appAccount">The app account trusted besides the user (R11); none when null.</param>
    /// <returns>True when the pipe can be trusted with the user's lines.</returns>
    internal static bool IsTrusted(Stream stream, int processId, uint userId, AttachAccount? appAccount = null)
    {
        try
        {
            if (ServerOf(stream) is not { } server)
                return false;

            var own = OperatingSystem.IsWindows() ? CurrentUserSid() : userId.ToString(CultureInfo.InvariantCulture);
            return IsTrusted(server.ProcessId, server.Owner, processId, own, appAccount?.Owner);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SocketException or SystemException)
        {
            return false;
        }
    }

    /// <summary>
    /// The client's trust decision (R8, R11, design D30, D35): a pipe is trusted only when its server process is the pid
    /// the client chose and its owner is the client's own account or, when one is given, the app account. A squatter's
    /// pipe fails the first test, a third account's the second, whatever the app account.
    /// </summary>
    /// <param name="serverProcessId">The pipe's server process, as the system reports it.</param>
    /// <param name="owner">The pipe's owner: a SID value on Windows, a uid in decimal on Linux.</param>
    /// <param name="processId">The pid the client chose.</param>
    /// <param name="ownAccount">The client's own account, in the form of <paramref name="owner"/>.</param>
    /// <param name="appAccount">The app account (<see cref="AttachAccount.Owner"/>); none when null.</param>
    /// <returns>True when the pipe can be trusted with the user's lines.</returns>
    internal static bool IsTrusted(int serverProcessId, string owner, int processId, string ownAccount, string? appAccount) =>
        serverProcessId == processId
        && (string.Equals(owner, ownAccount, StringComparison.Ordinal)
            || (appAccount is not null && string.Equals(owner, appAccount, StringComparison.Ordinal)));

    /// <summary>
    /// The server process and owner of a connected client stream: on Windows from <c>GetNamedPipeServerProcessId</c> and
    /// the pipe's owner SID, on Linux from the socket's peer credentials (<c>SO_PEERCRED</c>).
    /// </summary>
    /// <param name="stream">The client side of the connection.</param>
    /// <returns>The pid and the owner (SID value or uid); null when the system gives none.</returns>
    private static (int ProcessId, string Owner)? ServerOf(Stream stream)
    {
        if (OperatingSystem.IsWindows())
        {
            if (stream is not NamedPipeClientStream pipe
                || !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverProcessId))
                return null;

            return pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner
                ? ((int)serverProcessId, owner.Value)
                : null;
        }

        return stream is NetworkStream network && UnixAccounts.PeerCredentials(network.Socket) is { } peer
            ? (peer.Pid, peer.Uid.ToString(CultureInfo.InvariantCulture))
            : null;
    }

    /// <summary>The current user's SID value on Windows, as a pipe's owner reads.</summary>
    /// <returns>The SID, such as <c>S-1-5-21-...</c>.</returns>
    [SupportedOSPlatform("windows")]
    private static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!.Value;
    }

    /// <summary>The current user's uid on Linux and other Unix systems.</summary>
    /// <returns>The uid.</returns>
    public static uint UserId() => OperatingSystem.IsWindows() ? 0 : UnixAccounts.UserId();

    /// <summary>
    /// The uid whose socket <see cref="ConnectAsync(AttachInstance, AttachAccount?, TimeSpan, CancellationToken)"/> trusts
    /// on Linux: <see cref="UserId"/>, replaced by tests that make the client see a socket of another user (design
    /// D34).
    /// </summary>
    internal static Func<uint> TrustedUserId { get; set; } = UserId;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);

    /// <summary>The Windows side: a new pipe instance for each client, all with <see cref="PipeSecurity(SecurityIdentifier)"/>.</summary>
    [SupportedOSPlatform("windows")]
    private sealed class PipeListener : AttachListener
    {
        private readonly string _name;
        private readonly PipeSecurity _security;
        private NamedPipeServerStream? _waiting;

        /// <summary>
        /// Creates the pipe's first instance at once, so the pipe exists as soon as the server is started. It must be
        /// the pipe's first instance, so a pipe that exists already (another session with this name, or a squatter) is
        /// never joined.
        /// </summary>
        /// <param name="name">The pipe's name (<see cref="PipeName"/>).</param>
        /// <param name="operators">The operators group's SID; none when null.</param>
        /// <exception cref="IOException">The pipe exists already.</exception>
        public PipeListener(string name, SecurityIdentifier? operators)
        {
            _name = name;
            _security = PipeSecurity(operators);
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

        /// <summary>
        /// Waits for a client on the waiting instance and hands it over; the next client gets a fresh instance.
        /// </summary>
        /// <param name="cancellationToken">Stops the wait.</param>
        /// <returns>The connected instance, owned by the caller.</returns>
        /// <exception cref="ObjectDisposedException">The listener was disposed.</exception>
        /// <exception cref="IOException">A client connected and left before the wait; the next call has a fresh instance.</exception>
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

        /// <summary>Closes the waiting instance, so the pipe goes once the open connections end.</summary>
        /// <returns>A completed task.</returns>
        public override ValueTask DisposeAsync()
        {
            var waiting = _waiting;
            _waiting = null;
            waiting?.Dispose();
            return ValueTask.CompletedTask;
        }

        /// <summary>A new instance of the pipe with its security; later instances join the one created first.</summary>
        /// <param name="first"><see cref="PipeOptions.FirstPipeInstance"/> for the first one, so an existing pipe is never joined.</param>
        /// <returns>The instance, not connected yet.</returns>
        private NamedPipeServerStream Create(PipeOptions first = PipeOptions.None) =>
            NamedPipeServerStreamAcl.Create(
                _name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | first, inBufferSize: 0, outBufferSize: 0, _security);
    }

    /// <summary>
    /// The Linux side: a Unix domain socket in a folder only the user can open, the file itself 0600; with an operators
    /// group, folder 0750 and socket 0660, both given to that group. The folder is shared by the user's apps, so one
    /// that exists already keeps its mode (an app with operators widens it to 0750 and gives it its group): a later app
    /// never locks operators out of an earlier app's socket (design D34).
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private sealed class SocketListener : AttachListener
    {
        private const UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        private const UnixFileMode SocketMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        private const UnixFileMode GroupFolderMode = FolderMode | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        private const UnixFileMode GroupSocketMode = SocketMode | UnixFileMode.GroupRead | UnixFileMode.GroupWrite;

        private readonly string _path;
        private readonly Socket _socket;

        /// <summary>Prepares the folder, removes a socket file nothing listens on, and binds and listens on the socket.</summary>
        /// <param name="path">The socket path (<see cref="SocketPath"/>).</param>
        /// <param name="operators">The operators group's gid; none when null.</param>
        /// <exception cref="IOException">The path is too long, or a socket by that path is in use.</exception>
        /// <exception cref="UnauthorizedAccessException">The folder exists and is not the user's own.</exception>
        public SocketListener(string path, uint? operators)
        {
            CheckSocketPath(path);
            _path = path;
            var folder = Path.GetDirectoryName(path)!;

            // a new folder gets this app's mode; an existing one keeps its own, re-applied so that one which is not the
            // user's own still fails here, and is only ever widened for operators, never tightened (D34)
            var existed = Directory.Exists(folder);
            Directory.CreateDirectory(folder, FolderMode);
            if (operators is { } folderGroup)
                UnixAccounts.SetGroup(folder, folderGroup);
            var mode = operators is null ? FolderMode : GroupFolderMode;
            if (existed)
                mode = File.GetUnixFileMode(folder) | (operators is null ? UnixFileMode.None : GroupFolderMode);
            File.SetUnixFileMode(folder, mode);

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
                if (operators is { } socketGroup)
                    UnixAccounts.SetGroup(path, socketGroup);
                File.SetUnixFileMode(path, operators is null ? SocketMode : GroupSocketMode);
                _socket.Listen();
            }
            catch
            {
                _socket.Dispose();
                throw;
            }
        }

        /// <summary>Waits for the next client on the socket.</summary>
        /// <param name="cancellationToken">Stops the wait.</param>
        /// <returns>The client's connection, owned by the caller.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
        /// <exception cref="ObjectDisposedException">The listener was disposed.</exception>
        public override async Task<Stream> AcceptAsync(CancellationToken cancellationToken)
        {
            var client = await _socket.AcceptAsync(cancellationToken);
            return new NetworkStream(client, ownsSocket: true);
        }

        /// <summary>Closes the socket and removes its file; the folder stays for the user's other apps.</summary>
        /// <returns>A completed task.</returns>
        public override ValueTask DisposeAsync()
        {
            _socket.Dispose();
            File.Delete(_path);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>The server side of an attach pipe (<see cref="AttachEndpoint.Listen(string, int, string?)"/>): accepts one client at a time.</summary>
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

/// <summary>
/// The attach pipe a client connected to is not held by the app's process for this user
/// (<see cref="AttachEndpoint.IsTrusted(Stream, int, uint, AttachAccount?)"/>): nothing was sent to it.
/// </summary>
/// <param name="appName">The app's name.</param>
/// <param name="processId">The pid the client chose.</param>
internal sealed class UntrustedPipeException(string appName, int processId)
    : Exception($"The attach pipe of {appName} (pid {processId}) is not owned by that process; nothing was sent.");