using System.Security.Claims;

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
    private readonly List<Func<ClaimsPrincipal, bool>> _checks = [];

    /// <summary>Creates a mapping without checks; only the <c>MapAttach</c> calls of <see cref="AttachExtensions"/> do.</summary>
    internal AttachRequestBuilder()
    {
    }

    /// <summary>The checks added with <see cref="Require"/>, in order; all of them must pass.</summary>
    internal IReadOnlyList<Func<ClaimsPrincipal, bool>> Checks => _checks;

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
    /// Adds a check the caller (<see cref="ICaller.Principal"/>) must pass before each remote line of this mapping runs:
    /// it runs when that line arrives, for that line's request type only, never once per connection; a caller that fails
    /// it gets <c>Forbidden</c> and the attempt is audited as refused. Several calls add several checks, all of which must
    /// pass. <c>Help()</c> and <c>Exit()</c> need none; a remote <c>Help()</c> runs the checks of every mapped request to
    /// list only what the caller passes.
    /// </summary>
    /// <param name="check">True when the caller may run the mapped requests; a check that throws refuses the caller.</param>
    /// <returns>This mapping, for more checks.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="check"/> is null.</exception>
    public AttachRequestBuilder Require(Func<ClaimsPrincipal, bool> check)
    {
        ArgumentNullException.ThrowIfNull(check);
        _checks.Add(check);
        return this;
    }

    /// <summary>Whether <paramref name="principal"/> passes every check of this mapping.</summary>
    /// <param name="principal">The caller.</param>
    /// <returns>False when a check fails or throws.</returns>
    internal bool Admits(ClaimsPrincipal principal)
    {
        foreach (var check in _checks)
        {
            try
            {
                if (!check(principal))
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
