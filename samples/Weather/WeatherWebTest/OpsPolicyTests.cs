using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace WeatherWebTest;

/// <summary>The app's <c>Ops</c> policy takes its role from <c>Weather:OpsRole</c> (slice W1, row 6, design D35).</summary>
public sealed class OpsPolicyTests
{
    [Test]
    public async Task Ops_policy_follows_Weather_OpsRole()
    {
        // one app at a time: both would take this process's pipe name
        bool defaultOps, defaultNightOps, configuredNightOps, configuredOps;
        using (var byDefault = new WeatherWebApp())
        {
            defaultOps = await PassesAsync(byDefault, "ops");
            defaultNightOps = await PassesAsync(byDefault, "night-ops");
        }

        using (var configured = new WeatherWebApp(new Dictionary<string, string> { ["Weather:OpsRole"] = "night-ops" }))
        {
            configuredNightOps = await PassesAsync(configured, "night-ops");
            configuredOps = await PassesAsync(configured, "ops");
        }

        Assert.Multiple(() =>
        {
            Assert.That(defaultOps, Is.True, "ops by default");
            Assert.That(defaultNightOps, Is.False, "night-ops by default");
            Assert.That(configuredNightOps, Is.True, "night-ops when configured");
            Assert.That(configuredOps, Is.False, "ops when night-ops is configured");
        });
    }

    private static async Task<bool> PassesAsync(WeatherWebApp app, string role)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "someone"), new Claim(ClaimTypes.Role, role)], authenticationType: "test"));
        var result = await app.Services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, "Ops");
        return result.Succeeded;
    }
}
