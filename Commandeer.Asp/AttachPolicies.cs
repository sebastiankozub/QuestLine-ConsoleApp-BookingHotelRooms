using Commandeer.Cmd;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commandeer.Asp;

/// <summary>
/// The policy names each mapping of a generic host's attach pipe asked for with
/// <see cref="AttachAuthorizationExtensions.RequireAuthorization"/>, a singleton registered by
/// <see cref="AttachServiceCollectionExtensions.AddAttach"/>. <see cref="CheckAsync"/> stops the app at startup when one
/// of them names no policy the app registered (design D35):
/// <see cref="CommandeerHostExtensions.RunOrProcessAsync(IHost, string[])"/> calls it before either branch, and
/// <see cref="AttachHostedService"/> before the pipe listens. Once the first check has begun the names are locked: a
/// later <see cref="Add"/> could no longer be checked, so it throws at the call instead.
/// </summary>
internal sealed class AttachPolicies
{
    private readonly object _lock = new();
    private readonly List<(string Declaration, string PolicyName)> _required = [];

    /// <summary>Set when <see cref="CheckAsync"/> first takes the names: from then on <see cref="Add"/> throws.</summary>
    private bool _checked;

    /// <summary>
    /// Records that the mapping <paramref name="declaration"/> requires the policies <paramref name="policyNames"/>, or
    /// the default policy when there is none; refuses once <see cref="CheckAsync"/> has begun, also for no name, since a
    /// call that late adds a check the running app never declared at startup.
    /// </summary>
    /// <param name="declaration">The call that made the mapping, such as <c>MapAttach&lt;CountQuery&gt;()</c>.</param>
    /// <param name="policyNames">The policies' names, none blank; empty for the default policy.</param>
    /// <exception cref="InvalidOperationException">
    /// <see cref="CheckAsync"/> has begun: "RequireAuthorization must be called before the host runs: its policy names
    /// are checked when RunOrProcessAsync or the host's start begins (&lt;declaration&gt;.RequireAuthorization)."
    /// </exception>
    public void Add(string declaration, IReadOnlyCollection<string> policyNames)
    {
        lock (_lock)
        {
            if (_checked)
                throw new InvalidOperationException(LateMessage(declaration));

            foreach (var policyName in policyNames)
                _required.Add((declaration, policyName));
        }
    }

    /// <summary>
    /// The message of a <see cref="AttachAuthorizationExtensions.RequireAuthorization"/> too late to be checked: after
    /// <see cref="CheckAsync"/> has begun, or after the host's setup was sealed for its start (F23, F25).
    /// </summary>
    /// <param name="declaration">The call that made the mapping, such as <c>MapAttach&lt;CountQuery&gt;()</c>.</param>
    /// <returns>
    /// "RequireAuthorization must be called before the host runs: its policy names are checked when RunOrProcessAsync or
    /// the host's start begins (&lt;declaration&gt;.RequireAuthorization)."
    /// </returns>
    public static string LateMessage(string declaration) =>
        "RequireAuthorization must be called before the host runs: its policy names are checked when "
        + $"RunOrProcessAsync or the host's start begins ({declaration}.RequireAuthorization).";

    /// <summary>
    /// Asks the app's <see cref="IAuthorizationPolicyProvider"/> for every recorded policy name, in the order they were
    /// required, and throws for the first one it does not know. Locks the names first: <see cref="Add"/> throws from
    /// then on, also when this check throws. Runs again for each caller (the <c>-p</c> run, then the host's start).
    /// </summary>
    /// <param name="services">The host's root services, with <c>AddAuthorizationCore()</c> called on them.</param>
    /// <returns>A task that completes when every name is known.</returns>
    /// <exception cref="InvalidOperationException">
    /// A required policy is not registered: "No authorization policy named '&lt;name&gt;' is registered
    /// (&lt;declaration&gt;.RequireAuthorization)."
    /// </exception>
    public async Task CheckAsync(IServiceProvider services)
    {
        List<(string Declaration, string PolicyName)> required;
        lock (_lock)
        {
            _checked = true;
            required = [.. _required];
        }

        if (required.Count == 0)
            return;

        var provider = services.GetRequiredService<IAuthorizationPolicyProvider>();
        foreach (var (declaration, policyName) in required)
        {
            if (await provider.GetPolicyAsync(policyName) is null)
                throw new InvalidOperationException(
                    $"No authorization policy named '{policyName}' is registered ({declaration}.RequireAuthorization).");
        }
    }
}
