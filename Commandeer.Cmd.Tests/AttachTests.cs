using System.Text.Json;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// The attach pipe (R1, design 6.10, D30-D32): a client and the server over a real pipe (a Unix socket on Linux) in
/// this process, each test with its own app name.
/// </summary>
public class AttachTests
{
    // a type that is not a request of the scanned assembly
    private sealed class NotACommand;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private RecordingSink _sink = null!;
    private RecordingLoggerFactory _loggers = null!;
    private HandlerLog _log = null!;
    private string _appName = null!;

    [SetUp]
    public void SetUp()
    {
        _sink = new RecordingSink();
        _loggers = new RecordingLoggerFactory();
        _log = new HandlerLog();
        _appName = "attach-tests-" + Guid.NewGuid().ToString("N")[..12];
    }

    [TearDown]
    public void TearDown() => _loggers.Dispose();

    // an embedded app with the test's output, loggers and handler log; attach is set up by the test
    private CommandeerApp CreateApp(Action<CommandeerApp> attach)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.AddOutput(_sink);
        app.Services.AddSingleton<ILoggerFactory>(_loggers);
        app.Services.AddSingleton(_log);
        attach(app);
        return app;
    }

    // attach on with the test's app name, and the given requests mapped
    private CommandeerApp CreateAttachedApp(Action<CommandeerApp> map) =>
        CreateApp(app =>
        {
            app.EnableAttach(o => o.AppName = _appName);
            map(app);
        });

    private static Task<ICommandSession> BuildAsync(CommandeerApp app) =>
        app.BuildSessionAsync(typeof(AttachTests).Assembly);

    private Task<AttachConnection> ConnectAsync(string? appName = null) =>
        AttachConnection.ConnectAsync(appName ?? _appName, Environment.ProcessId).WaitAsync(Patience);

    private static async Task<string> SendAsync(AttachConnection client, string line) =>
        await client.SendAsync(line).WaitAsync(Patience) ?? throw new AssertionException($"No reply to {line}.");

    private static JsonElement Json(string reply) => JsonDocument.Parse(reply).RootElement;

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

    private IReadOnlyList<LogEvent> AuditEvents => _loggers.Events.Where(e => e.Category == "Commandeer.Attach").ToList();

    [Test]
    public async Task Attach_is_off_by_default()
    {
        var exists = new List<bool>();

        // never turned on
        var plain = CreateApp(_ => { });
        await using (await BuildAsync(plain))
            exists.Add(AttachEndpoint.Exists(_appName, Environment.ProcessId));

        // turned on in code, switched off in configuration
        var switchedOff = CreateApp(app =>
        {
            app.EnableAttach(o => o.AppName = _appName + "-off");
            app.MapAttach<NoteCommand>();
            app.Configuration["Commandeer:Attach:Enabled"] = "false";
        });
        await using (await BuildAsync(switchedOff))
            exists.Add(AttachEndpoint.Exists(_appName + "-off", Environment.ProcessId));

        // configuration alone never switches it on
        var configured = CreateApp(app =>
        {
            app.MapAttachAll();
            app.Configuration["Commandeer:Attach:Enabled"] = "true";
        });
        await using (await BuildAsync(configured))
            exists.Add(AttachEndpoint.Exists(new AttachOptions().AppName, Environment.ProcessId));

        // a -p run opens no pipe: looked up while its line reaches the output
        var process = CommandeerApp.CreateBuilder(["-p", "Note(x)"]);
        process.Console.Output = new StringWriter();
        process.EnableAttach(o => o.AppName = _appName + "-p");
        process.MapAttachAll();
        _sink.OnWrite = _ => exists.Add(AttachEndpoint.Exists(_appName + "-p", Environment.ProcessId));
        process.AddOutput(_sink);
        var code = await CommandeerAppExtensions.RunOrProcessAsync(process, new StringWriter(), [typeof(AttachTests).Assembly]);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }), "the -p line ran");
            Assert.That(exists, Has.Count.EqualTo(5), "three apps, and the -p line and its exit outcome");
            Assert.That(exists, Has.All.False);
        });
    }

    [Test]
    public async Task Mapped_line_reaches_the_client_and_the_app_sinks()
    {
        await using var session = await BuildAsync(CreateAttachedApp(app => app.MapAttach<NoteCommand>()));
        await using var client = await ConnectAsync();

        var reply = await SendAsync(client, "Note(x)");
        var outcome = _sink.Outcomes.Single();
        var next = await SendAsync(client, "Note(y)");

        Assert.Multiple(() =>
        {
            Assert.That(reply, Does.Not.Contain("\n"));
            Assert.That(reply, Is.EqualTo(new JsonFormatter().Format(outcome)));
            Assert.That(Json(reply).GetProperty("kind").GetString(), Is.EqualTo("result"));
            Assert.That(Json(reply).TryGetProperty("value", out _), Is.True, "a success");
            Assert.That(outcome.Request, Is.EqualTo(new NoteCommand("x")));
            Assert.That(Json(next).GetProperty("line").GetString(), Is.EqualTo("Note(y)"), "the connection stays open");
        });
    }

    [Test]
    public async Task Unmapped_request_is_refused()
    {
        await using var session = await BuildAsync(CreateAttachedApp(app => app.MapAttach<NoteCommand>()));
        await using var client = await ConnectAsync();

        var secret = Json(await SendAsync(client, "Secret()"));
        var typo = Json(await SendAsync(client, "Secre()"));
        var near = Json(await SendAsync(client, "Nte(x)"));

        Assert.Multiple(() =>
        {
            foreach (var reply in new[] { secret, typo, near })
            {
                Assert.That(reply.GetProperty("kind").GetString(), Is.EqualTo("parseError"));
                Assert.That(reply.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("UnknownCommand"));
            }

            Assert.That(secret.GetProperty("error").GetProperty("message").GetString(), Is.EqualTo("Command 'Secret' not found."));
            Assert.That(typo.GetProperty("error").GetProperty("message").GetString(), Is.EqualTo("Command 'Secre' not found."));
            Assert.That(near.GetProperty("error").GetProperty("message").GetString(),
                Is.EqualTo("Command 'Nte' not found. Did you mean Note? Usage: Note(text)"));
            Assert.That(_log.Entries, Is.Empty, "no handler ran");
            Assert.That(_sink.Outcomes, Is.Empty, "the app's output got nothing");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Unmapped", "Unmapped", "Unmapped" }));
            Assert.That(AuditEvents.Select(e => e.Fields["Caller"]), Has.All.EqualTo(CurrentUser.Name), "audited with the caller");
        });
    }

    [Test]
    public async Task MapAttachQueries_and_MapAttachAll_map_in_one_line()
    {
        var queriesName = _appName + "-queries";
        var allName = _appName + "-all";

        var queriesApp = CreateApp(app =>
        {
            app.EnableAttach(o => o.AppName = queriesName);
            app.MapAttachQueries();
        });
        await using var queries = await BuildAsync(queriesApp);

        var allApp = CommandeerApp.CreateBuilder([]);
        allApp.EnableAttach(o => o.AppName = allName);
        allApp.MapAttachAll();
        await using var all = await BuildAsync(allApp);

        await using var queriesClient = await ConnectAsync(queriesName);
        await using var allClient = await ConnectAsync(allName);

        var queryCount = Json(await SendAsync(queriesClient, "Count()"));
        var queryNote = Json(await SendAsync(queriesClient, "Note(x)"));
        var allCount = Json(await SendAsync(allClient, "Count()"));
        var allNote = Json(await SendAsync(allClient, "Note(x)"));

        Assert.Multiple(() =>
        {
            Assert.That(queryCount.GetProperty("kind").GetString(), Is.EqualTo("result"));
            Assert.That(queryCount.GetProperty("value").GetInt32(), Is.EqualTo(1));
            Assert.That(queryNote.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("UnknownCommand"));
            Assert.That(allCount.GetProperty("value").GetInt32(), Is.EqualTo(1));
            Assert.That(allNote.GetProperty("kind").GetString(), Is.EqualTo("result"));
            Assert.That(allNote.TryGetProperty("value", out _), Is.True, "Note(x) ran");
        });
    }

    [Test]
    public void Mapping_an_unknown_type_fails_at_startup()
    {
        var started = false;
        var app = CreateAttachedApp(app => app.MapAttach<NotACommand>());
        app.OnStart(_ =>
        {
            started = true;
            return Task.CompletedTask;
        });

        var error = Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(app));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain(nameof(NotACommand)));
            Assert.That(started, Is.False, "no OnStart action ran");
            Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.False);
        });
    }

    [Test]
    public void Mapping_a_nested_unknown_type_names_it_as_written()
    {
        var started = false;
        var app = CreateAttachedApp(app => app.MapAttach<Outer.NotScanned>());
        app.OnStart(_ =>
        {
            started = true;
            return Task.CompletedTask;
        });

        var error = Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(app));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.StartWith("MapAttach<Outer.NotScanned>(): "));
            Assert.That(error.Message, Does.Contain(typeof(Outer.NotScanned).FullName));
            Assert.That(started, Is.False, "no OnStart action ran");
        });
    }

    [Test]
    public async Task Remote_exit_ends_the_client_only_and_help_lists_mapped()
    {
        await using var session = await BuildAsync(CreateAttachedApp(app => app.MapAttach<NoteCommand>()));
        await using var client = await ConnectAsync();

        var help = Json(await SendAsync(client, "Help()"));
        var exit = await client.SendAsync("Exit()").WaitAsync(Patience);
        var stillOpen = !session.IsClosed;
        var local = await session.ExecuteAsync("Note(y)");

        await using var another = await ConnectAsync();
        var next = Json(await SendAsync(another, "Note(z)"));

        Assert.Multiple(() =>
        {
            Assert.That(help.GetProperty("kind").GetString(), Is.EqualTo("help"));
            Assert.That(help.GetProperty("value").EnumerateArray().Select(c => c.GetProperty("name").GetString()),
                Is.EqualTo(new[] { "Note", "Help", "Exit" }));
            Assert.That(exit, Is.Null, "no reply: the server closed this connection");
            Assert.That(stillOpen, Is.True, "the session is still open");
            Assert.That(local.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(local.Result.IsSuccess, Is.True);
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Has.None.EqualTo(OutcomeKind.Exit));
            Assert.That(next.GetProperty("line").GetString(), Is.EqualTo("Note(z)"));
            Assert.That(next.GetProperty("kind").GetString(), Is.EqualTo("result"));
        });
    }

    [Test]
    public async Task Remote_lines_run_one_at_a_time_on_the_captured_context()
    {
        using var ui = new SingleThreadContext();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "a" ? release.Task : Task.CompletedTask;

        var app = CreateAttachedApp(app => app.MapAttach<NoteCommand>());
        var session = await ui.RunAsync(() => BuildAsync(app));
        try
        {
            await using var first = await ConnectAsync();
            await using var second = await ConnectAsync();

            var firstReply = first.SendAsync("Note(a)");
            await WaitUntil(() => _log.Entries.Contains("start a"), "the first line runs");

            var secondReply = second.SendAsync("Note(b)");
            await Task.Delay(300);
            var whileFirstRuns = _log.Entries.ToList();

            release.SetResult();
            var replies = await Task.WhenAll(firstReply, secondReply).WaitAsync(Patience);

            Assert.Multiple(() =>
            {
                Assert.That(whileFirstRuns, Is.EqualTo(new[] { "start a" }), "the second line waits for the first");
                Assert.That(_log.Entries, Is.EqualTo(new[] { "start a", "end a", "start b", "end b" }));
                Assert.That(_sink.Threads, Has.Count.EqualTo(2));
                Assert.That(_sink.Threads, Has.All.EqualTo(ui.ThreadId), "the outputs ran on the captured context");
                Assert.That(Json(replies[0]!).GetProperty("line").GetString(), Is.EqualTo("Note(a)"));
                Assert.That(Json(replies[1]!).GetProperty("line").GetString(), Is.EqualTo("Note(b)"));
            });
        }
        finally
        {
            await ui.RunAsync(async () =>
            {
                await session.DisposeAsync();
                return 0;
            });
        }
    }

    [Test]
    public async Task Server_stops_with_the_session()
    {
        var disposedName = _appName + "-disposed";
        var closedName = _appName + "-closed";

        var disposedApp = CommandeerApp.CreateBuilder([]);
        disposedApp.EnableAttach(o => o.AppName = disposedName);
        var disposed = await BuildAsync(disposedApp);
        var openBefore = AttachEndpoint.Exists(disposedName, Environment.ProcessId);
        await using var disposedClient = await ConnectAsync(disposedName);

        await disposed.DisposeAsync();
        var disposedClosed = await disposedClient.ReadReplyAsync().WaitAsync(Patience);

        var closedApp = CommandeerApp.CreateBuilder([]);
        closedApp.EnableAttach(o => o.AppName = closedName);
        await using var closed = await BuildAsync(closedApp);
        await using var closedClient = await ConnectAsync(closedName);

        await closed.CloseAsync();
        var closedClosed = await closedClient.ReadReplyAsync().WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(openBefore, Is.True, "the pipe was open while the session lived");
            Assert.That(disposedClosed, Is.Null, "the client sees its connection closed");
            Assert.That(closedClosed, Is.Null, "the client sees its connection closed");
            Assert.That(AttachEndpoint.Exists(disposedName, Environment.ProcessId), Is.False);
            Assert.That(AttachEndpoint.Exists(closedName, Environment.ProcessId), Is.False);
        });
    }

    [Test]
    public async Task Second_session_with_the_same_app_name_fails_and_the_first_keeps_its_pipe()
    {
        await using var first = await BuildAsync(CreateAttachedApp(app => app.MapAttach<NoteCommand>()));

        var second = CommandeerApp.CreateBuilder([]);
        second.EnableAttach(o => o.AppName = _appName);
        second.MapAttach<NoteCommand>();
        Assert.ThrowsAsync<IOException>(() => BuildAsync(second), "the endpoint exists already");

        // every client still reaches the first session, and its pipe stays after the failed one is gone
        var replies = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            await using var client = await ConnectAsync();
            replies.Add(await SendAsync(client, $"Note(x{i})"));
        }

        Assert.Multiple(() =>
        {
            Assert.That(replies.Select(r => Json(r).GetProperty("kind").GetString()), Has.All.EqualTo("result"));
            Assert.That(_sink.Requests,
                Is.EqualTo(new object[] { new NoteCommand("x0"), new NoteCommand("x1"), new NoteCommand("x2") }));
            Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.True);
        });
    }

    [Test]
    public async Task Every_remote_line_is_audited()
    {
        await using var session = await BuildAsync(CreateAttachedApp(app =>
        {
            app.MapAttach<NoteCommand>();
            app.MapAttach<FailCommand>();
        }));
        await using var client = await ConnectAsync();

        await SendAsync(client, "Note(x)");
        await SendAsync(client, "Fail()");
        await SendAsync(client, "Secret()");
        await session.ExecuteAsync("Note(typed)");

        var events = AuditEvents;

        Assert.Multiple(() =>
        {
            Assert.That(events, Has.Count.EqualTo(3), "one per remote line, none for the typed one");
            Assert.That(events.Select(e => e.Fields["Line"]), Is.EqualTo(new[] { "Note(x)", "Fail()", "Secret()" }));
            Assert.That(events.Select(e => e.Fields["RequestType"]),
                Is.EqualTo(new object?[] { nameof(NoteCommand), nameof(FailCommand), null }));
            Assert.That(events.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Succeeded", "Failed", "Unmapped" }));
            Assert.That(events.Select(e => e.Fields["DurationMs"]), Has.All.InstanceOf<long>().And.All.GreaterThanOrEqualTo(0L));
            Assert.That(events.Select(e => e.Fields["Caller"]), Has.All.EqualTo(CurrentUser.Name), "the caller, read from the pipe");
        });
    }

    [Test]
    public async Task Console_prompt_is_written_again_after_a_remote_line()
    {
        var output = new StringWriter();
        var input = new BlockingInput();
        var app = CommandeerApp.CreateBuilder([]);
        app.Console.Prompt = "> ";
        app.Console.Output = output;
        app.Input = input;
        app.EnableAttach(o => o.AppName = _appName);
        app.MapAttach<NoteCommand>();

        var running = Task.Run(() => app.RunAsync(typeof(AttachTests).Assembly));
        try
        {
            await WaitUntil(() => AttachEndpoint.Exists(_appName, Environment.ProcessId) && output.ToString() == "> ",
                "the prompt waits");

            string reply;
            await using (var client = await ConnectAsync())
                reply = await SendAsync(client, "Note(x)");

            Assert.That(output.ToString(), Is.EqualTo("> " + reply + Environment.NewLine + "> "));
        }
        finally
        {
            input.Give("Exit()");
            await running.WaitAsync(Patience);
        }

        Assert.That(AttachEndpoint.Exists(_appName, Environment.ProcessId), Is.False, "the run ended and the pipe with it");
    }

    [TestCase("hello")]
    [TestCase("{}")]
    [TestCase("{\"line\":5}")]
    public async Task Malformed_request_is_refused_and_closes(string request)
    {
        await using var session = await BuildAsync(CreateAttachedApp(app => app.MapAttachAll()));
        await using var client = await ConnectAsync();

        var reply = await client.SendRawAsync(request).WaitAsync(Patience)
            ?? throw new AssertionException("No reply.");
        var after = await client.ReadReplyAsync().WaitAsync(Patience);
        var events = AuditEvents;

        Assert.Multiple(() =>
        {
            Assert.That(Json(reply).GetProperty("kind").GetString(), Is.EqualTo("parseError"));
            Assert.That(Json(reply).GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("Validation"));
            Assert.That(Json(reply).GetProperty("error").GetProperty("message").GetString(), Does.Contain("{\"line\":\"...\"}"));
            Assert.That(after, Is.Null, "the server closed the connection");
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events.Single().Fields["Outcome"], Is.EqualTo("Refused"));
            Assert.That(_sink.Outcomes, Is.Empty);
        });
    }

    [Test]
    public async Task Listener_that_throws_stops_the_server_cleanly()
    {
        var listener = new ThrowingListener();
        var app = CreateAttachedApp(app => app.MapAttach<NoteCommand>());
        AttachExtensions.SetupOf(app).Listen = (_, _) => listener;
        app.Services.AddSingleton<DisposalProbe>();
        DisposalProbe? probe = null;
        app.OnStart(services =>
        {
            probe = services.GetRequiredService<DisposalProbe>();
            return Task.CompletedTask;
        });

        var session = await BuildAsync(app);
        await listener.Accepted.WaitAsync(Patience);
        await Task.Delay(100);

        Assert.That(async () => await session.DisposeAsync(), Throws.Nothing);
        Assert.Multiple(() =>
        {
            Assert.That(listener.Disposed, Is.True, "the listener was disposed");
            Assert.That(probe!.Disposed, Is.True, "the session's services were disposed");
        });
    }

    [TestCase("")]
    [TestCase("  ")]
    [TestCase("a/b")]
    [TestCase("a\\b")]
    public void Bad_app_name_fails_before_OnStart(string name)
    {
        var started = false;
        var app = CreateApp(app =>
        {
            app.EnableAttach(o => o.AppName = name);
            app.MapAttach<NoteCommand>();
        });
        AttachExtensions.SetupOf(app).Listen = (_, _) => throw new AssertionException("No pipe may be opened.");
        app.OnStart(_ =>
        {
            started = true;
            return Task.CompletedTask;
        });

        var error = Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(app));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain("AttachOptions.AppName"));
            Assert.That(started, Is.False, "no OnStart action ran");
        });
    }

    [Test]
    public void Bad_app_name_fails_even_when_switched_off()
    {
        var app = CreateApp(app =>
        {
            app.EnableAttach(o => o.AppName = "a/b");
            app.Configuration["Commandeer:Attach:Enabled"] = "false";
        });

        var error = Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(app));

        Assert.That(error!.Message, Does.Contain("AttachOptions.AppName"));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task Blank_line_is_refused_and_audited(string line)
    {
        await using var session = await BuildAsync(CreateAttachedApp(app => app.MapAttach<NoteCommand>()));
        await using var client = await ConnectAsync();

        var reply = Json(await SendAsync(client, line));
        var outputsBefore = _sink.Outcomes.Count;
        var next = Json(await SendAsync(client, "Note(x)"));
        var events = AuditEvents;

        Assert.Multiple(() =>
        {
            Assert.That(reply.GetProperty("kind").GetString(), Is.EqualTo("parseError"));
            Assert.That(reply.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("Validation"));
            Assert.That(reply.GetProperty("error").GetProperty("message").GetString(), Is.EqualTo("The request's line is empty."));
            Assert.That(outputsBefore, Is.Zero, "the app's outputs saw nothing");
            Assert.That(next.GetProperty("kind").GetString(), Is.EqualTo("result"), "the connection stays open");
            Assert.That(events, Has.Count.EqualTo(2));
            Assert.That(events[0].Fields["Line"], Is.EqualTo(line));
            Assert.That(events[0].Fields["RequestType"], Is.Null);
            Assert.That(events[0].Fields["Outcome"], Is.EqualTo("Refused"));
        });
    }

    [Test]
    public async Task Bom_prefixed_first_request_runs()
    {
        await using var session = await BuildAsync(CreateAttachedApp(app => app.MapAttach<NoteCommand>()));
        await using var client = await ConnectAsync();

        var reply = await client.SendRawAsync("\uFEFF{\"line\":\"Note(x)\"}").WaitAsync(Patience)
            ?? throw new AssertionException("No reply.");

        Assert.Multiple(() =>
        {
            Assert.That(Json(reply).GetProperty("kind").GetString(), Is.EqualTo("result"));
            Assert.That(Json(reply).GetProperty("line").GetString(), Is.EqualTo("Note(x)"));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(AuditEvents.Single().Fields["Outcome"], Is.EqualTo("Succeeded"));
        });
    }

    [Test]
    public async Task Bom_later_in_the_connection_is_malformed()
    {
        await using var session = await BuildAsync(CreateAttachedApp(app => app.MapAttach<NoteCommand>()));
        await using var client = await ConnectAsync();

        var first = Json(await SendAsync(client, "Note(x)"));
        var reply = await client.SendRawAsync("\uFEFF{\"line\":\"Note(y)\"}").WaitAsync(Patience)
            ?? throw new AssertionException("No reply.");
        var after = await client.ReadReplyAsync().WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(first.GetProperty("kind").GetString(), Is.EqualTo("result"));
            Assert.That(Json(reply).GetProperty("error").GetProperty("message").GetString(), Is.EqualTo(AttachServer.MalformedMessage));
            Assert.That(after, Is.Null, "the server closed the connection");
            Assert.That(AuditEvents.Select(e => e.Fields["Outcome"]), Is.EqualTo(new[] { "Succeeded", "Refused" }));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
        });
    }

    [Test]
    public async Task Remote_outcome_waits_for_the_typed_lines_prompt()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _log.BeforeNote = note => note.Text == "a" ? release.Task : Task.CompletedTask;

        var output = new SlowPromptWriter("> ");
        var input = new BlockingInput();
        var app = CommandeerApp.CreateBuilder([]);
        app.Console.Prompt = "> ";
        app.Console.Output = output;
        app.Input = input;
        app.Services.AddSingleton(_log);
        app.EnableAttach(o => o.AppName = _appName);
        app.MapAttach<NoteCommand>();

        var running = Task.Run(() => app.RunAsync(typeof(AttachTests).Assembly));
        try
        {
            await WaitUntil(() => AttachEndpoint.Exists(_appName, Environment.ProcessId) && output.ToString() == "> ",
                "the prompt waits");
            await using var client = await ConnectAsync();

            input.Give("Note(a)");
            await WaitUntil(() => _log.Entries.Contains("start a"), "the typed line runs");

            var remote = client.SendAsync("Note(x)");
            await Task.Delay(300);
            release.SetResult();
            var reply = await remote.WaitAsync(Patience) ?? throw new AssertionException("No reply.");
            await WaitUntil(() => output.ToString().Split(Environment.NewLine).Length >= 3
                && output.ToString().EndsWith("> ", StringComparison.Ordinal), "both outcomes and a prompt are written");
            await Task.Delay(300);

            var parts = output.ToString().Split(Environment.NewLine);

            Assert.Multiple(() =>
            {
                Assert.That(parts, Has.Length.EqualTo(3), output.ToString());
                Assert.That(parts[0], Does.StartWith("> {"), "the typed outcome follows the first prompt");
                Assert.That(Json(parts[0][2..]).GetProperty("line").GetString(), Is.EqualTo("Note(a)"));
                Assert.That(parts[1], Is.EqualTo("> " + reply), "the remote outcome follows the typed line's prompt");
                Assert.That(parts[2], Is.EqualTo("> "));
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
    public async Task Exit_typed_while_a_remote_line_waits_ends_promptly()
    {
        // the typed Exit() is held while its outcome is written, so the remote line waits behind it
        var exitWriting = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        _sink.OnWrite = outcome =>
        {
            if (outcome.Kind != OutcomeKind.Exit)
                return;
            exitWriting.Set();
            release.Wait(Patience);
        };

        var input = new BlockingInput();
        var app = CommandeerApp.CreateBuilder([]);
        app.Console.Output = new StringWriter();
        app.Input = input;
        app.AddOutput(_sink);
        app.EnableAttach(o => o.AppName = _appName);
        app.MapAttach<NoteCommand>();

        var running = Task.Run(() => app.RunAsync(typeof(AttachTests).Assembly));
        try
        {
            await WaitUntil(() => AttachEndpoint.Exists(_appName, Environment.ProcessId), "the pipe is open");
            await using var client = await ConnectAsync();

            input.Give("Exit()");
            await WaitUntil(() => exitWriting.IsSet, "Exit() is written");
            var remote = client.SendAsync("Note(x)");
            await Task.Delay(300);

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            release.Set();
            await running.WaitAsync(Patience);
            stopwatch.Stop();
            await remote.WaitAsync(Patience);

            Assert.Multiple(() =>
            {
                Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)), "the app ended well under the stop wait");
                Assert.That(_sink.Requests, Has.None.InstanceOf<NoteCommand>(), "the remote line never ran");
            });
        }
        finally
        {
            release.Set();
            input.Give(null);
        }
    }

    [Test]
    public async Task Late_mapping_fails_at_the_call()
    {
        var app = CreateAttachedApp(app => app.MapAttach<CountQuery>());
        await using var session = await BuildAsync(app);

        var one = Assert.Throws<InvalidOperationException>(() => app.MapAttach<NoteCommand>());
        var queries = Assert.Throws<InvalidOperationException>(() => app.MapAttachQueries());
        var all = Assert.Throws<InvalidOperationException>(() => app.MapAttachAll());
        await using var client = await ConnectAsync();
        var note = Json(await SendAsync(client, "Note(x)"));

        Assert.Multiple(() =>
        {
            Assert.That(one!.Message, Is.EqualTo(
                "MapAttach must be called before the app runs: the mappings are checked when RunAsync or "
                + "RunOrProcessAsync begins (MapAttach<NoteCommand>())."));
            Assert.That(queries!.Message, Is.EqualTo(
                "MapAttach must be called before the app runs: the mappings are checked when RunAsync or "
                + "RunOrProcessAsync begins (MapAttachQueries())."));
            Assert.That(all!.Message, Is.EqualTo(
                "MapAttach must be called before the app runs: the mappings are checked when RunAsync or "
                + "RunOrProcessAsync begins (MapAttachAll())."));
            Assert.That(note.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("UnknownCommand"),
                "nothing was mapped");
            Assert.That(_log.Entries, Is.Empty, "no handler ran");
        });
    }

    [Test]
    public async Task Late_require_fails_at_the_call()
    {
        AttachRequestBuilder mapping = null!;
        var app = CreateAttachedApp(app => mapping = app.MapAttach<CountQuery>());
        await using var session = await BuildAsync(app);

        var late = Assert.Throws<InvalidOperationException>(() => mapping.Require(_ => false));
        await using var client = await ConnectAsync();
        var count = Json(await SendAsync(client, "Count()"));

        Assert.Multiple(() =>
        {
            Assert.That(late!.Message, Is.EqualTo(
                "Require must be called before the app runs: the mappings are checked when RunAsync or "
                + "RunOrProcessAsync begins (MapAttach<CountQuery>().Require)."));
            Assert.That(count.TryGetProperty("error", out _), Is.False, "the mapping gained no check");
            Assert.That(count.GetProperty("value").GetInt32(), Is.EqualTo(1));
        });
    }
}
