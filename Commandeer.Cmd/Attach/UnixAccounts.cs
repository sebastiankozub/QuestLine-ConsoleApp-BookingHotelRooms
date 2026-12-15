using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Claims;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// Users, groups and socket peers on Linux, through libc (design D32, no package): the peer of a Unix socket
/// (<c>SO_PEERCRED</c>), a uid's name and groups (<c>getpwuid_r</c>, <c>getgrouplist</c>, <c>getgrgid_r</c>), a user by
/// name (<c>getpwnam_r</c>), a group by name (<c>getgrnam_r</c>) and a file's group (<c>chown</c>).
/// </summary>
[UnsupportedOSPlatform("windows")]
internal static class UnixAccounts
{
    /// <summary>The authentication type of a principal read from a socket peer or the process itself.</summary>
    public const string AuthenticationType = "UnixPeer";

    private const int SolSocket = 1;
    private const int SoPeerCred = 17;
    private const int Erange = 34;
    private const int MaxBuffer = 1024 * 1024;

    /// <summary>The credentials of a Unix socket's peer: its process id, uid and primary gid.</summary>
    /// <param name="socket">A connected Unix domain socket.</param>
    /// <returns>The peer's pid, uid and gid; null when the system gives none (not Linux).</returns>
    public static (int Pid, uint Uid, uint Gid)? PeerCredentials(Socket socket)
    {
        if (!OperatingSystem.IsLinux())
            return null;

        Span<byte> ucred = stackalloc byte[12];
        var length = socket.GetRawSocketOption(SolSocket, SoPeerCred, ucred);
        if (length < 12)
            return null;

        return (BitConverter.ToInt32(ucred[..4]), BitConverter.ToUInt32(ucred[4..8]), BitConverter.ToUInt32(ucred[8..12]));
    }

    /// <summary>The process's own uid.</summary>
    /// <returns>The uid.</returns>
    public static uint UserId() => getuid();

    /// <summary>The process's own primary gid.</summary>
    /// <returns>The gid.</returns>
    public static uint GroupId() => getgid();

    /// <summary>
    /// The principal of a uid: its user name as <see cref="ClaimTypes.Name"/> (the uid when it has none), the uid as
    /// <see cref="ClaimTypes.NameIdentifier"/>, and a <see cref="ClaimTypes.Role"/> claim per group name, the primary
    /// group first and then the others the user belongs to (<c>getgrouplist</c>).
    /// </summary>
    /// <param name="uid">The user's uid.</param>
    /// <param name="gid">The user's primary gid, as the peer's credentials give it.</param>
    /// <returns>An authenticated principal whose roles are the group names.</returns>
    public static ClaimsPrincipal Principal(uint uid, uint gid)
    {
        var name = UserName(uid);
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, name ?? uid.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(ClaimTypes.NameIdentifier, uid.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };

        var groups = new List<uint> { gid };
        if (name is not null)
            groups.AddRange(GroupList(name, gid));

        foreach (var group in groups.Distinct())
        {
            if (GroupName(group) is { } groupName)
                claims.Add(new Claim(ClaimTypes.Role, groupName));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, AuthenticationType, ClaimTypes.Name, ClaimTypes.Role));
    }

    /// <summary>The uid of a user name, for the app account the <c>-r</c> client trusts (R11).</summary>
    /// <param name="name">The user's name.</param>
    /// <returns>Its uid; null when the system knows no such user.</returns>
    public static uint? UserId(string name)
    {
        uint? uid = null;
        WithBuffer((record, buffer, size) =>
        {
            var error = getpwnam_r(name, record, buffer, size, out var result);
            if (error == 0 && result != IntPtr.Zero)
                uid = (uint)Marshal.ReadInt32(result, 2 * IntPtr.Size);
            return error;
        });
        return uid;
    }

    /// <summary>The gid of a group name.</summary>
    /// <param name="name">The group's name.</param>
    /// <returns>Its gid; null when the system knows no such group.</returns>
    public static uint? GroupId(string name)
    {
        uint? gid = null;
        WithBuffer((record, buffer, size) =>
        {
            var error = getgrnam_r(name, record, buffer, size, out var result);
            if (error == 0 && result != IntPtr.Zero)
                gid = (uint)Marshal.ReadInt32(result, 2 * IntPtr.Size);
            return error;
        });
        return gid;
    }

    /// <summary>Gives a file or folder to a group, leaving its owner.</summary>
    /// <param name="path">The file or folder.</param>
    /// <param name="gid">The group's gid.</param>
    /// <exception cref="IOException">The system refused, for example because the user is not in the group.</exception>
    public static void SetGroup(string path, uint gid)
    {
        if (chown(path, uint.MaxValue, gid) != 0)
            throw new IOException($"The group of '{path}' cannot be set to gid {gid} (errno {Marshal.GetLastPInvokeError()}).");
    }

    /// <summary>The name of a uid.</summary>
    /// <param name="uid">The uid.</param>
    /// <returns>Its name; null when it has none.</returns>
    public static string? UserName(uint uid)
    {
        string? name = null;
        WithBuffer((record, buffer, size) =>
        {
            var error = getpwuid_r(uid, record, buffer, size, out var result);
            if (error == 0 && result != IntPtr.Zero)
                name = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(result));
            return error;
        });
        return name;
    }

    /// <summary>The name of a gid.</summary>
    /// <param name="gid">The gid.</param>
    /// <returns>Its name; null when it has none.</returns>
    public static string? GroupName(uint gid)
    {
        string? name = null;
        WithBuffer((record, buffer, size) =>
        {
            var error = getgrgid_r(gid, record, buffer, size, out var result);
            if (error == 0 && result != IntPtr.Zero)
                name = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(result));
            return error;
        });
        return name;
    }

    // the gids of the groups a user belongs to, its primary group included
    private static uint[] GroupList(string user, uint gid)
    {
        var count = 32;
        while (count <= 65536)
        {
            var groups = new uint[count];
            var found = count;
            if (getgrouplist(user, gid, groups, ref found) >= 0)
                return groups[..Math.Min(found, count)];

            // too small: found says how many there are
            count = Math.Max(found, count * 2);
        }

        return [];
    }

    // calls a *_r function with a record and a buffer, growing the buffer while it answers ERANGE
    private static void WithBuffer(Func<IntPtr, IntPtr, nint, int> call)
    {
        var record = Marshal.AllocHGlobal(256);
        try
        {
            for (var size = 16 * 1024; size <= MaxBuffer; size *= 2)
            {
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    if (call(record, buffer, size) != Erange)
                        return;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(record);
        }
    }

    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint getuid();

    [DllImport("libc", EntryPoint = "getgid")]
    private static extern uint getgid();

    [DllImport("libc", EntryPoint = "getpwuid_r")]
    private static extern int getpwuid_r(uint uid, IntPtr pwd, IntPtr buffer, nint size, out IntPtr result);

    [DllImport("libc", EntryPoint = "getpwnam_r")]
    private static extern int getpwnam_r(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr pwd, IntPtr buffer, nint size, out IntPtr result);

    [DllImport("libc", EntryPoint = "getgrgid_r")]
    private static extern int getgrgid_r(uint gid, IntPtr grp, IntPtr buffer, nint size, out IntPtr result);

    [DllImport("libc", EntryPoint = "getgrnam_r")]
    private static extern int getgrnam_r(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr grp, IntPtr buffer, nint size, out IntPtr result);

    [DllImport("libc", EntryPoint = "getgrouplist")]
    private static extern int getgrouplist(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string user, uint group, [Out] uint[] groups, ref int count);

    [DllImport("libc", EntryPoint = "chown", SetLastError = true)]
    private static extern int chown([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint owner, uint group);
}
