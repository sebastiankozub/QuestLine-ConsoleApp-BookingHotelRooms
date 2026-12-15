using System.Text.Json;
using Commandeer.Cmd;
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
    public void Mapping_a_non_command_fails_before_running()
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

    /// <summary>
    /// The <c>-r</c> client against this process's pipe: its exit code and its reply's error code, if any.
    /// </summary>
    private async Task<(int Code, string? Error)> RemoteAsync(string line)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] args = ["-r", line, "--pid", Environment.ProcessId.ToString()];
        var code = await CommandeerAttach.RunClientAsync(args, o => o.AppName = _appName, TextReader.Null, output, error)
            .WaitAsync(Wait.Patience);
        var reply = output.ToString();
        if (string.IsNullOrWhiteSpace(reply))
            throw new AssertionException($"The client wrote no reply (exit code {code}); stderr: '{error.ToString().Trim()}'.");

        var root = JsonDocument.Parse(reply).RootElement;
        return (code!.Value, root.TryGetProperty("error", out var failure) ? failure.GetProperty("code").GetString() : null);
    }

    [Test]
    public async Task Late_mapping_fails_at_the_call()
    {
        var host = HostTestApp.Build([], _appName);
        _hosts.Add(host);
        await host.StartAsync();

        string[] process = ["-p", "Count()"];
        var processed = HostTestApp.Build(process, _appName + "-p");
        _hosts.Add(processed);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var processCode = await CommandeerHostExtensions.RunOrProcessAsync(processed, process, output, error)
            .WaitAsync(Wait.Patience);

        try
        {
            var late = Assert.Throws<InvalidOperationException>(() => host.MapAttach<NoteCommand>());
            var lateQueries = Assert.Throws<InvalidOperationException>(() => processed.MapAttachQueries());
            var (code, failure) = await RemoteAsync("Note(x)");

            Assert.Multiple(() =>
            {
                Assert.That(late!.Message, Is.EqualTo(
                    "MapAttach must be called before the host runs: the mappings are checked when RunOrProcessAsync or "
                    + "the host's start begins (MapAttach<NoteCommand>())."));
                Assert.That(processCode, Is.EqualTo(0), "the -p run itself");
                Assert.That(lateQueries!.Message, Is.EqualTo(
                    "MapAttach must be called before the host runs: the mappings are checked when RunOrProcessAsync or "
                    + "the host's start begins (MapAttachQueries())."));
                Assert.That(code, Is.EqualTo(2));
                Assert.That(failure, Is.EqualTo("UnknownCommand"), "nothing was mapped");
            });
        }
        finally
        {
            await host.StopAsync().WaitAsync(Wait.Patience);
        }
    }

    [Test]
    public async Task Late_require_fails_at_the_call()
    {
        var host = HostTestApp.Build([], _appName);
        _hosts.Add(host);
        var mapping = host.MapAttach<CountQuery>();
        await host.StartAsync();

        try
        {
            var late = Assert.Throws<InvalidOperationException>(() => mapping.Require(_ => false));
            var (code, failure) = await RemoteAsync("Count()");

            Assert.Multiple(() =>
            {
                Assert.That(late!.Message, Is.EqualTo(
                    "Require must be called before the host runs: the mappings are checked when RunOrProcessAsync or "
                    + "the host's start begins (MapAttach<CountQuery>().Require)."));
                Assert.That(code, Is.EqualTo(0), "the mapping gained no check");
                Assert.That(failure, Is.Null);
            });
        }
        finally
        {
            await host.StopAsync().WaitAsync(Wait.Patience);
        }
    }

    [Test]
    public void Map_without_add_attach_fails()
    {
        using var host = HostTestApp.Build([], _appName, attach: false);

        var failure = Assert.Throws<InvalidOperationException>(() => host.MapAttach<CountQuery>());

        Assert.That(failure!.Message, Does.Contain("AddAttach()"));
    }
}
