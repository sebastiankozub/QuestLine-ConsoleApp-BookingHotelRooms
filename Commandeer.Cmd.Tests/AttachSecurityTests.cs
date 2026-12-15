using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Claims;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// Who may attach and how far (R8, design 6.13, D30-D33): the caller read from the pipe, checks per mapping, the limits
/// of a connection, the audit of every attempt and the client's trust in the pipe. The server is a test app in this
/// process, each test with its own app name; the slice's <c>Echo(a)</c> is this assembly's <c>Note(a)</c>. The caller
/// reader is replaced (<see cref="AttachSetup.ReadCaller"/>) where a test needs an anonymous or foreign caller.
/// </summary>
public class AttachSecurityTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private RecordingSink _sink = null!;
    private RecordingLoggerFactory _loggers = null!;
    private HandlerLog _log = null!;
    private CallerProbe _probe = null!;
    private StringWriter _out = null!;
    private StringWriter _error = null!;
    private string _appName = null!;
    private string _folder = null!;

    [SetUp]
    public void SetUp()
    {
        _sink = new RecordingSink();
        _loggers = new RecordingLoggerFactory();
        _log = new HandlerLog();
        _probe = new CallerProbe();
        _out = new StringWriter();
        _error = new StringWriter();
        _appName = "attach-security-tests-" + Guid.NewGuid().ToString("N")[..12];
        _folder = Path.Combine(Path.GetTempPath(), "commandeer-security-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void TearDown()
    {
        _loggers.Dispose();
        _out.Dispose();
        _error.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // an embedded app with the test's output, loggers, handler log and caller probe; attach on with the test's name
    private CommandeerApp CreateApp(Action<CommandeerApp> map, Action<AttachOptions>? options = null)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.AddOutput(_sink);
        app.Services.AddSingleton<ILoggerFactory>(_loggers);
        app.Services.AddSingleton(_log);
        app.Services.AddSingleton(_probe);
        app.EnableAttach(o =>
        {
            o.AppName = _appName;
            options?.Invoke(o);
        });
        map(app);
        return app;
    }

    private static Task<ICommandSession> BuildAsync(CommandeerApp app) =>
        app.BuildSessionAsync(typeof(AttachSecurityTests).Assembly);

    private Task<AttachConnection> ConnectAsync() =>
        AttachConnection.ConnectAsync(_appName, Environment.ProcessId).WaitAsync(Patience);

    private static async Task<string> SendAsync(AttachConnection client, string line) =>
        await client.SendAsync(line).WaitAsync(Patience) ?? throw new AssertionException($"No reply to {line}.");

    private static async Task<string> SendRawAsync(AttachConnection client, string request) =>
        await client.SendRawAsync(request).WaitAsync(Patience) ?? throw new AssertionException("No reply.");

    // the -r client, as TryRunClientAsync runs it, with the test's writers
    private Task<int?> Client(TextReader input, params string[] args) =>
        CommandeerAttach.RunClientAsync(args, o => o.AppName = _appName, input, _out, _error).WaitAsync(Patience);

    private Task<int?> Client(params string[] args) => Client(TextReader.Null, args);

    private static JsonElement Json(string reply) => JsonDocument.Parse(reply).RootElement;

    private static string Code(string reply) => Json(reply).GetProperty("error").GetProperty("code").GetString()!;

    private static string Message(string reply) => Json(reply).GetProperty("error").GetProperty("message").GetString()!;

    private static string Kind(string reply) => Json(reply).GetProperty("kind").GetString()!;

    private IReadOnlyList<LogEvent> AuditEvents => _loggers.Events.Where(e => e.Category == "Commandeer.Attach").ToList();

    private static async Task WaitUntil(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new AssertionException($"Timed out waiting until {what}.");
            await Task.Delay(10);
        }
    }

    // an authenticated principal with a name and roles, as a caller reader could give it
    private static ClaimsPrincipal Principal(string name, params string[] roles) =>
        new(new ClaimsIdentity(
            roles.Select(role => new Claim(ClaimTypes.Role, role)).Prepend(new Claim(ClaimTypes.Name, name)),
            authenticationType: "test"));

    // a request {"line":"Note(aaa...)"} of exactly the given number of UTF-8 bytes
    private static string RequestOfLength(int bytes)
    {
        var empty = JsonSerializer.Serialize(new { line = "Note()" });
        return JsonSerializer.Serialize(new { line = $"Note({new string('a', bytes - empty.Length)})" });
    }

    [Test]
    public async Task Configuration_cannot_widen_attach()
    {
        var app = CreateApp(app => app.MapAttach<NoteCommand>());
        app.Configuration["Commandeer:Attach:Enabled"] = "true";
        app.Configuration["Commandeer:Attach:MapAll"] = "true";
        app.Configuration["Commandeer:Attach:MaxLineLength"] = "999999";
        app.Configuration["Commandeer:Attach:OperatorsGroup"] = "x";
        await using var session = await BuildAsync(app);
        await using var client = await ConnectAsync();

        var secret = await SendAsync(client, "Secret()");
        var tooLong = await SendRawAsync(client, RequestOfLength(100 * 1024));

        Assert.Multiple(() =>
        {
            Assert.That(Code(secret), Is.EqualTo("UnknownCommand"), "MapAll in configuration mapped nothing");
            Assert.That(Kind(tooLong), Is.EqualTo("parseError"));
            Assert.That(Message(tooLong), Is.EqualTo("The request is longer than 65536 bytes."), "the limit is the code's");
            Assert.That(_sink.Outcomes, Is.Empty);
        });
    }

    [Test]
    public async Task Handler_sees_the_caller()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<WhoAmIQuery>()));
        await using var client = await ConnectAsync();

        var remote = Json(await SendAsync(client, "WhoAmI()")).GetProperty("value").GetString();
        var typed = (await session.ExecuteAsync("WhoAmI()")).Result.Value;

        var process = CommandeerApp.CreateBuilder(["-p", "WhoAmI()"]);
        var output = new StringWriter();
        process.Console.Output = output;
        var code = await CommandeerAppExtensions.RunOrProcessAsync(process, new StringWriter(), [typeof(AttachSecurityTests).Assembly]);
        var processed = Json(output.ToString().Trim()).GetProperty("value").GetString();

        Assert.Multiple(() =>
        {
            Assert.That(remote, Is.EqualTo($"{CurrentUser.Name}|True"), "through the pipe: the caller read from it");
            Assert.That(typed, Is.EqualTo($"{CurrentUser.Name}|False"), "typed: the process's own user");
            Assert.That(code, Is.EqualTo(0));
            Assert.That(processed, Is.EqualTo($"{CurrentUser.Name}|False"), "-p: the process's own user");
        });
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public async Task Linux_caller_has_its_uid_as_name_identifier()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<WhoAmIQuery>()));
        await using var client = await ConnectAsync();

        await SendAsync(client, "WhoAmI()");

        Assert.That(_probe.Caller!.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, Is.EqualTo(CurrentUser.UserId.ToString()));
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public async Task Windows_caller_has_its_groups_as_roles()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<WhoAmIQuery>()));
        await using var client = await ConnectAsync();

        await SendAsync(client, "WhoAmI()");
        var principal = _probe.Caller!.Principal;
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null).Translate(typeof(NTAccount)).Value;

        Assert.Multiple(() =>
        {
            Assert.That(principal, Is.InstanceOf<WindowsPrincipal>());
            Assert.That(principal.IsInRole(users), Is.True, users);
            Assert.That(_probe.Caller.IsRemote, Is.True);
        });
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public async Task Linux_caller_has_its_groups_as_roles()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<WhoAmIQuery>()));
        await using var client = await ConnectAsync();

        await SendAsync(client, "WhoAmI()");
        var principal = _probe.Caller!.Principal;

        Assert.Multiple(() =>
        {
            Assert.That(principal.IsInRole(CurrentUser.PrimaryGroupName), Is.True, CurrentUser.PrimaryGroupName);
            Assert.That(principal.FindAll(ClaimTypes.Role).Select(c => c.Value), Does.Contain(CurrentUser.PrimaryGroupName));
        });
    }

    [TestCase("none")]
    [TestCase("throws")]
    [TestCase("unauthenticated")]
    public async Task Anonymous_caller_is_refused(string reader)
    {
        var app = CreateApp(app => app.MapAttachAll());
        AttachExtensions.SetupOf(app).ReadCaller = reader switch
        {
            "none" => _ => null,
            "throws" => _ => throw new IOException("The client cannot be impersonated."),
            _ => _ => new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "nobody")])),
        };
        await using var session = await BuildAsync(app);
        await using var client = await ConnectAsync();

        var note = await SendAsync(client, "Note(a)");
        var help = await SendAsync(client, "Help()");
        var code = await Client("-r", "Note(b)");

        Assert.Multiple(() =>
        {
            foreach (var reply in new[] { note, help })
            {
                Assert.That(Kind(reply), Is.EqualTo("result"));
                Assert.That(Code(reply), Is.EqualTo("Forbidden"));
                Assert.That(Message(reply), Is.EqualTo("The caller could not be identified."));
            }

            Assert.That(code, Is.EqualTo(1), "the -r client exits 1");
            Assert.That(_sink.Outcomes, Is.Empty, "nothing reached the session");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Anonymous", "Anonymous", "Anonymous" }));
            Assert.That(AuditEvents.Select(e => e.Fields["Caller"]), Has.All.Null);
        });
    }

    [TestCase("one by one")]
    [TestCase("queries")]
    [TestCase("all")]
    public async Task Caller_failing_the_check_is_refused(string mapping)
    {
        var caller = Principal("alice");
        var app = CreateApp(app =>
        {
            var builder = mapping switch
            {
                "one by one" => app.MapAttach<CountQuery>(),
                "queries" => app.MapAttachQueries(),
                _ => app.MapAttachAll(),
            };
            builder.Require(p => p.IsInRole("ops"));
        });
        AttachExtensions.SetupOf(app).ReadCaller = _ => caller;
        await using var session = await BuildAsync(app);

        string refused;
        await using (var client = await ConnectAsync())
            refused = await SendAsync(client, "Count()");
        var refusedEvent = AuditEvents.Single();

        caller = Principal("bob", "ops");
        string admitted;
        await using (var client = await ConnectAsync())
            admitted = await SendAsync(client, "Count()");

        Assert.Multiple(() =>
        {
            Assert.That(Kind(refused), Is.EqualTo("result"));
            Assert.That(Code(refused), Is.EqualTo("Forbidden"));
            Assert.That(Message(refused), Is.EqualTo("Count is not allowed for alice."));
            Assert.That(refusedEvent.Fields["Outcome"], Is.EqualTo("Refused"));
            Assert.That(refusedEvent.Fields["Caller"], Is.EqualTo("alice"));
            Assert.That(refusedEvent.Fields["RequestType"], Is.EqualTo(nameof(CountQuery)));
            Assert.That(Json(admitted).GetProperty("value").GetInt32(), Is.EqualTo(1), "a caller with the role runs it");
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new CountQuery() }), "only the admitted line reached the session");
        });
    }

    [Test]
    public async Task Every_check_that_applies_must_pass()
    {
        var caller = Principal("alice", "ops");
        var app = CreateApp(app =>
        {
            app.MapAttach<CountQuery>().Require(p => p.IsInRole("ops")).Require(p => p.IsInRole("night"));
            app.MapAttach<NoteCommand>();
            app.MapAttachAll().Require(p => p.IsInRole("ops"));
            app.MapAttach<FailCommand>().Require(_ => throw new InvalidOperationException("The check broke."));
        });
        AttachExtensions.SetupOf(app).ReadCaller = _ => caller;
        await using var session = await BuildAsync(app);

        await using var opsClient = await ConnectAsync();
        var countWithOps = await SendAsync(opsClient, "Count()");
        var noteWithOps = await SendAsync(opsClient, "Note(a)");
        var failWithOps = await SendAsync(opsClient, "Fail()");

        caller = Principal("bob");
        await using var plainClient = await ConnectAsync();
        var noteWithout = await SendAsync(plainClient, "Note(b)");
        var help = Json(await SendAsync(plainClient, "Help()"));
        var exit = await plainClient.SendAsync("Exit()").WaitAsync(Patience);

        caller = Principal("carol", "ops", "night");
        await using var bothClient = await ConnectAsync();
        var countWithBoth = await SendAsync(bothClient, "Count()");
        var helpWithBoth = Json(await SendAsync(bothClient, "Help()"));

        Assert.Multiple(() =>
        {
            Assert.That(Message(countWithOps), Is.EqualTo("Count is not allowed for alice."), "both checks of one mapping");
            Assert.That(Kind(noteWithOps), Is.EqualTo("result"));
            Assert.That(noteWithOps, Does.Not.Contain("\"error\""), "Note passes its own mapping and MapAttachAll's check");
            Assert.That(Message(failWithOps), Is.EqualTo("Fail is not allowed for alice."), "a check that throws refuses");
            Assert.That(Message(noteWithout), Is.EqualTo("Note is not allowed for bob."), "mapped twice: MapAttachAll's check applies too");
            Assert.That(help.GetProperty("kind").GetString(), Is.EqualTo("help"), "Help() needs no check");
            Assert.That(help.GetProperty("value").EnumerateArray().Select(c => c.GetProperty("name").GetString()),
                Is.EqualTo(new[] { "Help", "Exit" }), "Help() lists only what the caller may run");
            Assert.That(exit, Is.Null, "Exit() needs no check");
            Assert.That(countWithBoth, Does.Not.Contain("\"error\""));
            Assert.That(helpWithBoth.GetProperty("value").EnumerateArray().Select(c => c.GetProperty("name").GetString()),
                Is.SupersetOf(new[] { "Boom", "Count", "Note", "Secret", "WhoAmI" }).And.Not.Contains("Fail"));
        });
    }

    [Test]
    public async Task Check_runs_for_each_line()
    {
        var calls = 0;
        var app = CreateApp(app => app.MapAttach<CountQuery>().Require(_ => Interlocked.Increment(ref calls) == 1));
        AttachExtensions.SetupOf(app).ReadCaller = _ => Principal("alice");
        await using var session = await BuildAsync(app);

        await using var client = await ConnectAsync();
        var first = await SendAsync(client, "Count()");
        var second = await SendAsync(client, "Count()");

        Assert.Multiple(() =>
        {
            Assert.That(Json(first).GetProperty("value").GetInt32(), Is.EqualTo(1), "the first line runs");
            Assert.That(Kind(second), Is.EqualTo("result"));
            Assert.That(Code(second), Is.EqualTo("Forbidden"));
            Assert.That(Message(second), Is.EqualTo("Count is not allowed for alice."));
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Succeeded", "Refused" }));
            Assert.That(calls, Is.EqualTo(2), "the check ran once per line");
        });
    }

    [Test]
    public async Task MapAttachAll_check_runs_only_for_the_lines_type()
    {
        var calls = 0;
        var app = CreateApp(app => app.MapAttachAll().Require(_ =>
        {
            Interlocked.Increment(ref calls);
            return true;
        }));
        AttachExtensions.SetupOf(app).ReadCaller = _ => Principal("alice");
        await using var session = await BuildAsync(app);

        await using var client = await ConnectAsync();
        var note = await SendAsync(client, "Note(a)");
        var exit = await client.SendAsync("Exit()").WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(note, Does.Not.Contain("\"error\""));
            Assert.That(exit, Is.Null, "Exit() ends the connection");
            Assert.That(calls, Is.EqualTo(1), "once, for Note's line: not per covered type at connect, not for Exit()");
        });
    }

    [Test]
    public async Task Caller_identity_is_disposed_with_its_connection()
    {
        DisposableIdentity? identity = null;
        var anonymous = false;
        var app = CreateApp(app => app.MapAttach<NoteCommand>());
        AttachExtensions.SetupOf(app).ReadCaller = _ =>
        {
            if (anonymous)
                return null;
            identity = new DisposableIdentity("alice");
            return new ClaimsPrincipal(identity);
        };
        await using var session = await BuildAsync(app);

        await using (var client = await ConnectAsync())
        {
            await SendAsync(client, "Note(a)");
            Assert.That(identity!.Disposed, Is.False, "kept while the connection is open");
        }

        await WaitUntil(() => identity.Disposed, "the identity is disposed");

        anonymous = true;
        string anonymousReply;
        await using (var client = await ConnectAsync())
            anonymousReply = await SendAsync(client, "Note(b)");

        Assert.Multiple(() =>
        {
            Assert.That(identity.Disposals, Is.EqualTo(1), "once");
            Assert.That(Code(anonymousReply), Is.EqualTo("Forbidden"), "an anonymous caller has nothing to dispose");
        });
    }

    // a caller reader that gives each new connection a DisposableIdentity named by the next of names, kept by name
    private static Func<Stream, ClaimsPrincipal?> Callers(ConcurrentDictionary<string, DisposableIdentity> identities, params string[] names)
    {
        var next = new ConcurrentQueue<string>(names);
        return _ =>
        {
            if (!next.TryDequeue(out var name))
                return null;
            var identity = new DisposableIdentity(name);
            identities[name] = identity;
            return new ClaimsPrincipal(identity);
        };
    }

    [Test]
    public async Task Caller_identity_outlives_a_line_running_at_stop()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "a" ? release.Task : Task.CompletedTask;
        var identities = new ConcurrentDictionary<string, DisposableIdentity>();
        var app = CreateApp(app => app.MapAttach<NoteCommand>());
        var setup = AttachExtensions.SetupOf(app);
        setup.ReadCaller = Callers(identities, "alice");
        await using var session = await BuildAsync(app);
        await using var client = await ConnectAsync();

        try
        {
            var reply = client.SendAsync("Note(a)");
            await WaitUntil(() => _log.Entries.Contains("start a"), "Note(a) runs");
            var alice = identities["alice"];

            var stopping = setup.Server!.DisposeAsync().AsTask();
            var replied = await reply.WaitAsync(Patience);
            await Task.Delay(200);
            var disposedWhileHeld = alice.Disposed;

            release.SetResult();
            await WaitUntil(() => alice.Disposed, "alice's identity is disposed");
            await stopping.WaitAsync(Patience);
            var events = AuditEvents;

            Assert.Multiple(() =>
            {
                Assert.That(replied, Is.Null, "no reply: the connection closed at once");
                Assert.That(disposedWhileHeld, Is.False, "kept while the handler runs");
                Assert.That(alice.Disposals, Is.EqualTo(1), "once, after the line ended");
                Assert.That(events, Has.Count.EqualTo(1));
                Assert.That(events.Single().Fields["Line"], Is.EqualTo("Note(a)"));
                Assert.That(events.Single().Fields["Outcome"], Is.EqualTo("Failed"), "it ran; the server stopped");
                Assert.That(events.Single().Fields["RequestType"], Is.EqualTo(nameof(NoteCommand)));
            });
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Test]
    public async Task Line_cancelled_by_stop_is_audited_as_failed()
    {
        var identities = new ConcurrentDictionary<string, DisposableIdentity>();
        bool? disposedWhenCancelled = null;
        _log.BeforeNote = async _ =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, _log.NoteToken);
            }
            catch (OperationCanceledException)
            {
                // the handler takes a moment to wind up once cancelled: the caller is still its own meanwhile
                _log.Entries.Enqueue("cancelled a");
                await Task.Delay(200);
                disposedWhenCancelled = identities["alice"].Disposed;
                throw;
            }
        };
        var app = CreateApp(app => app.MapAttach<NoteCommand>());
        var setup = AttachExtensions.SetupOf(app);
        setup.ReadCaller = Callers(identities, "alice");
        await using var session = await BuildAsync(app);
        await using var client = await ConnectAsync();

        var reply = client.SendAsync("Note(a)");
        await WaitUntil(() => _log.Entries.Contains("start a"), "Note(a) runs");

        await setup.Server!.DisposeAsync().AsTask().WaitAsync(Patience);
        await WaitUntil(() => identities["alice"].Disposed, "alice's identity is disposed");
        var replied = await reply.WaitAsync(Patience);
        var events = AuditEvents;

        Assert.Multiple(() =>
        {
            Assert.That(replied, Is.Null, "no reply: the connection closed");
            Assert.That(_log.Entries, Has.Some.EqualTo("cancelled a"), "the handler saw the stop on its token");
            Assert.That(_log.Entries, Has.None.EqualTo("end a"));
            Assert.That(disposedWhenCancelled, Is.False, "disposed only after the handler ended");
            Assert.That(identities["alice"].Disposals, Is.EqualTo(1));
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events.Single().Fields["Line"], Is.EqualTo("Note(a)"));
            Assert.That(events.Single().Fields["Outcome"], Is.EqualTo("Failed"), "it started, so it ran");
            Assert.That(events.Single().Fields["RequestType"], Is.EqualTo(nameof(NoteCommand)));
        });
    }

    [Test]
    public async Task Line_waiting_at_stop_is_released_at_once()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "a" ? release.Task : Task.CompletedTask;
        var identities = new ConcurrentDictionary<string, DisposableIdentity>();
        var app = CreateApp(app => app.MapAttach<NoteCommand>());
        var setup = AttachExtensions.SetupOf(app);
        setup.ReadCaller = Callers(identities, "alice", "bob");
        await using var session = await BuildAsync(app);
        await using var aliceClient = await ConnectAsync();
        await using var bobClient = await ConnectAsync();

        try
        {
            var aliceReply = aliceClient.SendAsync("Note(a)");
            await WaitUntil(() => _log.Entries.Contains("start a"), "Note(a) runs");
            var bobReply = bobClient.SendAsync("Note(b)");
            await WaitUntil(() => identities.ContainsKey("bob"), "bob's line arrived");
            await Task.Delay(200);
            var alice = identities["alice"];
            var bob = identities["bob"];

            var stopping = setup.Server!.DisposeAsync().AsTask();
            await WaitUntil(() => bob.Disposed, "bob's identity is disposed while Note(a) is held");
            var aliceDisposedWhileHeld = alice.Disposed;
            var bobEvent = AuditEvents.SingleOrDefault(e => (string?)e.Fields["Line"] == "Note(b)");

            release.SetResult();
            await WaitUntil(() => alice.Disposed, "alice's identity is disposed");
            await stopping.WaitAsync(Patience);
            var replies = await Task.WhenAll(aliceReply, bobReply).WaitAsync(Patience);
            await Task.Delay(200);
            var events = AuditEvents;

            Assert.Multiple(() =>
            {
                Assert.That(replies, Is.EqualTo(new string?[] { null, null }), "no reply: the connections closed");
                Assert.That(_log.Entries, Has.None.EqualTo("start b"), "the waiting line never ran");
                Assert.That(aliceDisposedWhileHeld, Is.False, "alice's line was still running");
                Assert.That(bobEvent?.Fields["Outcome"], Is.EqualTo("Refused"), "audited without waiting for Note(a)");
                Assert.That(alice.Disposals, Is.EqualTo(1));
                Assert.That(bob.Disposals, Is.EqualTo(1));
                Assert.That(events, Has.Count.EqualTo(2), "never left out");
                Assert.That(events.Single(e => (string?)e.Fields["Line"] == "Note(a)").Fields["Outcome"], Is.EqualTo("Failed"));
            });
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Test]
    public async Task Stop_wait_bounds_dispose_not_the_running_line()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "a" ? release.Task : Task.CompletedTask;
        var identities = new ConcurrentDictionary<string, DisposableIdentity>();
        var app = CreateApp(app => app.MapAttach<NoteCommand>());
        var setup = AttachExtensions.SetupOf(app);
        setup.ReadCaller = Callers(identities, "alice");
        setup.StopWait = TimeSpan.FromMilliseconds(200);
        await using var session = await BuildAsync(app);
        await using var client = await ConnectAsync();

        try
        {
            _ = client.SendAsync("Note(a)");
            await WaitUntil(() => _log.Entries.Contains("start a"), "Note(a) runs");
            var alice = identities["alice"];

            var watch = Stopwatch.StartNew();
            await setup.Server!.DisposeAsync().AsTask().WaitAsync(Patience);
            var took = watch.Elapsed;
            var disposedAfterStop = alice.Disposed;

            release.SetResult();
            await WaitUntil(() => alice.Disposed, "alice's identity is disposed");

            Assert.Multiple(() =>
            {
                Assert.That(took, Is.LessThan(TimeSpan.FromSeconds(3)), "about the stop wait, well under Patience");
                Assert.That(disposedAfterStop, Is.False, "the line still runs, with its caller");
                Assert.That(alice.Disposals, Is.EqualTo(1));
            });
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Test]
    public void SameUser_admits_only_the_apps_account()
    {
        var (type, own, other) = OperatingSystem.IsWindows()
            ? (ClaimTypes.PrimarySid, WindowsIdentity.GetCurrent().User!.Value, "S-1-5-21-1111111111-2222222222-3333333333-1001")
            : (ClaimTypes.NameIdentifier, CurrentUser.UserId.ToString(), (CurrentUser.UserId + 1).ToString());

        var ownPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(type, own)], "test"));
        var otherPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(type, other)], "test"));
        var unauthenticated = new ClaimsPrincipal(new ClaimsIdentity([new Claim(type, own)]));

        Assert.Multiple(() =>
        {
            Assert.That(AttachChecks.SameUser(ownPrincipal), Is.True);
            Assert.That(AttachChecks.SameUser(otherPrincipal), Is.False);
            Assert.That(AttachChecks.SameUser(unauthenticated), Is.False);
            Assert.That(AttachChecks.SameUser(null!), Is.False);
            if (OperatingSystem.IsWindows())
                Assert.That(AttachChecks.SameUser(new WindowsPrincipal(WindowsIdentity.GetCurrent())), Is.True);
        });
    }

    [Test]
    public async Task SameUser_admits_the_caller_read_from_the_pipe()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttachAll().Require(AttachChecks.SameUser)));
        await using var client = await ConnectAsync();

        var reply = await SendAsync(client, "Note(a)");

        Assert.That(reply, Does.Not.Contain("\"error\""));
    }

    [Test]
    public async Task Refused_attempt_is_audited()
    {
        var anonymous = false;
        var app = CreateApp(app =>
        {
            app.MapAttach<NoteCommand>();
            app.MapAttach<FailCommand>();
            app.MapAttach<CountQuery>().Require(_ => false);
        }, o =>
        {
            o.MaxLineLength = 1024;
            o.LineTimeout = TimeSpan.FromMilliseconds(200);
        });
        AttachExtensions.SetupOf(app).ReadCaller = stream => anonymous ? null : AttachCaller.Read(stream);
        await using var session = await BuildAsync(app);

        await using (var client = await ConnectAsync())
        {
            await SendAsync(client, "Note(a)");
            await SendAsync(client, "Fail()");
            await SendAsync(client, "Secret()");
            await SendAsync(client, "Count()");
            Assert.That(AuditEvents.Last().Fields["Outcome"], Is.EqualTo("Refused"), "written before the reply");
            await SendRawAsync(client, RequestOfLength(1025));
        }

        anonymous = true;
        await using (var client = await ConnectAsync())
            await SendAsync(client, "Note(b)");
        anonymous = false;

        await using (var stream = await AttachEndpoint.ConnectAsync(_appName, Environment.ProcessId, Patience, CancellationToken.None))
        {
            await stream.WriteAsync("{\"line\":\"No"u8.ToArray());
            await stream.FlushAsync();
            await WaitUntil(() => AuditEvents.Count == 7, "the partial line times out");
        }

        var events = AuditEvents;
        Assert.Multiple(() =>
        {
            Assert.That(events.Select(e => e.Category), Has.All.EqualTo("Commandeer.Attach"));
            Assert.That(events.Select(e => e.Fields["Outcome"]),
                Is.EqualTo(new[] { "Succeeded", "Failed", "Unmapped", "Refused", "TooLong", "Anonymous", "TimedOut" }));
            Assert.That(events.Select(e => e.Fields["Caller"]),
                Is.EqualTo(new object?[] { CurrentUser.Name, CurrentUser.Name, CurrentUser.Name, CurrentUser.Name, CurrentUser.Name, null, CurrentUser.Name }));
            Assert.That(events.Select(e => e.Fields["RequestType"]),
                Is.EqualTo(new object?[] { nameof(NoteCommand), nameof(FailCommand), null, nameof(CountQuery), null, null, null }));
            Assert.That(events.Take(4).Select(e => e.Fields["Line"]), Is.EqualTo(new[] { "Note(a)", "Fail()", "Secret()", "Count()" }));
            Assert.That(events[5].Fields["Line"], Is.EqualTo("Note(b)"));
            Assert.That(events[6].Fields["Line"], Is.EqualTo("{\"line\":\"No"));
            Assert.That(events.Select(e => e.Fields["DurationMs"]), Has.All.InstanceOf<long>());
        });
    }

    [Test]
    public async Task Oversized_line_is_refused()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>(), o => o.MaxLineLength = 1024));

        // at the limit it runs
        string atLimit;
        await using (var client = await ConnectAsync())
            atLimit = await SendRawAsync(client, RequestOfLength(1024));

        // one byte over, without its newline: refused at once, nothing more is read
        string? withoutNewline, afterWithout;
        await using (var raw = await AttachEndpoint.ConnectAsync(_appName, Environment.ProcessId, Patience, CancellationToken.None))
        {
            using var reader = new StreamReader(raw, new UTF8Encoding(false), false, leaveOpen: true);
            var reading = reader.ReadLineAsync();
            await raw.WriteAsync(Encoding.UTF8.GetBytes(RequestOfLength(1025)));
            await raw.FlushAsync();
            withoutNewline = await reading.WaitAsync(Patience);
            afterWithout = await reader.ReadLineAsync().WaitAsync(Patience);
        }

        // one byte over, with its newline
        string withNewline;
        string? afterWith;
        await using (var client = await ConnectAsync())
        {
            withNewline = await SendRawAsync(client, RequestOfLength(1025));
            afterWith = await client.ReadReplyAsync().WaitAsync(Patience);
        }

        // the -r client exits 2
        var script = Path.Combine(_folder, "long.cmdr");
        await File.WriteAllTextAsync(script, $"Note({new string('a', 1100)})\n");
        var code = await Client("-r", "--script", script);

        var tooLong = AuditEvents.Where(e => (string?)e.Fields["Outcome"] == "TooLong").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(atLimit, Does.Not.Contain("\"error\""), "1024 bytes fit");
            foreach (var reply in new[] { withoutNewline, withNewline })
            {
                Assert.That(Kind(reply!), Is.EqualTo("parseError"));
                Assert.That(Code(reply!), Is.EqualTo("Validation"));
                Assert.That(Message(reply!), Is.EqualTo("The request is longer than 1024 bytes."));
            }

            Assert.That(afterWithout, Is.Null, "the connection closed");
            Assert.That(afterWith, Is.Null, "the connection closed");
            Assert.That(code, Is.EqualTo(2));
            Assert.That(tooLong, Has.Count.EqualTo(3));
            Assert.That(tooLong.Select(e => Encoding.UTF8.GetByteCount((string)e.Fields["Line"]!)), Has.All.EqualTo(1024), "cut to the limit");
            Assert.That(_sink.Requests.ToList(), Has.Count.EqualTo(1), "only the line at the limit ran");
        });
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(16 * 1024 * 1024 + 1)]
    [TestCase(int.MaxValue)]
    public void MaxLineLength_out_of_range_fails_at_startup(int length)
    {
        var started = false;
        var app = CreateApp(app => app.MapAttach<NoteCommand>(), o => o.MaxLineLength = length);
        app.OnStart(_ =>
        {
            started = true;
            return Task.CompletedTask;
        });

        var error = Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => BuildAsync(app));

        Assert.Multiple(() =>
        {
            Assert.That(error!.ParamName, Is.EqualTo("AttachOptions.MaxLineLength"));
            Assert.That(error.Message, Does.Contain("AttachOptions.MaxLineLength"));
            Assert.That(error.Message, Does.Contain("1 byte to 16 MiB"));
            Assert.That(started, Is.False, "no OnStart action ran");
            Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.False);
        });
    }

    [Test]
    public async Task Long_line_within_a_large_limit_is_read()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>(),
            o => o.MaxLineLength = 16 * 1024 * 1024));
        await using var client = await ConnectAsync();

        var longRequest = RequestOfLength(1024 * 1024);
        var longText = JsonDocument.Parse(longRequest).RootElement.GetProperty("line").GetString()![5..^1];
        var longReply = await SendRawAsync(client, longRequest);
        var shortReply = await SendRawAsync(client, RequestOfLength(20));

        Assert.Multiple(() =>
        {
            Assert.That(Kind(longReply), Is.EqualTo("result"));
            Assert.That(longReply, Does.Not.Contain("\"error\""));
            Assert.That(Kind(shortReply), Is.EqualTo("result"));
            Assert.That(_sink.Requests.ToList(), Has.Count.EqualTo(2));
            Assert.That(((NoteCommand)_sink.Requests.First()).Text, Is.EqualTo(longText), "the long line's text is whole");
        });
    }

    [Test]
    public async Task Line_timeout_closes_the_connection()
    {
        await using (var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>(),
            o => o.LineTimeout = TimeSpan.FromMilliseconds(200))))
        {
            await using var raw = await AttachEndpoint.ConnectAsync(_appName, Environment.ProcessId, Patience, CancellationToken.None);
            await raw.WriteAsync("{\"line\":\"Note("u8.ToArray());
            await raw.FlushAsync();

            using var reader = new StreamReader(raw, new UTF8Encoding(false), false, leaveOpen: true);
            var after = await reader.ReadLineAsync().WaitAsync(Patience);

            Assert.Multiple(() =>
            {
                Assert.That(after, Is.Null, "the server closed the connection");
                Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("TimedOut"));
                Assert.That(_sink.Outcomes, Is.Empty);
            });
        }

        // a remote line that waits behind a typed command longer than the timeout is dropped before it runs
        _appName += "-prompt";
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "typed" ? release.Task : Task.CompletedTask;
        var input = new BlockingInput();
        var app = CreateApp(app => app.MapAttach<NoteCommand>(), o => o.LineTimeout = TimeSpan.FromMilliseconds(200));
        app.Console.Output = new StringWriter();
        app.Input = input;

        var running = Task.Run(() => app.RunAsync(typeof(AttachSecurityTests).Assembly));
        try
        {
            await WaitUntil(() => AttachEndpoint.Exists(_appName, Environment.ProcessId), "the pipe is open");
            input.Give("Note(typed)");
            await WaitUntil(() => _log.Entries.Contains("start typed"), "the typed line runs");

            var code = await Client("-r", "Note(remote)");
            release.SetResult();
            await WaitUntil(() => _log.Entries.Contains("end typed"), "the typed line ends");
            await Task.Delay(200);

            Assert.Multiple(() =>
            {
                Assert.That(code, Is.EqualTo(70));
                Assert.That(_error.ToString().Trim(), Is.EqualTo(AttachClient.ClosedMessage));
                Assert.That(_log.Entries, Has.None.EqualTo("start remote"), "the waiting line never ran");
                Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("typed") }), "the typed command is unaffected");
                Assert.That(AuditEvents.Last().Fields["Outcome"], Is.EqualTo("TimedOut"));
                Assert.That(AuditEvents.Last().Fields["Line"], Is.EqualTo("Note(remote)"));
            });
        }
        finally
        {
            release.TrySetResult();
            input.Give("Exit()");
            await running.WaitAsync(Patience);
        }
    }

    [Test]
    public async Task Embedded_line_waiting_for_the_session_times_out()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "typed" ? release.Task : Task.CompletedTask;
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>(),
            o => o.LineTimeout = TimeSpan.FromMilliseconds(200)));

        var typed = session.ExecuteAsync("Note(typed)");
        await WaitUntil(() => _log.Entries.Contains("start typed"), "the local line runs");

        var releasing = Task.Delay(500).ContinueWith(_ => release.SetResult());
        var code = await Client("-r", "Note(remote)");
        await releasing;
        var typedOutcome = await typed.WaitAsync(Patience);
        await Task.Delay(200);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo(AttachClient.ClosedMessage));
            Assert.That(_log.Entries, Has.None.EqualTo("start remote"), "the waiting line never ran");
            Assert.That(AuditEvents.Last().Fields["Outcome"], Is.EqualTo("TimedOut"));
            Assert.That(AuditEvents.Last().Fields["Line"], Is.EqualTo("Note(remote)"));
            Assert.That(typedOutcome.Result.IsSuccess, Is.True, "the local line is unaffected");
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("typed") }));
        });
    }

    [Test]
    public async Task Embedded_line_waiting_briefly_runs()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "typed" ? release.Task : Task.CompletedTask;
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>(),
            o => o.LineTimeout = TimeSpan.FromMilliseconds(200)));

        var typed = session.ExecuteAsync("Note(typed)");
        await WaitUntil(() => _log.Entries.Contains("start typed"), "the local line runs");

        await using var client = await ConnectAsync();
        var remote = client.SendAsync("Note(remote)");
        await Task.Delay(50);
        release.SetResult();
        var reply = await remote.WaitAsync(Patience);
        await typed.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(reply, Is.Not.Null.And.Not.Contain("\"error\""), "answered");
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("typed"), new NoteCommand("remote") }),
                "it ran after the local line");
            Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("Succeeded"));
        });
    }

    [Test]
    public async Task Idle_connection_is_closed()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>(),
            o => o.IdleTimeout = TimeSpan.FromMilliseconds(200)));

        // nothing sent
        var silent = Stopwatch.StartNew();
        string? silentRead;
        await using (var client = await ConnectAsync())
            silentRead = await client.ReadReplyAsync().WaitAsync(Patience);
        silent.Stop();

        // one line, then nothing
        string first;
        string? afterFirst;
        await using (var client = await ConnectAsync())
        {
            first = await SendAsync(client, "Note(a)");
            afterFirst = await client.ReadReplyAsync().WaitAsync(Patience);
        }

        // lines within the timeout keep it open
        var replies = new List<string>();
        await using (var client = await ConnectAsync())
        {
            for (var i = 0; i < 5; i++)
            {
                replies.Add(await SendAsync(client, $"Note(k{i})"));
                await Task.Delay(100);
            }
        }

        // the -r prompt reconnects when the next line is typed
        var input = new BlockingInput();
        var prompt = Client(input, "-r");
        input.Give("Note(p1)");
        await WaitUntil(() => _sink.Requests.Contains(new NoteCommand("p1")), "the first prompt line runs");
        await Task.Delay(500);
        input.Give("Note(p2)");
        await WaitUntil(() => _sink.Requests.Contains(new NoteCommand("p2")), "the second prompt line runs");
        input.Give(null);
        var promptCode = await prompt;

        Assert.Multiple(() =>
        {
            Assert.That(silentRead, Is.Null, "closed");
            Assert.That(silent.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(150)));
            Assert.That(Kind(first), Is.EqualTo("result"));
            Assert.That(afterFirst, Is.Null, "closed after the line");
            Assert.That(replies.Select(Kind), Is.EqualTo(Enumerable.Repeat("result", 5)), "every line within the timeout answered");
            Assert.That(promptCode, Is.EqualTo(0));
            Assert.That(AuditEvents, Has.Count.EqualTo(8), "one per line; the idle closes wrote nothing");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Has.All.EqualTo("Succeeded"));
        });
    }

    [Test]
    public async Task Token_field_is_refused()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>()));
        await using var client = await ConnectAsync();

        var reply = await SendRawAsync(client, "{\"line\":\"Note(a)\",\"token\":\"x\"}");
        var after = await client.ReadReplyAsync().WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(Kind(reply), Is.EqualTo("parseError"));
            Assert.That(Code(reply), Is.EqualTo("Validation"));
            Assert.That(Message(reply), Is.EqualTo("Tokens are not supported yet."));
            Assert.That(after, Is.Null, "the connection closed");
            Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("Refused"));
            Assert.That(_sink.Outcomes, Is.Empty, "the line did not run");
        });
    }

    [Test]
    public async Task Line_ended_by_closing_session_is_audited()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "a" ? release.Task : Task.CompletedTask;
        var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>()));

        await using var runningClient = await ConnectAsync();
        await using var waitingClient = await ConnectAsync();
        var runningReply = runningClient.SendAsync("Note(a)");
        await WaitUntil(() => _log.Entries.Contains("start a"), "the first line runs");
        var waitingReply = waitingClient.SendAsync("Note(b)");
        await Task.Delay(200);

        var disposing = session.DisposeAsync().AsTask();
        await WaitUntil(() => session.IsClosed, "the session is closed");
        release.SetResult();
        await disposing.WaitAsync(Patience);

        var replies = await Task.WhenAll(runningReply, waitingReply).WaitAsync(Patience);
        var events = AuditEvents;

        Assert.Multiple(() =>
        {
            Assert.That(replies, Is.EqualTo(new string?[] { null, null }), "no reply: the connections closed");
            Assert.That(_log.Entries, Has.None.EqualTo("start b"), "the waiting line never ran");
            Assert.That(events, Has.Count.EqualTo(2), "never left out");
            Assert.That(events.Single(e => (string?)e.Fields["Line"] == "Note(a)").Fields["Outcome"], Is.EqualTo("Failed"), "it was running");
            Assert.That(events.Single(e => (string?)e.Fields["Line"] == "Note(b)").Fields["Outcome"], Is.EqualTo("Refused"), "it never ran");
        });
    }

    [Test]
    public async Task Persistent_listener_fault_backs_off()
    {
        // the default back-off: a handful of tries in a second, and the session goes on
        var slow = new FaultyListener(_ => false);
        var app = CreateApp(app => app.MapAttach<NoteCommand>());
        AttachExtensions.SetupOf(app).Listen = (_, _) => slow;
        await using (var session = await BuildAsync(app))
        {
            await Task.Delay(1000);
            var tries = slow.Calls;
            var outcome = await session.ExecuteAsync("Note(x)");

            Assert.Multiple(() =>
            {
                Assert.That(tries, Is.InRange(2, 8), "no busy loop");
                Assert.That(outcome.Result.IsSuccess, Is.True, "the session keeps running");
            });
        }

        // ten failures in a row stop it; a successful accept starts the count again
        var failing = new FaultyListener(_ => false);
        var recovering = new FaultyListener(call => call == 10);
        foreach (var listener in new[] { failing, recovering })
        {
            _appName = "attach-security-tests-" + Guid.NewGuid().ToString("N")[..12];
            var fast = CreateApp(app => app.MapAttach<NoteCommand>());
            AttachExtensions.SetupOf(fast).Listen = (_, _) => listener;
            AttachExtensions.SetupOf(fast).AcceptBackOff = TimeSpan.FromMilliseconds(1);
            await using var session = await BuildAsync(fast);
            await WaitUntil(() => listener.Calls >= (listener == failing ? 10 : 20), "the listener is tried");
            await Task.Delay(300);
        }

        Assert.Multiple(() =>
        {
            Assert.That(failing.Calls, Is.EqualTo(10), "stopped after ten failures in a row");
            Assert.That(recovering.Calls, Is.EqualTo(20), "nine failures, one client, then ten failures");
        });
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public async Task Client_refuses_a_pipe_it_does_not_trust()
    {
        // another user's pipe by the app's name with an ACL open to everyone: its server is not the pid in its name
        var pid = Environment.ProcessId + 300_000;
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        var instances = Enumerable.Range(0, 4)
            .Select(_ => NamedPipeServerStreamAcl.Create(AttachEndpoint.PipeName(_appName, pid), PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security))
            .ToList();
        var waits = instances.Select(pipe => pipe.WaitForConnectionAsync()).ToList();

        try
        {
            var found = await Client("-r", "Note(a)");
            var foundError = _error.ToString().Trim();
            _error.GetStringBuilder().Clear();
            var chosen = await Client("-r", "Note(a)", "--pid", pid.ToString());
            var chosenError = _error.ToString().Trim();

            // whatever reached the squatter: nothing, the client left without writing
            var received = 0;
            foreach (var (pipe, wait) in instances.Zip(waits))
            {
                if (!wait.IsCompleted)
                    continue;
                try
                {
                    await wait;
                    var buffer = new byte[64];
                    received += await pipe.ReadAsync(buffer).AsTask().WaitAsync(Patience);
                }
                catch (IOException)
                {
                    // the client is gone
                }
            }

            var message = $"The attach pipe of {_appName} (pid {pid}) is not owned by that process; nothing was sent.";
            Assert.Multiple(() =>
            {
                Assert.That(found, Is.EqualTo(70));
                Assert.That(foundError, Is.EqualTo(message));
                Assert.That(chosen, Is.EqualTo(70));
                Assert.That(chosenError, Is.EqualTo(message));
                Assert.That(received, Is.Zero, "nothing was sent");
                Assert.That(_out.ToString(), Is.Empty);
            });
        }
        finally
        {
            foreach (var pipe in instances)
                await pipe.DisposeAsync();
        }
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public async Task Client_refuses_a_socket_it_does_not_trust()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>()));
        await using var stream = await AttachEndpoint.ConnectAsync(_appName, Environment.ProcessId, Patience, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(AttachEndpoint.IsTrusted(stream, Environment.ProcessId, CurrentUser.UserId), Is.True);
            Assert.That(AttachEndpoint.IsTrusted(stream, Environment.ProcessId, CurrentUser.UserId + 1), Is.False, "another user's socket");
            Assert.That(AttachEndpoint.IsTrusted(stream, Environment.ProcessId + 300_000, CurrentUser.UserId), Is.False, "another process");
        });
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public async Task Operators_group_is_admitted_on_Windows()
    {
        const string users = "S-1-5-32-545";
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>(), o => o.OperatorsGroup = users));

        await using var pipe = new NamedPipeClientStream(".", AttachEndpoint.PipeName(_appName, Environment.ProcessId),
            PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000);
        var acl = pipe.GetAccessControl();
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        using var identity = WindowsIdentity.GetCurrent();

        Assert.Multiple(() =>
        {
            Assert.That(rules.Where(r => r.AccessControlType == AccessControlType.Allow).Select(r => r.IdentityReference.Value),
                Is.EquivalentTo(new[] { identity.User!.Value, users }), "the user and the group");
            Assert.That(rules.Where(r => r.AccessControlType == AccessControlType.Deny).Select(r => r.IdentityReference.Value),
                Is.EqualTo(new[] { AttachEndpoint.NetworkSid }), "NETWORK is denied");
            Assert.That(rules.Single(r => r.IdentityReference.Value == users).PipeAccessRights & PipeAccessRights.CreateNewInstance,
                Is.EqualTo((PipeAccessRights)0), "the group cannot stand in for the app");
            Assert.That(acl.GetOwner(typeof(SecurityIdentifier)), Is.EqualTo(identity.User));
        });
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public async Task Operators_group_is_admitted_on_Linux()
    {
        // a secondary group, so the chown is seen; a runtime folder of the test's own, so no earlier folder counts
        var (group, gid) = CurrentUser.SecondaryGroup;
        var runtime = Path.Combine("/tmp", "cmdr-" + Guid.NewGuid().ToString("N")[..8]);
        var app = CreateApp(app => app.MapAttach<NoteCommand>(), o => o.OperatorsGroup = group);
        AttachExtensions.SetupOf(app).Listen = (name, pid) => AttachEndpoint.Listen(name, pid, group, runtime);

        try
        {
            await using var session = await BuildAsync(app);
            var path = AttachEndpoint.SocketPath(_appName, Environment.ProcessId, runtime, CurrentUser.UserId);
            var folder = Path.GetDirectoryName(path)!;

            Assert.Multiple(() =>
            {
                Assert.That(File.GetUnixFileMode(folder), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite
                    | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute), "folder 0750");
                Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite
                    | UnixFileMode.GroupRead | UnixFileMode.GroupWrite), "socket 0660");
                Assert.That(GroupOf(folder), Is.EqualTo(gid), "the folder is the operators group's");
                Assert.That(GroupOf(path), Is.EqualTo(gid), "the socket is the operators group's");
            });
        }
        finally
        {
            Directory.Delete(runtime, recursive: true);
        }
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    [NonParallelizable]
    public async Task Client_refuses_a_socket_of_another_user()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>()));

        // the client expects another uid than the socket's peer has: the socket stands for one of another user (D34)
        var trusted = AttachEndpoint.TrustedUserId;
        AttachEndpoint.TrustedUserId = () => CurrentUser.UserId + 1;
        int? code;
        try
        {
            code = await Client("-r", "Note(a)");
        }
        finally
        {
            AttachEndpoint.TrustedUserId = trusted;
        }

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo(
                $"The attach pipe of {_appName} (pid {Environment.ProcessId}) is not owned by that process; nothing was sent."));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_log.Entries, Has.None.EqualTo("start a"), "Note never ran");
            Assert.That(_sink.Outcomes, Is.Empty);
        });
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    [NonParallelizable]
    public async Task Socket_of_the_app_account_is_trusted()
    {
        await using var session = await BuildAsync(CreateApp(app => app.MapAttach<NoteCommand>()));

        // the client expects another uid than the socket's peer has, and names the peer's account as the app account
        var trusted = AttachEndpoint.TrustedUserId;
        AttachEndpoint.TrustedUserId = () => CurrentUser.UserId + 1;
        int? named;
        string namedError;
        int? alone;
        try
        {
            named = await Client("-r", "Note(a)", "--app-account", CurrentUser.Name);
            namedError = _error.ToString();
            _error.GetStringBuilder().Clear();
            alone = await Client("-r", "Note(b)");
        }
        finally
        {
            AttachEndpoint.TrustedUserId = trusted;
        }

        Assert.Multiple(() =>
        {
            Assert.That(named, Is.EqualTo(0), namedError);
            Assert.That(_log.Entries, Does.Contain("start a"), "Note(a) ran");
            Assert.That(alone, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo(
                $"The attach pipe of {_appName} (pid {Environment.ProcessId}) is not owned by that process; nothing was sent."));
            Assert.That(_log.Entries, Has.None.EqualTo("start b"), "Note(b) never ran");
        });
    }

    // the gid of a file, as stat reports it
    private static uint GroupOf(string path)
    {
        using var stat = Process.Start(new ProcessStartInfo("stat", ["-c", "%g", path]) { RedirectStandardOutput = true })!;
        var gid = stat.StandardOutput.ReadToEnd().Trim();
        stat.WaitForExit();
        return uint.Parse(gid);
    }

    [Test]
    public void Unknown_operators_group_fails_at_startup()
    {
        var started = false;
        var app = CreateApp(app => app.MapAttach<NoteCommand>(), o => o.OperatorsGroup = "commandeer-no-such-group-x1");
        app.OnStart(_ =>
        {
            started = true;
            return Task.CompletedTask;
        });

        var error = Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(app));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain("commandeer-no-such-group-x1"));
            Assert.That(error.Message, Does.Contain("OperatorsGroup"));
            Assert.That(started, Is.False, "no OnStart action ran");
            Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.False);
        });
    }

    [Test]
    public async Task Async_check_that_faults_refuses()
    {
        var asyncCalls = 0;
        var app = CreateApp(app =>
        {
            app.MapAttach<CountQuery>().Require(_ => false).RequireAsync(_ =>
            {
                Interlocked.Increment(ref asyncCalls);
                return Task.FromResult(true);
            });
            app.MapAttach<NoteCommand>().Require(_ => true).RequireAsync(async _ =>
            {
                await Task.Yield();
                return true;
            });
            app.MapAttach<FailCommand>().RequireAsync(async _ =>
            {
                await Task.Yield();
                throw new InvalidOperationException("The check broke.");
            });
            app.MapAttach<BoomCommand>().RequireAsync(_ => throw new InvalidOperationException("The check broke at once."));
        });
        AttachExtensions.SetupOf(app).ReadCaller = _ => Principal("alice");
        await using var session = await BuildAsync(app);

        await using var client = await ConnectAsync();
        var count = await SendAsync(client, "Count()");
        var note = await SendAsync(client, "Note(a)");
        var fail = await SendAsync(client, "Fail()");
        var boom = await SendAsync(client, "Boom()");

        Assert.Multiple(() =>
        {
            Assert.That(Message(count), Is.EqualTo("Count is not allowed for alice."), "the sync check refuses first");
            Assert.That(asyncCalls, Is.EqualTo(0), "the async check after it is not awaited");
            Assert.That(note, Does.Not.Contain("\"error\""), "a sync and an async check that pass");
            Assert.That(Code(fail), Is.EqualTo("Forbidden"), "a faulted async check");
            Assert.That(Message(fail), Is.EqualTo("Fail is not allowed for alice."));
            Assert.That(Code(boom), Is.EqualTo("Forbidden"), "an async check that throws before returning a task");
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }), "only the admitted line ran");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]),
                Is.EqualTo(new[] { "Refused", "Succeeded", "Refused", "Refused" }));
        });
    }

    [Test]
    public async Task Help_bound_leaves_out_only_unfinished_checks()
    {
        var never = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var setup = new AttachSetup(() => null);
        setup.Mapped.Add((typeof(NoteCommand), new AttachRequestBuilder().RequireAsync(_ => never.Task)));
        setup.Mapped.Add((typeof(CountQuery), new AttachRequestBuilder().Require(_ => true)));
        setup.Mapped.Add((typeof(FailCommand), new AttachRequestBuilder().Require(_ => false)));
        using var services = new ServiceCollection().AddCommandeer(typeof(AttachSecurityTests).Assembly).BuildServiceProvider();
        var commands = services.GetRequiredService<ConsoleCommands>();
        var map = AttachMap.Create(commands, setup);

        var listing = map.ForAsync(Principal("alice"), TimeSpan.Zero, CancellationToken.None);
        var returned = listing.IsCompleted;
        var listed = (await listing.WaitAsync(Patience)).Help.Select(c => c.Name).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(returned, Is.True, "the call does not wait for the unfinished check");
            Assert.That(listed, Is.EqualTo(new[] { "Count", "Help", "Exit" }));
        });
    }

    [Test]
    public async Task Line_check_that_never_completes_is_refused_within_LineTimeout()
    {
        var never = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var app = CreateApp(app =>
        {
            app.MapAttach<NoteCommand>().RequireAsync(_ => never.Task);
            app.MapAttach<CountQuery>();
        }, o => o.LineTimeout = TimeSpan.FromSeconds(1));
        AttachExtensions.SetupOf(app).ReadCaller = _ => Principal("alice");
        await using var session = await BuildAsync(app);

        await using var client = await ConnectAsync();
        var watch = Stopwatch.StartNew();
        var note = await SendAsync(client, "Note(x)");
        var waited = watch.Elapsed;
        var count = await SendAsync(client, "Count()");
        var code = await Client("-r", "Note(y)", "--pid", Environment.ProcessId.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(waited, Is.LessThan(TimeSpan.FromSeconds(5)), "the reply came within the bound");
            Assert.That(Kind(note), Is.EqualTo("result"));
            Assert.That(Code(note), Is.EqualTo("Forbidden"));
            Assert.That(Message(note), Is.EqualTo("The check for Note did not finish within LineTimeout."));
            Assert.That(Json(count).GetProperty("value").GetInt32(), Is.EqualTo(1), "the connection stayed open");
            Assert.That(code, Is.EqualTo(1), "-r exits 1 on Forbidden");
            Assert.That(_out.ToString(), Does.Contain("The check for Note did not finish within LineTimeout."), "-r writes the reply");
            Assert.That(_log.Entries, Has.None.StartsWith("start"), "the note never ran");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Refused", "Succeeded", "Refused" }));
            Assert.That(AuditEvents[0].Fields["RequestType"], Is.EqualTo(nameof(NoteCommand)));
        });
    }

    [Test]
    public async Task Line_check_finished_in_time_keeps_its_verdict()
    {
        var app = CreateApp(app =>
        {
            app.MapAttach<NoteCommand>().RequireAsync(async _ =>
            {
                await Task.Delay(100);
                return true;
            });
            app.MapAttach<CountQuery>().RequireAsync(async _ =>
            {
                await Task.Delay(100);
                return false;
            });
        }, o => o.LineTimeout = TimeSpan.FromSeconds(2));
        AttachExtensions.SetupOf(app).ReadCaller = _ => Principal("alice");
        await using var session = await BuildAsync(app);

        await using var client = await ConnectAsync();
        var note = await SendAsync(client, "Note(a)");
        var count = await SendAsync(client, "Count()");

        Assert.Multiple(() =>
        {
            Assert.That(note, Does.Not.Contain("\"error\""), "a check that passes in time lets the line run");
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }));
            Assert.That(Code(count), Is.EqualTo("Forbidden"));
            Assert.That(Message(count), Is.EqualTo("Count is not allowed for alice."), "a check that fails in time is a decision");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Succeeded", "Refused" }));
        });
    }

    [Test]
    public async Task Help_checks_start_together()
    {
        var never = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var laterStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var letThrough = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var setup = new AttachSetup(() => null);
        setup.Mapped.Add((typeof(NoteCommand), new AttachRequestBuilder().RequireAsync(_ => never.Task)));
        setup.Mapped.Add((typeof(CountQuery), new AttachRequestBuilder().RequireAsync(_ =>
        {
            laterStarted.TrySetResult();
            return letThrough.Task;
        })));
        using var services = new ServiceCollection().AddCommandeer(typeof(AttachSecurityTests).Assembly).BuildServiceProvider();
        var map = AttachMap.Create(services.GetRequiredService<ConsoleCommands>(), setup);

        var listing = map.ForAsync(Principal("alice"), TimeSpan.FromSeconds(1), CancellationToken.None);
        await laterStarted.Task.WaitAsync(Patience);
        var waitingWhenStarted = !listing.IsCompleted;
        letThrough.SetResult(true);
        var listed = (await listing.WaitAsync(Patience)).Help.Select(c => c.Name).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(waitingWhenStarted, Is.True, "the later check started while the listing still waited");
            Assert.That(listed, Is.EqualTo(new[] { "Count", "Help", "Exit" }), "the later type passed; the unfinished one is out");
        });
    }

    [Test]
    public void Require_null_fails_at_startup()
    {
        var app = CommandeerApp.CreateBuilder([]);

        Assert.Throws<ArgumentNullException>(() => app.MapAttach<NoteCommand>().Require(null!));
    }

    /// <summary>An authenticated identity that counts its disposals, standing for a caller's <see cref="WindowsIdentity"/>.</summary>
    private sealed class DisposableIdentity(string name)
        : ClaimsIdentity([new Claim(ClaimTypes.Name, name)], authenticationType: "test"), IDisposable
    {
        private int _disposals;

        public int Disposals => Volatile.Read(ref _disposals);

        public bool Disposed => Disposals > 0;

        public void Dispose() => Interlocked.Increment(ref _disposals);
    }

    /// <summary>A listener that fails with an <see cref="IOException"/> unless <c>succeeds</c> says otherwise for that call.</summary>
    private sealed class FaultyListener(Func<int, bool> succeeds) : AttachListener
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public override Task<Stream> AcceptAsync(CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            cancellationToken.ThrowIfCancellationRequested();

            // a client that sends nothing and leaves at once
            return succeeds(call)
                ? Task.FromResult<Stream>(new MemoryStream())
                : Task.FromException<Stream>(new IOException("The pipe is broken."));
        }

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
