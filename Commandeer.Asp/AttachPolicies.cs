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
/// <see cref="AttachHostedService"/> before the pipe listens.
/// </summary>
internal sealed class AttachPolicies
{
    private readonly object _lock = new();
    private readonly List<(string Declaration, string PolicyName)> _required = [];

    /// <summary>
    /// Records that the mapping <paramref name="declaration"/> requires the policy <paramref name="policyName"/>.
    /// </summary>
    /// <param name="declaration">The call that made the mapping, such as <c>MapAttach&lt;CountQuery&gt;()</c>.</param>
    /// <param name="policyName">The policy's name, not blank.</param>
    public void Add(string declaration, string policyName)
    {
        lock (_lock)
            _required.Add((declaration, policyName));
    }

    /// <summary>
    /// Asks the app's <see cref="IAuthorizationPolicyProvider"/> for every recorded policy name, in the order they were
    /// required, and throws for the first one it does not know.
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
            required = [.. _required];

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
