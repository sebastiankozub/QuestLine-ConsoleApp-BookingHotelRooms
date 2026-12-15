using System.Security.Claims;
using System.Text.Json;
using Commandeer.Cmd;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Commandeer.Asp.Tests;

/// <summary>
/// The app's named authorization policies guarding what the attach pipe of a generic host reaches (R9, design 6.13,
/// D32, D35): <c>host.MapAttach&lt;T&gt;().RequireAuthorization("Ops")</c>. Over the real pipe of this process (the
/// caller is the test user), or with <see cref="AttachSetup.ReadCaller"/> replaced where a row needs a principal with or
/// without a role. Every client passes <c>--pid</c> of this process (lesson "Pipe names are machine-wide").
/// </summary>
public sealed class HostAuthorizationTests
{
    private string _appName = null!;
    private RecordingLoggerFactory _loggers = null!;
    private StringWriter _out = null!;
    private StringWriter _error = null!;
    private readonly List<IHost> _hosts = [];
    private int? _code;

    [SetUp]
    public void SetUp()
    {
        _appName = "host-authorization-tests-" + Guid.NewGuid().ToString("N")[..12];
        _loggers = new RecordingLoggerFactory();
        _out = new StringWriter();
        _error = new StringWriter();
        _code = null;
    }

    [TearDown]
    public async Task TearDown()
    {
        Environment.ExitCode = 0;
        foreach (var host in _hosts)
        {
            try
            {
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

    /// <summary>
    /// The test host with the test's logger factory and the policies <paramref name="policies"/> adds, registered with
    /// <c>AddAuthorizationCore</c> before <c>AddAttach()</c> (what ASP.NET's <c>AddAuthorization</c> calls).
    /// </summary>
    private IHost Build(
        Action<AuthorizationOptions>? policies = null, string[]? args = null, Action<HostApplicationBuilder>? configure = null)
    {
        var host = HostTestApp.Build(args ?? [], _appName, builder =>
        {
            builder.Services.AddSingleton<ILoggerFactory>(_loggers);
            if (policies is not null)
                builder.Services.AddAuthorizationCore(policies);
            configure?.Invoke(builder);
        });
        _hosts.Add(host);
        return host;
    }

    /// <summary>Stops and drops the hosts started so far, so the next one can take the test's pipe name.</summary>
    private async Task StopHostsAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync().WaitAsync(Wait.Patience);
            host.Dispose();
        }

        _hosts.Clear();
    }

    /// <summary>The <c>-r</c> client, as <c>TryRunClientAsync</c> runs it, against this process's pipe.</summary>
    private async Task<int> RemoteAsync(string line)
    {
        _out.GetStringBuilder().Clear();
        _error.GetStringBuilder().Clear();
        string[] args = ["-r", line, "--pid", Environment.ProcessId.ToString()];
        var code = await CommandeerAttach.RunClientAsync(args, o => o.AppName = _appName, TextReader.Null, _out, _error)
            .WaitAsync(Wait.Patience);
        _code = code!.Value;
        return _code.Value;
    }

    /// <summary>
    /// The last <see cref="RemoteAsync"/>'s reply. A client that wrote none fails the test with its exit code and stderr,
    /// so a lost reply says why instead of failing as a <see cref="JsonException"/> on empty output.
    /// </summary>
    private JsonElement Reply => string.IsNullOrWhiteSpace(_out.ToString())
        ? throw new AssertionException($"The client wrote no reply (exit code {_code}); stderr: '{_error.ToString().Trim()}'.")
        : JsonDocument.Parse(_out.ToString()).RootElement;

    private string? ErrorCode => Reply.TryGetProperty("error", out var error) ? error.GetProperty("code").GetString() : null;

    private IReadOnlyList<LogEvent> AuditEvents => _loggers.Events.Where(e => e.Category == "Commandeer.Attach").ToList();

    private static ClaimsPrincipal Principal(string name, params string[] roles) =>
        new(new ClaimsIdentity(
            roles.Select(role => new Claim(ClaimTypes.Role, role)).Prepend(new Claim(ClaimTypes.Name, name)),
            authenticationType: "test"));

    private static void Authenticated(AuthorizationPolicyBuilder policy) =>
        policy.RequireAssertion(context => context.User.Identity?.IsAuthenticated == true);

    [Test]
    public async Task Policy_that_passes_lets_the_line_run()
    {
        var host = Build(o => o.AddPolicy("Ops", Authenticated));
        host.MapAttach<CountQuery>().RequireAuthorization("Ops");
        host.Services.GetRequiredService<HostCounter>().Value = 7;
        await host.StartAsync();

        var code = await RemoteAsync("Count()");
        await Wait.Until(() => AuditEvents.Count > 0, "the line is audited");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(Reply.GetProperty("value").GetInt32(), Is.EqualTo(7));
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Succeeded" }));
        });
    }

    [Test]
    public async Task Policy_that_fails_refuses_with_forbidden()
    {
        var sink = new RecordingSink();
        var host = Build(
            o => o.AddPolicy("Ops", policy => policy.RequireRole("a-role-nobody-has-" + Guid.NewGuid().ToString("N"))),
            configure: builder => builder.Services.AddSingleton<IOutputSink>(sink));
        host.MapAttach<CountQuery>().RequireAuthorization("Ops");
        await host.StartAsync();

        var code = await RemoteAsync("Count()");
        await Wait.Until(() => AuditEvents.Count > 0, "the line is audited");
        var audited = AuditEvents.Single();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1));
            Assert.That(ErrorCode, Is.EqualTo("Forbidden"));
            Assert.That(Reply.GetProperty("error").GetProperty("message").GetString(), Does.StartWith("Count is not allowed for "));
            Assert.That(sink.Outcomes, Is.Empty, "the handler did not run");
            Assert.That(audited.Fields["Outcome"], Is.EqualTo("Refused"));
            Assert.That(audited.Fields["RequestType"], Is.EqualTo(nameof(CountQuery)));
        });
    }

    [Test]
    public async Task Every_policy_and_check_must_pass()
    {
        async Task<(int Code, string? Error)> RunAsync(bool auditPasses, bool requireFails)
        {
            var host = Build(o =>
            {
                o.AddPolicy("Ops", Authenticated);
                o.AddPolicy("Audit", policy => policy.RequireAssertion(_ => auditPasses));
            });
            var mapping = host.MapAttach<CountQuery>();
            if (requireFails)
                mapping.Require(_ => false).RequireAuthorization("Ops");
            else
                mapping.RequireAuthorization("Ops", "Audit");
            await host.StartAsync();

            var code = await RemoteAsync("Count()");
            var error = ErrorCode;
            await StopHostsAsync();
            return (code, error);
        }

        var auditFails = await RunAsync(auditPasses: false, requireFails: false);
        var bothPass = await RunAsync(auditPasses: true, requireFails: false);
        var requireFails = await RunAsync(auditPasses: true, requireFails: true);

        Assert.Multiple(() =>
        {
            Assert.That(auditFails, Is.EqualTo((1, (string?)"Forbidden")), "the second policy fails");
            Assert.That(bothPass, Is.EqualTo((0, (string?)null)), "both policies pass");
            Assert.That(requireFails, Is.EqualTo((1, (string?)"Forbidden")), "the policy passes, the Require check fails");
        });
    }

    [Test]
    public async Task Same_policy_guards_app_code_and_attach()
    {
        var host = Build(o => o.AddPolicy("Ops", policy => policy.RequireRole("ops")));
        host.MapAttach<CountQuery>().RequireAuthorization("Ops");
        var caller = Principal("alice", "ops");
        host.Services.GetRequiredService<AttachSetup>().ReadCaller = _ => caller;
        await host.StartAsync();
        var authorization = host.Services.GetRequiredService<IAuthorizationService>();

        var aliceInCode = (await authorization.AuthorizeAsync(caller, "Ops")).Succeeded;
        var aliceCode = await RemoteAsync("Count()");
        var aliceError = ErrorCode;

        caller = Principal("bob");
        var bobInCode = (await authorization.AuthorizeAsync(caller, "Ops")).Succeeded;
        var bobCode = await RemoteAsync("Count()");
        var bobError = ErrorCode;
        var bobMessage = Reply.GetProperty("error").GetProperty("message").GetString();

        Assert.Multiple(() =>
        {
            Assert.That(aliceInCode, Is.True, "the ops caller passes the app's own check");
            Assert.That((aliceCode, aliceError), Is.EqualTo((0, (string?)null)), "and the attach line");
            Assert.That(bobInCode, Is.False, "the other caller fails the app's own check");
            Assert.That((bobCode, bobError), Is.EqualTo((1, (string?)"Forbidden")), "and the attach line");
            Assert.That(bobMessage, Is.EqualTo("Count is not allowed for bob."));
        });
    }

    [Test]
    public async Task Help_lists_only_what_the_caller_passes()
    {
        var host = Build(o => o.AddPolicy("Closed", policy => policy.RequireAssertion(_ => false)));
        host.MapAttach<CountQuery>();
        host.MapAttach<CityQuery>().RequireAuthorization("Closed");
        await host.StartAsync();

        var helpCode = await RemoteAsync("Help()");
        Assert.That(helpCode, Is.EqualTo(0), () => $"Help() gave {helpCode}; stderr: '{_error.ToString().Trim()}'.");
        var listed = Reply.GetProperty("value").EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToList();
        var code = await RemoteAsync("City()");

        Assert.Multiple(() =>
        {
            Assert.That(listed, Is.EqualTo(new[] { "Count", "Help", "Exit" }));
            Assert.That(code, Is.EqualTo(1));
            Assert.That(ErrorCode, Is.EqualTo("Forbidden"), "refused by name, not unknown");
        });
    }

    [Test]
    public async Task Policy_that_throws_refuses()
    {
        var host = Build(o => o.AddPolicy("Boom", policy =>
            policy.RequireAssertion(new Func<AuthorizationHandlerContext, bool>(_ => throw new InvalidOperationException("The policy broke.")))));
        host.MapAttach<CountQuery>().RequireAuthorization("Boom");
        host.MapAttach<CityQuery>();
        await host.StartAsync();

        var code = await RemoteAsync("Count()");
        var error = ErrorCode;
        await Wait.Until(() => AuditEvents.Count > 0, "the line is audited");
        var audited = AuditEvents.Single().Fields["Outcome"];
        var open = await RemoteAsync("City()");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1));
            Assert.That(error, Is.EqualTo("Forbidden"));
            Assert.That(audited, Is.EqualTo("Refused"));
            Assert.That(open, Is.EqualTo(0), "the host keeps running");
        });
    }

    [Test]
    public void Unknown_policy_fails_p_run_and_start()
    {
        const string message =
            "No authorization policy named 'Nope' is registered (MapAttach<CountQuery>().RequireAuthorization).";

        string[] process = ["-p", "Count()"];
        var processHost = Build(args: process);
        processHost.MapAttach<CountQuery>().RequireAuthorization("Nope");
        var processFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => CommandeerHostExtensions.RunOrProcessAsync(processHost, process, _out, _error).WaitAsync(Wait.Patience));
        var processOutput = _out.ToString();

        var probe = new ProbeHostedService();
        var runHost = Build(configure: builder => builder.Services.AddHostedService(_ => probe));
        runHost.MapAttach<CountQuery>().RequireAuthorization("Nope");
        var runFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => CommandeerHostExtensions.RunOrProcessAsync(runHost, [], _out, _error).WaitAsync(Wait.Patience));

        var startHost = Build();
        startHost.MapAttach<CountQuery>().RequireAuthorization("Nope");
        var startFailure = Assert.ThrowsAsync<InvalidOperationException>(() => startHost.StartAsync().WaitAsync(Wait.Patience));

        Assert.Multiple(() =>
        {
            Assert.That(processFailure!.Message, Is.EqualTo(message), "-p");
            Assert.That(processOutput, Is.Empty, "no line ran");
            Assert.That(runFailure!.Message, Is.EqualTo(message), "the run");
            Assert.That(probe.Started, Is.False, "no hosted service started");
            Assert.That(startFailure!.Message, Is.EqualTo(message), "the host's start");
            Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.False, "no pipe");
        });
    }

    [Test]
    public void Unknown_policy_names_its_mapping()
    {
        string[] process = ["-p", "Count()"];
        var queries = Build(args: process);
        queries.MapAttachQueries().RequireAuthorization("Nope");
        var all = Build(args: process);
        all.MapAttachAll().RequireAuthorization("Nope");

        var queriesFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => CommandeerHostExtensions.RunOrProcessAsync(queries, process, _out, _error).WaitAsync(Wait.Patience));
        var allFailure = Assert.ThrowsAsync<InvalidOperationException>(
            () => CommandeerHostExtensions.RunOrProcessAsync(all, process, _out, _error).WaitAsync(Wait.Patience));

        Assert.Multiple(() =>
        {
            Assert.That(queriesFailure!.Message, Is.EqualTo(
                "No authorization policy named 'Nope' is registered (MapAttachQueries().RequireAuthorization)."));
            Assert.That(allFailure!.Message, Is.EqualTo(
                "No authorization policy named 'Nope' is registered (MapAttachAll().RequireAuthorization)."));
        });
    }

    [Test]
    public async Task Declarations_at_the_call()
    {
        var plain = Build();
        var withPolicy = Build(o => o.AddPolicy("Ops", Authenticated));
        var plainService = plain.Services.GetService<IAuthorizationService>();
        var ops = await withPolicy.Services.GetRequiredService<IAuthorizationPolicyProvider>().GetPolicyAsync("Ops");

        var defaultHost = Build();
        defaultHost.MapAttach<CountQuery>().RequireAuthorization();
        defaultHost.Services.GetRequiredService<AttachSetup>().ReadCaller = _ => Principal("alice");
        await defaultHost.StartAsync();
        var authenticatedCode = await RemoteAsync("Count()");

        var mapping = withPolicy.MapAttach<CountQuery>();
        var console = CommandeerApp.CreateBuilder([]).MapAttach<CountQuery>();
        var consoleFailure = Assert.Throws<InvalidOperationException>(() => console.RequireAuthorization("Ops"));

        Assert.Multiple(() =>
        {
            Assert.That(plainService, Is.Not.Null, "AddAttach() alone registers authorization");
            Assert.That(withPolicy.Services.GetService<IAuthorizationService>(), Is.Not.Null);
            Assert.That(ops, Is.Not.Null, "a policy registered before AddAttach() is kept");
            Assert.That(authenticatedCode, Is.EqualTo(0), "no name: the default policy, an authenticated caller passes");
            Assert.Throws<ArgumentNullException>(() => mapping.RequireAuthorization(null!));
            Assert.Throws<ArgumentException>(() => mapping.RequireAuthorization((string)null!));
            Assert.Throws<ArgumentException>(() => mapping.RequireAuthorization("Ops", " "));
            Assert.Throws<ArgumentException>(() => mapping.RequireAuthorization(""));
            Assert.That(consoleFailure!.Message, Does.Contain("AddAttach()").And.Contain("host.MapAttach<T>()").And.Contain(".Require("));
        });
    }

    [Test]
    public async Task Late_policy_fails_at_the_call()
    {
        var host = Build(o => o.AddPolicy("Ops", Authenticated));
        var mapping = host.MapAttach<CountQuery>();
        await host.StartAsync();

        var late = Assert.Throws<InvalidOperationException>(() => mapping.RequireAuthorization("Ops"));
        var code = await RemoteAsync("Count()");

        Assert.Multiple(() =>
        {
            Assert.That(late!.Message, Is.EqualTo(
                "RequireAuthorization must be called before the host runs: its policy names are checked when "
                + "RunOrProcessAsync or the host's start begins (MapAttach<CountQuery>().RequireAuthorization)."));
            Assert.That(code, Is.EqualTo(0), "the mapping gained no check");
        });
    }

    [Test]
    public async Task Late_policy_after_p_fails_at_the_call()
    {
        string[] process = ["-p", "Count()"];
        var host = Build(args: process);
        var mapping = host.MapAttachQueries();

        var code = await CommandeerHostExtensions.RunOrProcessAsync(host, process, _out, _error).WaitAsync(Wait.Patience);
        var late = Assert.Throws<InvalidOperationException>(() => mapping.RequireAuthorization());

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), "the run itself");
            Assert.That(late!.Message, Is.EqualTo(
                "RequireAuthorization must be called before the host runs: its policy names are checked when "
                + "RunOrProcessAsync or the host's start begins (MapAttachQueries().RequireAuthorization)."));
        });
    }

    [Test]
    public async Task Slow_policy_does_not_block_the_caller()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = Build(
            o => o.AddPolicy("Slow", policy => policy.AddRequirements(new SlowRequirement())),
            configure: builder => builder.Services.AddSingleton<IAuthorizationHandler>(new SlowHandler(() => gate.Task)));
        host.MapAttach<CountQuery>().RequireAuthorization("Slow");
        var map = AttachMap.Create(
            host.Services.GetRequiredService<ConsoleCommands>(), host.Services.GetRequiredService<AttachSetup>());
        var caller = Principal("alice");

        try
        {
            // a call that blocked its thread until the gate opens would never hand its task back: the wait times out
            var help = await ReturnedAsync(() => map.ForAsync(caller, Wait.Patience, CancellationToken.None));
            var admits = await ReturnedAsync(() => map.CheckLineAsync(typeof(CountQuery), caller, Timeout.InfiniteTimeSpan, CancellationToken.None));
            var helpWaited = !help.IsCompleted;
            var admitsWaited = !admits.IsCompleted;

            gate.SetResult();
            var listed = (await help.WaitAsync(Wait.Patience)).Help.Select(c => c.Name).ToList();
            var admitted = await admits.WaitAsync(Wait.Patience);

            Assert.Multiple(() =>
            {
                Assert.That(helpWaited, Is.True, "ForAsync returned while the policy waits");
                Assert.That(admitsWaited, Is.True, "CheckLineAsync returned while the policy waits");
                Assert.That(listed, Does.Contain("Count"));
                Assert.That(admitted, Is.EqualTo(LineCheck.Passed));
            });
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    [Test]
    public async Task Slow_policy_over_the_pipe()
    {
        var host = Build(
            o => o.AddPolicy("Slow", policy => policy.AddRequirements(new SlowRequirement())),
            configure: builder => builder.Services.AddSingleton<IAuthorizationHandler>(
                new SlowHandler(() => Task.Delay(TimeSpan.FromMilliseconds(50)))));
        host.MapAttach<CountQuery>().RequireAuthorization("Slow");
        host.Services.GetRequiredService<HostCounter>().Value = 3;
        await host.StartAsync();

        await RemoteAsync("Help()");
        var listed = Reply.GetProperty("value").EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToList();
        var code = await RemoteAsync("Count()");
        var value = Reply.GetProperty("value").GetInt32();

        Assert.Multiple(() =>
        {
            Assert.That(listed, Is.EqualTo(new[] { "Count", "Help", "Exit" }));
            Assert.That(code, Is.EqualTo(0));
            Assert.That(value, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task Real_pipe_caller_passes_the_default_policy()
    {
        var host = Build();
        host.MapAttach<CountQuery>().RequireAuthorization();
        host.Services.GetRequiredService<HostCounter>().Value = 5;
        await host.StartAsync();

        var code = await RemoteAsync("Count()");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), "the pipe's own principal is authenticated");
            Assert.That(Reply.GetProperty("value").GetInt32(), Is.EqualTo(5));
        });
    }

    [Test]
    public void Nested_types_are_named_as_written()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CSharpName.Of(typeof(Outer.Inner)), Is.EqualTo("Outer.Inner"));
            Assert.That(CSharpName.Of(typeof(Outer.Inner<Order>)), Is.EqualTo("Outer.Inner<Order>"));
            Assert.That(CSharpName.Of(typeof(Outer<Order>.Inner)), Is.EqualTo("Outer<Order>.Inner"));
            Assert.That(CSharpName.Of(typeof(Page<Outer.Inner>)), Is.EqualTo("Page<Outer.Inner>"));
            Assert.That(CSharpName.Of(typeof(CountQuery)), Is.EqualTo("CountQuery"));
        });
    }

    /// <summary>
    /// A host with <c>Count()</c> open and <c>Note(text)</c> behind the policy "Never", whose handler marks
    /// <paramref name="entered"/> and never completes; <paramref name="lineTimeout"/> as its <c>LineTimeout</c>.
    /// </summary>
    private IHost BuildWithNeverPolicy(TimeSpan lineTimeout, TaskCompletionSource? entered = null)
    {
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = Build(
            o => o.AddPolicy("Never", policy => policy.AddRequirements(new SlowRequirement())),
            configure: builder => builder.Services.AddSingleton<IAuthorizationHandler>(new SlowHandler(() =>
            {
                entered?.TrySetResult();
                return never.Task;
            })));
        host.MapAttach<CountQuery>();
        host.MapAttach<NoteCommand>().RequireAuthorization("Never");
        host.Services.GetRequiredService<AttachSetup>().Options.LineTimeout = lineTimeout;
        return host;
    }

    [Test]
    public async Task Help_leaves_out_a_policy_that_never_completes()
    {
        var host = BuildWithNeverPolicy(TimeSpan.FromSeconds(1));
        await host.StartAsync();

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var code = await RemoteAsync("Help()");
        var took = watch.Elapsed;
        var kind = Reply.GetProperty("kind").GetString();
        var listed = Reply.GetProperty("value").EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToList();
        await Wait.Until(() => AuditEvents.Count > 0, "the line is audited");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(took, Is.LessThan(TimeSpan.FromSeconds(5)), "answered within the line timeout, not the client's");
            Assert.That(kind, Is.EqualTo("help"));
            Assert.That(listed, Is.EqualTo(new[] { "Count", "Help", "Exit" }));
            Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("Succeeded"));
        });
    }

    [Test]
    public async Task Did_you_mean_leaves_out_a_policy_that_never_completes()
    {
        var host = BuildWithNeverPolicy(TimeSpan.FromSeconds(1));
        await host.StartAsync();

        await using var client = await AttachConnection.ConnectAsync(_appName, Environment.ProcessId).WaitAsync(Wait.Patience);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var unknown = await client.SendAsync("Nte()").WaitAsync(Wait.Patience)
            ?? throw new AssertionException("No reply to Nte().");
        var took = watch.Elapsed;
        var count = await client.SendAsync("Count()").WaitAsync(Wait.Patience)
            ?? throw new AssertionException("No reply to Count(): the connection closed.");
        var unknownReply = JsonDocument.Parse(unknown).RootElement;
        var countReply = JsonDocument.Parse(count).RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(took, Is.LessThan(TimeSpan.FromSeconds(5)), "answered within the line timeout");
            Assert.That(unknownReply.GetProperty("kind").GetString(), Is.EqualTo("parseError"));
            Assert.That(unknownReply.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("UnknownCommand"));
            Assert.That(unknownReply.GetProperty("error").GetProperty("message").GetString(), Does.Not.Contain("Note"));
            Assert.That(countReply.GetProperty("kind").GetString(), Is.EqualTo("result"), "the connection stays usable");
            Assert.That(countReply.TryGetProperty("error", out _), Is.False);
        });
    }

    [Test]
    public async Task Stop_during_Help_closes_without_reply()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = BuildWithNeverPolicy(TimeSpan.FromSeconds(30), entered);
        host.Services.GetRequiredService<AttachSetup>().StopWait = TimeSpan.FromSeconds(30);
        await host.StartAsync();

        var help = RemoteAsync("Help()");
        await entered.Task.WaitAsync(Wait.Patience);

        // the host's own shutdown timeout and the stop wait are 30 s: a stop that waited for the policy times out here
        await host.StopAsync().WaitAsync(Wait.Patience);
        var code = await help;
        await Wait.Until(() => AuditEvents.Count > 0, "the line is audited");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_out.ToString(), Is.Empty, "no reply");
            Assert.That(_error.ToString(), Does.Contain("The running app closed the connection."));
            Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("Failed"));
        });
    }

    [Test]
    public async Task Line_policy_that_never_completes_is_refused_within_LineTimeout()
    {
        var host = BuildWithNeverPolicy(TimeSpan.FromSeconds(1));
        await host.StartAsync();

        await using var client = await AttachConnection.ConnectAsync(_appName, Environment.ProcessId).WaitAsync(Wait.Patience);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var note = await client.SendAsync("Note(x)").WaitAsync(Wait.Patience)
            ?? throw new AssertionException("No reply to Note(x).");
        var took = watch.Elapsed;
        var count = await client.SendAsync("Count()").WaitAsync(Wait.Patience)
            ?? throw new AssertionException("No reply to Count(): the connection closed.");
        var noteReply = JsonDocument.Parse(note).RootElement;
        var countReply = JsonDocument.Parse(count).RootElement;
        var code = await RemoteAsync("Note(y)");
        await Wait.Until(() => AuditEvents.Count >= 3, "the lines are audited");

        Assert.Multiple(() =>
        {
            Assert.That(took, Is.LessThan(TimeSpan.FromSeconds(5)), "answered within the line timeout");
            Assert.That(noteReply.GetProperty("kind").GetString(), Is.EqualTo("result"));
            Assert.That(noteReply.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("Forbidden"));
            Assert.That(noteReply.GetProperty("error").GetProperty("message").GetString(),
                Is.EqualTo("The check for Note did not finish within LineTimeout."));
            Assert.That(countReply.TryGetProperty("error", out _), Is.False, "the next line on the connection runs");
            Assert.That(code, Is.EqualTo(1), "-r exits 1 on Forbidden");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Refused", "Succeeded", "Refused" }),
                "the notes never ran");
        });
    }

    [Test]
    public async Task Stop_during_a_line_check_closes_without_reply()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = BuildWithNeverPolicy(TimeSpan.FromSeconds(30), entered);
        host.Services.GetRequiredService<AttachSetup>().StopWait = TimeSpan.FromSeconds(30);
        await host.StartAsync();

        var note = RemoteAsync("Note(x)");
        await entered.Task.WaitAsync(Wait.Patience);

        // the host's own shutdown timeout and the stop wait are 30 s: a stop that waited for the policy times out here
        await host.StopAsync().WaitAsync(Wait.Patience);
        var code = await note;
        await Wait.Until(() => AuditEvents.Count > 0, "the line is audited");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_out.ToString(), Is.Empty, "no reply");
            Assert.That(_error.ToString(), Does.Contain("The running app closed the connection."));
            Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("Refused"), "the line never ran");
        });
    }

    [Test]
    public async Task Require_authorization_racing_the_start_adds_no_name()
    {
        var host = Build();
        var mapping = host.MapAttach<CountQuery>();
        var setup = host.Services.GetRequiredService<AttachSetup>();
        setup.Seal();

        var late = Assert.Throws<InvalidOperationException>(() => mapping.RequireAuthorization("Missing"));
        var policies = host.Services.GetRequiredService<AttachPolicies>();
        Assert.DoesNotThrowAsync(() => policies.CheckAsync(host.Services), "no name was added");
        var map = AttachMap.Create(host.Services.GetRequiredService<ConsoleCommands>(), setup);
        var check = await map.CheckLineAsync(typeof(CountQuery), Principal("alice"), Timeout.InfiniteTimeSpan, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(late!.Message, Is.EqualTo(
                "RequireAuthorization must be called before the host runs: its policy names are checked when "
                + "RunOrProcessAsync or the host's start begins (MapAttach<CountQuery>().RequireAuthorization)."));
            Assert.That(check, Is.EqualTo(LineCheck.Passed), "the mapping gained no check");
        });
    }

    /// <summary>
    /// Calls <paramref name="call"/> on a pool thread and gives back the task it returned, without waiting for that task;
    /// fails after <see cref="Wait.Patience"/> when the call itself does not return.
    /// </summary>
    private static Task<Task<T>> ReturnedAsync<T>(Func<Task<T>> call) =>
        Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default)
            .WaitAsync(Wait.Patience);

    /// <summary>A requirement only <see cref="SlowHandler"/> meets.</summary>
    private sealed class SlowRequirement : IAuthorizationRequirement;

    /// <summary>Meets <see cref="SlowRequirement"/> once the task its <c>wait</c> gives has completed.</summary>
    private sealed class SlowHandler(Func<Task> wait) : AuthorizationHandler<SlowRequirement>
    {
        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SlowRequirement requirement)
        {
            await wait();
            context.Succeed(requirement);
        }
    }
}

// Types the startup message names (row 8 of F20): at namespace level, so their C# names start at the outer type. Not
// requests, so the scan does not make them commands.

/// <summary>An outer type with nested types.</summary>
internal sealed class Outer
{
    /// <summary>A nested type.</summary>
    internal sealed class Inner;

    /// <summary>A nested generic type.</summary>
    /// <typeparam name="T">Any type.</typeparam>
    internal sealed class Inner<T>;
}

/// <summary>A generic outer type with a nested type.</summary>
/// <typeparam name="T">Any type.</typeparam>
internal sealed class Outer<T>
{
    /// <summary>A nested type of a generic type.</summary>
    internal sealed class Inner;
}

/// <summary>A generic type.</summary>
/// <typeparam name="T">Any type.</typeparam>
internal sealed class Page<T>;

/// <summary>A type argument.</summary>
internal sealed record Order;
