using System.Text.Json;
using Commandeer.Cmd;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Commandeer.Asp.Tests;

/// <summary>
/// The attach pipe as a hosted service (R4, design 6.11, D35; commandeer-aspnet.md points 6 and 7): it listens once the
/// host has started, its lines run with the host's container, and it stops with the host as F18 says. Every client
/// passes <c>--pid</c> of this process (lesson "Pipe names are machine-wide").
/// </summary>
public sealed class HostedAttachTests
{
    private string _appName = null!;
    private RecordingLoggerFactory _loggers = null!;
    private StringWriter _out = null!;
    private StringWriter _error = null!;
    private readonly List<IHost> _hosts = [];

    [SetUp]
    public void SetUp()
    {
        _appName = "hosted-attach-tests-" + Guid.NewGuid().ToString("N")[..12];
        _loggers = new RecordingLoggerFactory();
        _out = new StringWriter();
        _error = new StringWriter();
    }

    [TearDown]
    public async Task TearDown()
    {
        Environment.ExitCode = 0;
        foreach (var host in _hosts)
        {
            try
            {
                host.Services.GetService<HoldGate>()?.Release();
                await host.StopAsync().WaitAsync(Wait.Patience);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
            {
                // already stopped and disposed by RunAsync, or never started
            }

            host.Dispose();
        }

        _hosts.Clear();
        _loggers.Dispose();
        _out.Dispose();
        _error.Dispose();
    }

    /// <summary>The test host with the test's logger factory; more services from the test.</summary>
    private IHost Build(
        string[] args, Action<HostApplicationBuilder>? configure = null, Action<HostApplicationBuilder>? afterAttach = null)
    {
        var host = HostTestApp.Build(args, _appName, builder =>
        {
            builder.Services.AddSingleton<ILoggerFactory>(_loggers);
            configure?.Invoke(builder);
        }, afterAttach: afterAttach);
        _hosts.Add(host);
        return host;
    }

    /// <summary>The <c>-r</c> client, as <c>TryRunClientAsync</c> runs it, against this process's pipe.</summary>
    private async Task<int> RemoteAsync(string line)
    {
        _out.GetStringBuilder().Clear();
        _error.GetStringBuilder().Clear();
        string[] args = ["-r", line, "--pid", Environment.ProcessId.ToString()];
        var code = await CommandeerAttach.RunClientAsync(args, o => o.AppName = _appName, TextReader.Null, _out, _error)
            .WaitAsync(Wait.Patience);
        return code!.Value;
    }

    private IReadOnlyList<LogEvent> AuditEvents => _loggers.Events.Where(e => e.Category == "Commandeer.Attach").ToList();

    private bool PipeExists => AttachEndpoint.Exists(_appName, Environment.ProcessId);

    private IReadOnlyList<LogEvent> AttachEvents(LogLevel level) =>
        _loggers.Events.Where(e => e.Category == "Commandeer.Attach" && e.Level == level).ToList();

    /// <summary>The test host with <paramref name="timeout"/> as its shutdown timeout.</summary>
    private IHost BuildWithShutdownTimeout(TimeSpan timeout) =>
        Build([], builder => builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = timeout));

    [Test]
    public async Task Without_p_the_host_runs_until_stopped()
    {
        var probe = new ProbeHostedService();
        var host = Build([], builder => builder.Services.AddHostedService(_ => probe));
        host.MapAttach<CountQuery>();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lifetime.ApplicationStarted.Register(started.SetResult);

        var running = CommandeerHostExtensions.RunOrProcessAsync(host, [], _out, _error);
        await started.Task.WaitAsync(Wait.Patience);
        var startedWhileRunning = probe.Started;
        lifetime.StopApplication();
        var code = await running.WaitAsync(Wait.Patience);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(startedWhileRunning, Is.True, "the host started its hosted services");
            Assert.That(probe.Stopped, Is.True, "and stopped them");
            Assert.That(PipeExists, Is.False, "the pipe stopped with the host");
        });
    }

    [Test]
    public async Task Remote_line_reaches_the_hosted_pipe()
    {
        var sink = new RecordingSink();
        var host = Build([], builder => builder.Services.AddSingleton<IOutputSink>(sink));
        host.MapAttach<CountQuery>();
        host.Services.GetRequiredService<HostCounter>().Value = 5;
        await host.StartAsync();

        var code = await RemoteAsync("Count()");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(JsonDocument.Parse(_out.ToString()).RootElement.GetProperty("value").GetInt32(), Is.EqualTo(5));
            Assert.That(sink.Outcomes.Select(o => o.Request), Has.One.InstanceOf<CountQuery>(), "the container's sink saw it");
        });
    }

    [Test]
    public async Task Unmapped_request_is_refused()
    {
        var host = Build([]);
        host.MapAttach<CountQuery>();
        await host.StartAsync();

        var code = await RemoteAsync("Secret()");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(2), "refused as an unknown command");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Unmapped" }), "audited by the host's logger factory");
        });
    }

    [Test]
    public async Task Configuration_switches_the_pipe_off()
    {
        void SwitchOff(HostApplicationBuilder builder) => builder.Configuration["Commandeer:Attach:Enabled"] = "false";

        var host = Build([], SwitchOff);
        host.MapAttach<CountQuery>();
        await host.StartAsync();
        var existed = PipeExists;
        var remote = await RemoteAsync("Count()");

        string[] process = ["-p", "Count()"];
        var processHost = Build(process, SwitchOff);
        processHost.MapAttach<CountQuery>();
        using var output = new StringWriter();
        var processCode = await CommandeerHostExtensions.RunOrProcessAsync(processHost, process, output, _error);

        Assert.Multiple(() =>
        {
            Assert.That(existed, Is.False, "no pipe");
            Assert.That(remote, Is.EqualTo(70));
            Assert.That(processCode, Is.EqualTo(0), "-p still works");
            Assert.That(output.ToString(), Does.Contain("\"value\""));
        });
    }

    [Test]
    public async Task Pipe_takes_no_line_before_application_started()
    {
        var gate = new GateHostedService();
        var host = Build([], afterAttach: builder => builder.Services.AddHostedService(_ => gate));
        host.MapAttach<CountQuery>();

        try
        {
            var starting = host.StartAsync();
            await gate.Entered.WaitAsync(Wait.Patience);
            var existedWhileHeld = PipeExists;
            var whileHeld = await RemoteAsync("Count()");

            gate.Release();
            await starting.WaitAsync(Wait.Patience);
            var afterStarted = await RemoteAsync("Count()");

            Assert.Multiple(() =>
            {
                Assert.That(existedWhileHeld, Is.False, "no pipe before ApplicationStarted");
                Assert.That(whileHeld, Is.EqualTo(70));
                Assert.That(afterStarted, Is.EqualTo(0));
                Assert.That(_out.ToString(), Does.Contain("\"value\""), "the reply");
            });
        }
        finally
        {
            gate.Release();
        }
    }

    [Test]
    public async Task Line_running_while_the_host_stops_follows_F18()
    {
        var host = Build([]);
        host.MapAttach<HoldCommand>();
        var gate = host.Services.GetRequiredService<HoldGate>();
        await host.StartAsync();

        try
        {
            var remote = RemoteAsync("Hold(x)");
            await gate.Started.WaitAsync(Wait.Patience);

            var stopping = host.StopAsync();
            var code = await remote;
            var message = _error.ToString().Trim();
            var endedBeforeRelease = gate.Ended.IsCompleted;

            gate.Release();
            await stopping.WaitAsync(Wait.Patience);
            await gate.Ended.WaitAsync(Wait.Patience);
            await Wait.Until(() => AuditEvents.Count > 0, "the line is audited");

            Assert.Multiple(() =>
            {
                Assert.That(code, Is.EqualTo(70));
                Assert.That(message, Is.EqualTo("The running app closed the connection."));
                Assert.That(endedBeforeRelease, Is.False, "the connection closed while the line still ran");
                Assert.That(gate.RemoteAtStart, Is.True);
                Assert.That(gate.RemoteAtEnd, Is.True, "the line kept its caller until it ended");
                Assert.That(gate.NameAtEnd, Is.Not.Null.And.Not.Empty);
                Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("Failed"));
                Assert.That(PipeExists, Is.False);
            });
        }
        finally
        {
            gate.Release();
        }
    }

    [Test]
    public async Task Switched_off_pipe_gives_the_sinks_no_exit_outcome()
    {
        var sink = new RecordingSink();
        var host = Build([], builder =>
        {
            builder.Configuration["Commandeer:Attach:Enabled"] = "false";
            builder.Services.AddSingleton<IOutputSink>(sink);
        });
        host.MapAttach<CountQuery>();

        await host.StartAsync();
        var existed = PipeExists;
        await host.StopAsync().WaitAsync(Wait.Patience);

        Assert.Multiple(() =>
        {
            Assert.That(existed, Is.False, "no pipe");
            Assert.That(sink.Outcomes, Is.Empty, "no outcome at all, no exit outcome either");
        });
    }

    [Test]
    public async Task Pipe_that_cannot_listen_stops_the_host()
    {
        await using var taken = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var sink = new RecordingSink();
        var host = Build([], builder => builder.Services.AddSingleton<IOutputSink>(sink));
        host.MapAttach<CountQuery>();

        var failure = Assert.ThrowsAsync<IOException>(
            () => CommandeerHostExtensions.RunOrProcessAsync(host, [], _out, _error).WaitAsync(Wait.Patience));
        var errors = AttachEvents(LogLevel.Error);

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Message, Does.Contain("exists already"));
            Assert.That(errors, Has.Count.EqualTo(1), "logged once in Commandeer.Attach");
            Assert.That(errors.Select(e => e.Exception), Has.One.SameAs(failure), "naming the exception");
            Assert.That(sink.Outcomes, Is.Empty, "no outcome reached the container's sink");
        });
    }

    [Test]
    public async Task Pipe_that_cannot_listen_stops_a_plain_host()
    {
        await using var taken = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var host = Build([]);
        host.MapAttach<CountQuery>();
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(stopping.SetResult);

        await host.StartAsync().WaitAsync(Wait.Patience);
        await stopping.Task.WaitAsync(Wait.Patience);
        await host.WaitForShutdownAsync().WaitAsync(Wait.Patience);
        var errors = AttachEvents(LogLevel.Error);

        Assert.Multiple(() =>
        {
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors.Single().Exception, Is.InstanceOf<IOException>());
            Assert.That(errors.Single().Exception!.Message, Does.Contain("exists already"));
        });
    }

    [Test]
    public async Task Line_outliving_the_shutdown_timeout_does_not_fail_the_stop()
    {
        var host = BuildWithShutdownTimeout(TimeSpan.FromMilliseconds(200));
        host.MapAttach<HoldCommand>();
        var gate = host.Services.GetRequiredService<HoldGate>();
        await host.StartAsync();

        try
        {
            var remote = RemoteAsync("Hold(x)");
            await gate.Started.WaitAsync(Wait.Patience);

            Assert.DoesNotThrowAsync(() => host.StopAsync().WaitAsync(Wait.Patience), "the stop returns");
            var endedBeforeRelease = gate.Ended.IsCompleted;
            var warnings = AttachEvents(LogLevel.Warning);

            gate.Release();
            await remote;
            await gate.Ended.WaitAsync(Wait.Patience);

            Assert.Multiple(() =>
            {
                Assert.That(endedBeforeRelease, Is.False, "the stop did not wait for the line");
                Assert.That(warnings, Has.Count.EqualTo(1), "a warning in Commandeer.Attach");
                Assert.That(gate.RemoteAtEnd, Is.True, "the line still ended with its caller (F18)");
            });
        }
        finally
        {
            gate.Release();
        }
    }

    [Test]
    public async Task Run_returns_0_when_a_line_outlives_the_shutdown_timeout()
    {
        var host = BuildWithShutdownTimeout(TimeSpan.FromMilliseconds(200));
        host.MapAttach<HoldCommand>();
        var gate = host.Services.GetRequiredService<HoldGate>();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lifetime.ApplicationStarted.Register(started.SetResult);

        try
        {
            var running = CommandeerHostExtensions.RunOrProcessAsync(host, [], _out, _error);
            await started.Task.WaitAsync(Wait.Patience);
            var remote = RemoteAsync("Hold(x)");
            await gate.Started.WaitAsync(Wait.Patience);

            lifetime.StopApplication();
            var code = await running.WaitAsync(Wait.Patience);
            gate.Release();
            await remote;

            Assert.That(code, Is.EqualTo(0));
        }
        finally
        {
            gate.Release();
        }
    }
}
