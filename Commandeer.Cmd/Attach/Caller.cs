using System.Security.Claims;
using System.Security.Principal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The <see cref="ICaller"/> handlers get (design D32): the remote caller while <see cref="AttachServer"/> runs a line
/// for it (<see cref="Current"/>, set around that line only), otherwise the process's own user
/// (<see cref="Local"/>).
/// </summary>
/// <param name="Principal">The caller.</param>
/// <param name="IsRemote">True for a caller read from the attach pipe.</param>
internal sealed record Caller(ClaimsPrincipal Principal, bool IsRemote) : ICaller
{
    private static readonly AsyncLocal<Caller?> Remote = new();

    private static readonly Lazy<Caller> Own = new(() => new Caller(OwnPrincipal(), IsRemote: false));

    /// <summary>The process's own OS user, for lines typed at the prompt, in a form or run with <c>-p</c>.</summary>
    public static Caller Local => Own.Value;

    /// <summary>
    /// The remote caller of the line running in this async flow; null outside such a line. Set by
    /// <see cref="AttachServer"/> inside the async method that runs the line, so it ends with that method.
    /// </summary>
    public static Caller? Current
    {
        get => Remote.Value;
        set => Remote.Value = value;
    }

    /// <summary>Registers <see cref="ICaller"/> in an app's services, once: the remote caller of the running line, or <see cref="Local"/>.</summary>
    /// <param name="services">The app's services.</param>
    public static void Register(IServiceCollection services) =>
        services.TryAddTransient<ICaller>(_ => Current ?? Local);

    /// <summary>
    /// The key <see cref="AttachChecks.SameUser"/> compares: the process user's SID on Windows, its uid elsewhere.
    /// </summary>
    /// <returns>The SID or uid as text.</returns>
    public static string OwnUserKey()
    {
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User!.Value;
        }

        return UnixAccounts.UserId().ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // a WindowsPrincipal of the process's token, or the uid's principal with its groups
    private static ClaimsPrincipal OwnPrincipal() =>
        OperatingSystem.IsWindows()
            ? new WindowsPrincipal(WindowsIdentity.GetCurrent())
            : UnixAccounts.Principal(UnixAccounts.UserId(), UnixAccounts.GroupId());
}
