using System.Security.Claims;
using Commandeer.Cmd.Attach;

namespace Commandeer.Cmd;

/// <summary>
/// What <see cref="AttachExtensions.MapAttach{T}"/>, <see cref="AttachExtensions.MapAttachQueries"/> and
/// <see cref="AttachExtensions.MapAttachAll"/> return: the mapping, to which checks are added, as ASP.NET's
/// <c>RouteHandlerBuilder</c> takes its authorization (design 6.13, D32). A caller reaches a mapped request only when it
/// passes every check of every mapping that covers that request.
/// </summary>
/// <example>
/// <code>
/// app.MapAttach&lt;ReindexCommand&gt;().Require(caller =&gt; caller.IsInRole("ops"));
/// app.MapAttachAll().Require(AttachChecks.SameUser);
/// </code>
/// </example>
public sealed class AttachRequestBuilder
{
    private readonly List<Func<ClaimsPrincipal, Task<bool>>> _checks = [];

    /// <summary>Creates a mapping without checks; only the <c>MapAttach</c> calls of <see cref="AttachExtensions"/> do.</summary>
    internal AttachRequestBuilder()
    {
    }

    /// <summary>
    /// The root services of the generic host whose <c>MapAttach</c> call made this mapping, set by
    /// <c>Commandeer.Asp</c>; null for a console app's mapping (<see cref="AttachExtensions"/>). <c>Commandeer.Asp</c>'s
    /// <c>RequireAuthorization</c> reads the app's authorization policies from them.
    /// </summary>
    internal IServiceProvider? Services { get; init; }

    /// <summary>
    /// The call that made this mapping as the app wrote it, such as <c>MapAttach&lt;CountQuery&gt;()</c>,
    /// <c>MapAttachQueries()</c> or <c>MapAttachAll()</c>, for the messages of a bad declaration; set with
    /// <see cref="Services"/> by <c>Commandeer.Asp</c>, null for a console app's mapping.
    /// </summary>
    internal string? Declaration { get; init; }

    /// <summary>
    /// The setup of the generic host whose <c>MapAttach</c> call made this mapping, set with <see cref="Services"/> by
    /// <c>Commandeer.Asp</c>: once the host's startup check has sealed it (<see cref="AttachSetup.Seal"/>),
    /// <see cref="Require"/> and <see cref="RequireAsync"/> throw. Null for a console app's mapping, which never seals.
    /// </summary>
    internal AttachSetup? Setup { get; init; }

    /// <summary>
    /// Adds a check the caller (<see cref="ICaller.Principal"/>) must pass before each remote line of this mapping runs:
    /// it runs when that line arrives, for that line's request type only, never once per connection; a caller that fails
    /// it gets <c>Forbidden</c> and the attempt is audited as refused. Several calls add several checks, all of which must
    /// pass. These checks and the asynchronous ones (<c>Commandeer.Asp</c>'s <c>RequireAuthorization</c>) share one list
    /// and run in the order they were added, stopping at the first that fails. <c>Help()</c> and <c>Exit()</c> need none;
    /// a remote <c>Help()</c> runs the checks of every mapped request to list only what the caller passes. On a generic
    /// host's mapping, call it before the host runs: a later call throws.
    /// </summary>
    /// <param name="check">True when the caller may run the mapped requests; a check that throws refuses the caller.</param>
    /// <returns>This mapping, for more checks.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="check"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The mapping is a generic host's and the call comes after <c>RunOrProcessAsync</c> or the host's start began
    /// checking the mappings; the mapping gains no check.
    /// </exception>
    public AttachRequestBuilder Require(Func<ClaimsPrincipal, bool> check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return Add(principal => Task.FromResult(check(principal)));
    }

    /// <summary>
    /// Adds an asynchronous check, as <see cref="Require"/> adds a synchronous one: it is awaited when a line of this
    /// mapping arrives, in the order the checks were added, so a check that waits for I/O (<c>Commandeer.Asp</c>'s
    /// <c>RequireAuthorization</c>, which awaits the app's policies) holds no thread meanwhile (design D35).
    /// </summary>
    /// <param name="check">
    /// Completes with true when the caller may run the mapped requests; a check that throws, or whose task faults or is
    /// cancelled, refuses the caller.
    /// </param>
    /// <returns>This mapping, for more checks.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="check"/> is null.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="Require"/>, after a host's startup check.</exception>
    internal AttachRequestBuilder RequireAsync(Func<ClaimsPrincipal, Task<bool>> check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return Add(check);
    }

    /// <summary>
    /// Adds <paramref name="check"/> to the one ordered list, through the host's setup when there is one, so a sealed
    /// mapping gains nothing (<see cref="AttachSetup.AddBeforeSeal"/>).
    /// </summary>
    /// <param name="check">The check.</param>
    /// <returns>This mapping.</returns>
    /// <exception cref="InvalidOperationException">The host's setup is sealed.</exception>
    private AttachRequestBuilder Add(Func<ClaimsPrincipal, Task<bool>> check)
    {
        if (Setup is null)
            _checks.Add(check);
        else
            Setup.AddBeforeSeal("Require", $"{Declaration}.Require", () => _checks.Add(check));

        return this;
    }

    /// <summary>
    /// Whether <paramref name="principal"/> passes every check of this mapping, awaiting each in the order it was added
    /// (<see cref="Require"/>, <see cref="RequireAsync"/>) and stopping at the first that fails.
    /// </summary>
    /// <param name="principal">The caller.</param>
    /// <returns>A task that completes with false when a check fails, throws, or its task faults or is cancelled.</returns>
    internal async Task<bool> AdmitsAsync(ClaimsPrincipal principal)
    {
        foreach (var check in _checks)
        {
            try
            {
                if (!await check(principal))
                    return false;
            }
            catch (Exception)
            {
                // a check that cannot decide refuses: nothing runs on a fault of the app's own check
                return false;
            }
        }

        return true;
    }
}
