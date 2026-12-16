using System.Text.Json;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Commandeer.Asp.Tests;

/// <summary>
/// <c>-p</c> in a generic host (R4, design 6.11, D35):
/// <see cref="CommandeerHostExtensions.RunOrProcessAsync(IHost, string[])"/> runs lines with the host's container
/// and configuration without starting it, with a console app's exit codes.
/// </summary>
public sealed class HostProcessTests
{
    private StringWriter _out = null!;
    private StringWriter _error = null!;
    private string _appName = null!;
    private readonly List<IHost> _hosts = [];

    [SetUp]
    public void SetUp()
    {
        _out = new StringWriter();
        _error = new StringWriter();
        _appName = "host-process-tests-" + Guid.NewGuid().ToString("N")[..12];
    }

    [TearDown]
    public void TearDown()
    {
        // RunOrProcessAsync sets it; the test process must not exit with a line's code
        Environment.ExitCode = 0;
        _out.Dispose();
        _error.Dispose();
        foreach (var host in _hosts)
            host.Dispose();
        _hosts.Clear();
    }

    private IHost Build(string[] args, Action<HostApplicationBuilder>? configure = null)
    {
        var host = HostTestApp.Build(args, _appName, configure);
        _hosts.Add(host);
        return host;
    }

    private Task<int> RunAsync(IHost host, string[] args) =>
        CommandeerHostExtensions.RunOrProcessAsync(host, args, _out, _error).WaitAsync(Wait.Patience);

    private string[] OutputLines => _out.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    [Test]
    public async Task Process_runs_a_query_without_starting_the_host()
    {
        var probe = new ProbeHostedService();
        string[] args = ["-p", "Count()"];
        var host = Build(args, builder => builder.Services.AddHostedService(_ => probe));
        var started = false;
        host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() => started = true);

        var code = await RunAsync(host, args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(OutputLines, Has.Length.EqualTo(1), "one JSON line, no exit outcome");
            Assert.That(JsonDocument.Parse(OutputLines[0]).RootElement.GetProperty("value").GetInt32(), Is.EqualTo(0));
            Assert.That(probe.Started, Is.False, "no hosted service started");
            Assert.That(started, Is.False, "ApplicationStarted never fired");
            Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.False, "no pipe");
        });
    }

    [TestCase(new[] { "-p", "Fail()" }, 1)]
    [TestCase(new[] { "-p", "Count(" }, 2)]
    [TestCase(new[] { "-p", "Boom()" }, 70)]
    [TestCase(new[] { "-p", "Fail()", "-p", "Count()", "--continue" }, 1)]
    [TestCase(new[] { "-p=Count()" }, 64)]
    public async Task Process_exit_codes(string[] args, int expected)
    {
        var host = Build(args);

        var code = await RunAsync(host, args);

        Assert.That(code, Is.EqualTo(expected));
        if (args.Contains("--continue"))
            Assert.That(OutputLines, Has.Length.EqualTo(2), "both lines ran");
        if (expected == 64)
        {
            Assert.Multiple(() =>
            {
                Assert.That(_error.ToString(), Is.EqualTo("-p takes its value after a space: write '-p Count()', not '-p=Count()'." + Environment.NewLine), "F16's hint");
                Assert.That(_out.ToString(), Is.Empty, "no line ran");
            });
        }
    }

    [Test]
    public async Task App_arguments_still_bind()
    {
        string[] args = ["--city", "Oslo", "-p", "City()"];
        var host = Build(args);

        var code = await RunAsync(host, args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(JsonDocument.Parse(OutputLines.Single()).RootElement.GetProperty("value").GetString(), Is.EqualTo("Oslo"));
        });
    }

    [Test]
    public async Task Process_writes_to_sinks_from_the_container()
    {
        var sink = new RecordingSink();
        string[] args = ["-p", "Count()"];
        var host = Build(args, builder => builder.Services.AddSingleton<IOutputSink>(sink));

        var code = await RunAsync(host, args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.Exit }));
            Assert.That(sink.Outcomes[0].Request, Is.InstanceOf<CountQuery>());
            Assert.That(_out.ToString(), Is.Empty, "no JSON default");
        });
    }

    [Test]
    public async Task Output_json_replaces_console_text_sinks()
    {
        var sink = new RecordingSink();
        var formatter = new RecordingFormatter();
        string[] args = ["-p", "Count()", "--output", "json"];
        var host = Build(args, builder =>
        {
            builder.Services.AddSingleton<IOutputSink>(new TextSink(System.Console.Out, formatter));
            builder.Services.AddSingleton<IOutputSink>(sink);
        });

        var code = await RunAsync(host, args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(formatter.Formatted, Is.Empty, "the console text sink was replaced");
            Assert.That(OutputLines, Has.Length.EqualTo(1), "the JSON line in its place");
            Assert.That(JsonDocument.Parse(OutputLines[0]).RootElement.GetProperty("value").GetInt32(), Is.EqualTo(0));
            Assert.That(sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.Exit }), "still runs");
        });
    }

    [TestCase(new[] { "-p", "Fail()" }, 1)]
    [TestCase(new[] { "-p=Count()" }, 64)]
    public async Task Process_sets_the_exit_code(string[] args, int expected)
    {
        var host = Build(args);
        Environment.ExitCode = 99;

        var code = await RunAsync(host, args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(expected));
            Assert.That(Environment.ExitCode, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task Caller_needs_add_attach()
    {
        string[] args = ["-p", "WhoAmI()"];
        var without = HostTestApp.Build(args, _appName, attach: false);
        _hosts.Add(without);
        var withoutCode = await RunAsync(without, args);

        _out.GetStringBuilder().Clear();
        var with = Build(args, builder => builder.Configuration["Commandeer:Attach:Enabled"] = "false");
        var withCode = await RunAsync(with, args);
        var answer = JsonDocument.Parse(OutputLines.Single()).RootElement.GetProperty("value");

        Assert.Multiple(() =>
        {
            Assert.That(withoutCode, Is.EqualTo(70), "without AddAttach() the handler cannot be resolved");
            Assert.That(withCode, Is.EqualTo(0), "AddAttach() with the pipe switched off registers ICaller");
            Assert.That(answer.GetProperty("isRemote").GetBoolean(), Is.False);
            Assert.That(answer.GetProperty("name").GetString(), Does.EndWith(Environment.UserName).IgnoreCase, "the process's own user");
        });
    }

    [Test]
    public async Task Interrupt_Exits130()
    {
        // Ctrl+C (A2, design D37) through a fake source; Hold(a) ignores its token, so it ends when the test lets it go
        string[] args = ["-p", "Hold(a)", "-p", "Count()", "--continue"];
        var host = Build(args);
        var gate = host.Services.GetRequiredService<HoldGate>();
        var interrupts = new FakeInterrupts();

        var run = CommandeerHostExtensions.RunOrProcessAsync(host, args, _out, _error, interrupts).WaitAsync(Wait.Patience);
        await gate.Started.WaitAsync(Wait.Patience);
        interrupts.Press();
        gate.Release();
        var code = await run;

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(130));
            Assert.That(Environment.ExitCode, Is.EqualTo(130));
            Assert.That(OutputLines, Has.Length.EqualTo(1), "Hold(a)'s line; Count() did not run");
            Assert.That(JsonDocument.Parse(OutputLines[0]).RootElement.GetProperty("line").GetString(), Is.EqualTo("Hold(a)"));
            Assert.That(interrupts.Listeners, Is.Zero, "the run stopped listening");
        });
    }

    [Test]
    public async Task Interrupt_TokenHonouringLine_ReadsCancelled()
    {
        // Hold(a) honours its token this time: the press ends it, and its line says so
        string[] args = ["-p", "Hold(a)"];
        var host = Build(args);
        var gate = host.Services.GetRequiredService<HoldGate>();
        gate.HonourToken = true;
        var interrupts = new FakeInterrupts();

        var run = CommandeerHostExtensions.RunOrProcessAsync(host, args, _out, _error, interrupts).WaitAsync(Wait.Patience);
        await gate.Started.WaitAsync(Wait.Patience);
        interrupts.Press();
        var code = await run;

        Assert.That(OutputLines, Has.Length.EqualTo(1), "Hold(a)'s line");
        var error = JsonDocument.Parse(OutputLines[0]).RootElement.GetProperty("error");
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(130));
            Assert.That(error.GetProperty("code").GetString(), Is.EqualTo("Cancelled"));
            Assert.That(error.GetProperty("message").GetString(), Is.EqualTo("Hold was cancelled."));
        });
    }

    /// <summary>Ctrl+C for tests: <see cref="Press"/> raises the event as the console's source would.</summary>
    private sealed class FakeInterrupts : Commandeer.Console.Core.IInterruptSource
    {
        /// <inheritdoc />
        public event EventHandler? Interrupted;

        public int Listeners => Interrupted?.GetInvocationList().Length ?? 0;

        public void Press() => Interrupted?.Invoke(this, EventArgs.Empty);

        /// <inheritdoc />
        public void Dispose()
        {
        }
    }
}
