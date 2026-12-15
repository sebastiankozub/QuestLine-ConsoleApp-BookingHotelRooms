using System.Security.Claims;
using Commandeer.Cmd;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commandeer.Asp;

/// <summary>
/// Guards what a generic-host or ASP.NET app's attach pipe reaches with the same named authorization policies its
/// endpoints use (design 6.13, D35): <c>host.MapAttach&lt;T&gt;().RequireAuthorization("Ops")</c>. The policies are the
/// app's own, registered with <c>AddAuthorization</c> (or <c>AddAuthorizationCore</c>) and run through
/// <see cref="IAuthorizationService"/> with the caller's <see cref="ClaimsPrincipal"/> (<see cref="ICaller.Principal"/>).
/// </summary>
/// <example>
/// <code>
/// builder.Services.AddAuthorization(o =&gt; o.AddPolicy("Ops", p =&gt; p.RequireRole("ops")));
/// builder.Services.AddCommandeer(typeof(AddReadingCommand).Assembly).AddAttach();
/// var app = builder.Build();
/// app.MapAttach&lt;ForecastQuery&gt;();
/// app.MapAttach&lt;AddReadingCommand&gt;().RequireAuthorization("Ops");
/// await app.RunOrProcessAsync(args);
/// </code>
/// </example>
public static class AttachAuthorizationExtensions
{
    /// <summary>
    /// Adds a check to a host's mapping (<see cref="CommandeerHostExtensions.MapAttach{T}"/>,
    /// <see cref="CommandeerHostExtensions.MapAttachQueries"/>, <see cref="CommandeerHostExtensions.MapAttachAll"/>):
    /// the caller must pass every named policy, through the app's <see cref="IAuthorizationService"/>, before each remote
    /// line of the mapping runs; with no name, the default policy (an authenticated caller), as ASP.NET's
    /// <c>RequireAuthorization()</c>. A caller that fails one, or whose policy throws, gets <c>Forbidden</c> (exit 1) and
    /// is audited as refused, as with <see cref="AttachRequestBuilder.Require"/>, which it combines with; a remote
    /// <c>Help()</c> lists only what the caller passes. The policies are awaited, so a policy waiting for I/O holds no
    /// thread. A name the app did not register stops the app at startup:
    /// <see cref="CommandeerHostExtensions.RunOrProcessAsync(IHost, string[])"/> and the host's start throw an
    /// <see cref="InvalidOperationException"/> before any line runs or the pipe listens. So call it before either: a later
    /// call throws.
    /// </summary>
    /// <param name="builder">A mapping made on a host with <c>AddAttach()</c>.</param>
    /// <param name="policyNames">
    /// The names of the app's policies, all of which must pass; none for the default policy.
    /// </param>
    /// <returns><paramref name="builder"/>, for more checks.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="builder"/> or <paramref name="policyNames"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">A policy name is null, empty or white space.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="builder"/> is a console app's mapping (<see cref="AttachExtensions.MapAttach{T}"/>), which has no
    /// container to hold policies: such an app uses <see cref="AttachRequestBuilder.Require"/>. Or the call comes after
    /// <see cref="CommandeerHostExtensions.RunOrProcessAsync(IHost, string[])"/> or the host's start began checking the
    /// policy names; the mapping gains no check.
    /// </exception>
    public static AttachRequestBuilder RequireAuthorization(this AttachRequestBuilder builder, params string[] policyNames)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(policyNames);

        if (policyNames.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("A policy name cannot be null, empty or white space.", nameof(policyNames));

        if (builder is not { Services: { } services, Declaration: { } declaration, Setup: { } setup })
            throw new InvalidOperationException(
                "RequireAuthorization needs a host's mapping: call services.AddAttach() and map with host.MapAttach<T>(). "
                + "A console app's mapping takes .Require(...) instead.");

        // the names and the check in one step under the seal: a call racing the start adds neither (F25)
        string[] names = [.. policyNames];
        var policies = services.GetRequiredService<AttachPolicies>();
        setup.AddBeforeSeal(() => AttachPolicies.LateMessage(declaration), () =>
        {
            policies.Add(declaration, names);
            builder.AddUnsealed(caller => PassesAsync(services, caller, names));
        });

        return builder;
    }

    /// <summary>
    /// Whether <paramref name="caller"/> passes every policy in <paramref name="names"/>, in order, or the default policy
    /// when there is none, awaiting <see cref="IAuthorizationService.AuthorizeAsync(ClaimsPrincipal, object?, string)"/>
    /// (design D35): the check <see cref="AttachRequestBuilder.RequireAsync"/> adds.
    /// </summary>
    /// <param name="services">The host's root services.</param>
    /// <param name="caller">The caller of the line.</param>
    /// <param name="names">The policy names; empty for the default policy.</param>
    /// <returns>A task that completes with true when every policy succeeds.</returns>
    /// <exception cref="InvalidOperationException">A policy is not registered (startup checks this first).</exception>
    private static async Task<bool> PassesAsync(IServiceProvider services, ClaimsPrincipal caller, string[] names)
    {
        var authorization = services.GetRequiredService<IAuthorizationService>();

        if (names.Length == 0)
        {
            var policy = await services.GetRequiredService<IAuthorizationPolicyProvider>().GetDefaultPolicyAsync();
            return (await authorization.AuthorizeAsync(caller, policy)).Succeeded;
        }

        foreach (var name in names)
        {
            if (!(await authorization.AuthorizeAsync(caller, name)).Succeeded)
                return false;
        }

        return true;
    }
}
