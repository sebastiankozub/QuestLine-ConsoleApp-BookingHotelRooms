using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Principal;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// Reads who is on the other end of an accepted attach connection, from the pipe itself (design 6.13, D32): on Windows
/// the client's <see cref="WindowsIdentity"/> (by impersonating it for a moment), a <see cref="WindowsPrincipal"/> whose
/// groups are its roles; on Linux the peer's uid and groups (<see cref="UnixAccounts"/>). A caller that cannot be read
/// is anonymous, and the server refuses it.
/// </summary>
internal static class AttachCaller
{
    /// <summary>The caller of a connection the listener accepted.</summary>
    /// <param name="stream">The connection: a <see cref="NamedPipeServerStream"/> on Windows, a <see cref="NetworkStream"/> over a Unix socket elsewhere.</param>
    /// <returns>The caller; null when it is anonymous or cannot be read.</returns>
    public static ClaimsPrincipal? Read(Stream stream)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return stream is NamedPipeServerStream pipe ? ReadWindows(pipe) : null;

            if (stream is NetworkStream network && UnixAccounts.PeerCredentials(network.Socket) is { } peer)
                return UnixAccounts.Principal(peer.Uid, peer.Gid);

            return null;
        }
        catch (Exception)
        {
            // an identity that cannot be read is no identity: the caller is refused as anonymous
            return null;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static WindowsPrincipal? ReadWindows(NamedPipeServerStream pipe)
    {
        WindowsIdentity? identity = null;
        pipe.RunAsClient(() => identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate));

        if (identity is null || identity.IsAnonymous || !identity.IsAuthenticated || identity.User is null)
        {
            identity?.Dispose();
            return null;
        }

        return new WindowsPrincipal(identity);
    }
}
