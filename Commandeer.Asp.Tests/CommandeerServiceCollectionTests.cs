using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;

namespace Commandeer.Asp.Tests;

/// <summary>
/// The alias overload of <c>AddCommandeer</c> (R4, left by H3): a container that is not a <see cref="CommandeerApp"/>
/// gets the aliases <see cref="CommandeerApp.Aliases"/> gives a console app.
/// </summary>
public sealed class CommandeerServiceCollectionTests
{
    [Test]
    public async Task Alias_overload_runs_the_aliased_command()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new HostCounter { Value = 3 });
        services.AddSingleton<HoldGate>();
        services.AddCommandeer(new Dictionary<string, string> { ["Count"] = "c" }, typeof(HostTestApp).Assembly);
        await using var provider = services.BuildServiceProvider();

        await using var session = provider.GetRequiredService<ICommandSessionFactory>().CreateSession();
        var outcome = await session.ExecuteAsync("c()");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Request, Is.InstanceOf<CountQuery>());
            Assert.That(outcome.Result.Value, Is.EqualTo(3));
        });
    }

    [Test]
    public void Alias_overload_rejects_an_unknown_command()
    {
        var aliases = new Dictionary<string, string> { ["Nothing"] = "n" };

        var app = CommandeerApp.CreateBuilder([]);
        app.Aliases["Nothing"] = "n";
        var appFailure = Assert.ThrowsAsync<InvalidOperationException>(() => app.BuildSessionAsync(typeof(HostTestApp).Assembly));

        var failure = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddCommandeer(aliases, typeof(HostTestApp).Assembly));

        Assert.That(failure!.Message, Is.EqualTo(appFailure!.Message));
    }
}
