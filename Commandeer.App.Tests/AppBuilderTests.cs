using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Commandeer.App.Tests;

/// <summary>
/// <see cref="AppBuilder"/> on its own (N2, design D50): the app's startup arguments, and
/// <see cref="AppBuilder.BuildAsync"/> building the services once and running the <see cref="AppBuilder.OnStart"/>
/// actions.
/// </summary>
public sealed class AppBuilderTests
{
    /// <summary>A service the startup actions resolve.</summary>
    private sealed class Store;

    /// <summary>A service that records being disposed.</summary>
    private sealed class DisposableStore : IDisposable
    {
        /// <summary>Whether <see cref="Dispose"/> ran.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc />
        public void Dispose() => Disposed = true;
    }

    private List<string> _ran = null!;

    [SetUp]
    public void SetUp() => _ran = [];

    [Test]
    public void RequiredArgument_reads_the_app_arguments()
    {
        var app = AppBuilder.Create(["--nights", "3", "-p", "X()", "--script", "f.cmdr", "--output", "json"]);

        Assert.That(app.RequiredArgument("nights"), Is.EqualTo("3"));
    }

    [Test]
    public void RequiredArgument_missing_throws()
    {
        var app = AppBuilder.Create(["--nights", "3", "-p", "X()", "--script", "f.cmdr", "--output", "json"]);

        Assert.That(() => app.RequiredArgument("hotels"),
            Throws.ArgumentException.With.Message.EqualTo("Missing required argument --hotels <value>."));
    }

    [Test]
    public async Task BuildAsync_runs_OnStart_once_and_returns_the_provider()
    {
        var app = AppBuilder.Create([]);
        app.Services.AddSingleton<Store>();
        Store? first = null, second = null;
        app.OnStart(services =>
        {
            _ran.Add("first");
            first = services.GetRequiredService<Store>();
            return Task.CompletedTask;
        });
        app.OnStart(services =>
        {
            _ran.Add("second");
            second = services.GetRequiredService<Store>();
            return Task.CompletedTask;
        });

        await using var provider = await app.BuildAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_ran, Is.EqualTo(new[] { "first", "second" }));
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.SameAs(first));
            Assert.That(provider.GetRequiredService<Store>(), Is.SameAs(first));
        });
    }

    [Test]
    public async Task BuildAsync_twice_throws()
    {
        var app = AppBuilder.Create([]);
        app.OnStart(_ =>
        {
            _ran.Add("start");
            return Task.CompletedTask;
        });
        await using var provider = await app.BuildAsync();

        Assert.That(async () => await app.BuildAsync(), Throws.InvalidOperationException);
        Assert.That(_ran, Is.EqualTo(new[] { "start" }));
    }

    [Test]
    public void BuildAsync_disposes_the_provider_when_OnStart_fails()
    {
        var app = AppBuilder.Create([]);
        app.Services.AddSingleton<DisposableStore>();
        DisposableStore? store = null;
        var failure = new InvalidOperationException("loading failed");
        app.OnStart(services =>
        {
            store = services.GetRequiredService<DisposableStore>();
            return Task.CompletedTask;
        });
        app.OnStart(_ => throw failure);

        Assert.Multiple(() =>
        {
            Assert.That(async () => await app.BuildAsync(), Throws.Exception.SameAs(failure));
            Assert.That(store, Is.Not.Null);
            Assert.That(store!.Disposed, Is.True);
        });
    }

    [Test]
    public void Apps_cannot_derive_from_AppBuilder()
    {
        var reachable = typeof(AppBuilder)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(c => c.IsPublic || c.IsFamily || c.IsFamilyOrAssembly);

        Assert.That(reachable, Is.Empty);
    }
}
