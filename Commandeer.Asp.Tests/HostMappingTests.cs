using Commandeer.Cmd.Attach;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commandeer.Asp.Tests;

/// <summary>
/// Bad attach declarations of a generic host fail at startup (R4, design 6.13): before <c>-p</c> runs a line, before the
/// host runs and before the pipe listens.
/// </summary>
public sealed class HostMappingTests
{
    private string _appName = null!;
    private readonly List<IHost> _hosts = [];

    [SetUp]
    public void SetUp() => _appName = "host-mapping-tests-" + Guid.NewGuid().ToString("N")[..12];

    [TearDown]
    public void TearDown()
    {
        Environment.ExitCode = 0;
        foreach (var host in _hosts)
            host.Dispose();
        _hosts.Clear();
    }

    /// <summary>The test host with a probe hosted service and a type that is not a command mapped.</summary>
    private (IHost Host, ProbeHostedService Probe) BuildWithStringMapped(string[] args)
    {
        var probe = new ProbeHostedService();
        var host = HostTestApp.Build(args, _appName, builder => builder.Services.AddHostedService(_ => probe));
        _hosts.Add(host);
        host.MapAttach<string>();
        return (host, probe);
    }

    [Test]
    public async Task Mapping_a_non_command_fails_before_running()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        string[] process = ["-p", "Count()"];
        var (first, firstProbe) = BuildWithStringMapped(process);
        var processFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => CommandeerHostExtensions.RunOrProcessAsync(first, process, output, error));

        var (second, secondProbe) = BuildWithStringMapped([]);
        var runFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => CommandeerHostExtensions.RunOrProcessAsync(second, [], output, error));

        var (third, _) = BuildWithStringMapped([]);
        var startFailure = Assert.ThrowsAsync<InvalidOperationException>(() => third.StartAsync());
        await Task.Delay(100);

        Assert.Multiple(() =>
        {
            Assert.That(processFailure!.Message, Does.Contain("String"));
            Assert.That(output.ToString(), Is.Empty, "no line ran");
            Assert.That(runFailure!.Message, Is.EqualTo(processFailure.Message));
            Assert.That(secondProbe.Started, Is.False, "the host never ran");
            Assert.That(startFailure!.Message, Is.EqualTo(processFailure.Message));
            Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.False, "the pipe never listened");
            Assert.That(firstProbe.Started, Is.False, "-p starts nothing");
        });
    }

    [Test]
    public void Map_without_add_attach_fails()
    {
        using var host = HostTestApp.Build([], _appName, attach: false);

        var failure = Assert.Throws<InvalidOperationException>(() => host.MapAttach<CountQuery>());

        Assert.That(failure!.Message, Does.Contain("AddAttach()"));
    }
}
