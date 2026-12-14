using System.Security.Claims;

namespace Commandeer.Cmd;

/// <summary>
/// Who sent the line a handler is running (design 6.13, D32): for a line that came through the attach pipe the caller
/// read from the pipe itself, for a line typed at the prompt, in a form or run with <c>-p</c> the process's own OS
/// user. A handler takes it in its constructor; it rarely needs it, since the checks given with
/// <see cref="AttachRequestBuilder.Require"/> run before a remote line reaches the session. The remote caller flows with
/// the line's async context, so a task or timer a handler starts during a remote line keeps seeing that caller after the
/// line ended (on Windows its identity is released when the connection closes).
/// </summary>
public interface ICaller
{
    /// <summary>
    /// The caller: on Windows a <see cref="System.Security.Principal.WindowsPrincipal"/> whose groups are its roles; on
    /// Linux a principal with the user's name, its uid as <see cref="ClaimTypes.NameIdentifier"/> and a
    /// <see cref="ClaimTypes.Role"/> claim per group name.
    /// </summary>
    ClaimsPrincipal Principal { get; }

    /// <summary>True for a line that came through the attach pipe; false for a line of the app's own process.</summary>
    bool IsRemote { get; }
}
