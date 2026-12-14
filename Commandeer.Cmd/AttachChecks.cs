using System.Security.Claims;
using Commandeer.Cmd.Attach;

namespace Commandeer.Cmd;

/// <summary>
/// Ready-made checks for <see cref="AttachRequestBuilder.Require"/> (design D32), such as
/// <c>app.MapAttachAll().Require(AttachChecks.SameUser)</c>.
/// </summary>
public static class AttachChecks
{
    /// <summary>
    /// Admits only a caller of the app's own account: on Windows a principal whose user SID
    /// (<see cref="ClaimTypes.PrimarySid"/>) is the process's, on Linux one whose uid
    /// (<see cref="ClaimTypes.NameIdentifier"/>) is the process's. An unauthenticated principal is refused.
    /// </summary>
    /// <param name="principal">The caller, as <see cref="ICaller.Principal"/> gives it.</param>
    /// <returns>True for the app's own account; false otherwise, and for null.</returns>
    public static bool SameUser(ClaimsPrincipal principal)
    {
        if (principal?.Identity is not { IsAuthenticated: true })
            return false;

        var own = Caller.OwnUserKey();
        var claimType = OperatingSystem.IsWindows() ? ClaimTypes.PrimarySid : ClaimTypes.NameIdentifier;

        return principal.Claims.Any(claim => claim.Type == claimType
            && string.Equals(claim.Value, own, StringComparison.OrdinalIgnoreCase));
    }
}
