using System.Text.Json;
using Commandeer.Cmd.Attach;
using Commandeer.Console;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// The <c>-r</c> prompt (R3, design D26, D27, D31): <c>app -r</c> without a line opens a prompt <c>&lt;app&gt;[&lt;pid&gt;]&gt; </c>
/// whose lines run in the running instance, each reply printed as one JSON line. The running instance is a test app with
/// attach on in this process (or a stub server), each test with its own app name; the input is the test's reader.
/// </summary>
public class AttachPromptTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private RecordingSink _sink = null!;
    private RecordingLoggerFactory _loggers = null!;
    private StringWriter _out = null!;
    private StringWriter _error = null!;
    private string _appName = null!;

    [SetUp]
    public void SetUp()
    {
        _sink = new RecordingSink();
        _loggers = new RecordingLoggerFactory();
        _out = new StringWriter();
        _error = new StringWriter();
        _appName = "attach-prompt-tests-" + Guid.NewGuid().ToString("N")[..12];
    }

    [TearDown]
    public void TearDown()
    {
        _out.Dispose();
        _error.Dispose();
        _loggers.Dispose();
    }

    // the running instance: attach on under the test's name, the given requests mapped (every one by default)
    private async Task<ICommandSession> StartAppAsync(Action<CommandeerApp>? map = null)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.AddOutput(_sink);
        app.Services.AddSingleton<ILoggerFactory>(_loggers);
        app.EnableAttach(o => o.AppName = _appName);
        (map ?? (a => a.MapAttachAll()))(app);
        return await app.BuildSessionAsync(typeof(AttachPromptTests).Assembly);
    }

    // the client, as TryRunClientAsync runs it, with the test's input and writers
    private Task<int?> Client(TextReader input, params string[] args) =>
        CommandeerAttach.RunClientAsync(args, o => o.AppName = _appName, input, _out, _error).WaitAsync(Patience);

    private static StringReader Input(params string[] lines) => new(string.Join("\n", lines));

    /// <summary>
    /// Waits for a step of the stub server, such as its close, while the prompt runs; when the prompt ends first, fails
    /// with its exit code and output, so a lost line says why instead of a bare <see cref="TimeoutException"/>.
    /// </summary>
    /// <param name="step">The stub's step.</param>
    /// <param name="client">The prompt's run (<see cref="Client"/>).</param>
    /// <param name="what">The step, for the message.</param>
    /// <returns>A task that completes with the step.</returns>
    /// <exception cref="TimeoutException">Neither the step nor the prompt ended within <see cref="Patience"/>.</exception>
    private async Task StubStepAsync(Task step, Task<int?> client, string what)
    {
        var first = await Task.WhenAny(step, client, Task.Delay(Patience));
        if (first == step)
        {
            await step;
            return;
        }

        var ended = first == client ? $"the prompt ended with {await client}" : $"the prompt still ran after {Patience}";
        throw new TimeoutException(
            $"The stub's {what} did not happen: {ended}; stdout: '{_out}'; stderr: '{_error.ToString().Trim()}'.");
    }

    private string Prompt(int? processId = null) => $"{_appName}[{processId ?? Environment.ProcessId}]> ";

    // the output without its prompts: the reply lines
    private string[] Replies() =>
        _out.ToString().Replace(Prompt(), "").Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    private static JsonElement Json(string reply) => JsonDocument.Parse(reply).RootElement;

    private IReadOnlyList<LogEvent> AuditEvents => _loggers.Events.Where(e => e.Category == "Commandeer.Attach").ToList();

    private const string StubReply = "{\"line\":\"Note(a)\",\"kind\":\"result\",\"request\":{\"text\":\"a\"},\"value\":null}";

    /// <summary>A reader that counts the lines asked of it.</summary>
    private sealed class CountingInput(params string[] lines) : TextReader
    {
        private readonly Queue<string> _lines = new(lines);

        public int Reads { get; private set; }

        public override string? ReadLine()
        {
            Reads++;
            return _lines.TryDequeue(out var line) ? line : null;
        }
    }

    [TestCase("-r")]
    [TestCase("--running")]
    public async Task Prompt_drives_the_running_instance(string running)
    {
        await using var session = await StartAppAsync();

        var code = await Client(Input("Note(hi)"), running);

        var reply = new JsonFormatter().Format(_sink.Outcomes.Single());
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_out.ToString(), Is.EqualTo(Prompt() + reply + Environment.NewLine + Prompt()));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("hi") }), "the app's output saw the line");
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Failures_do_not_end_the_prompt()
    {
        await using var session = await StartAppAsync();

        var code = await Client(Input("Fail()", "Nope()", "Boom()", "Note(after)"), "-r");

        var replies = Replies();
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(replies.Select(r => Json(r).GetProperty("line").GetString()),
                Is.EqualTo(new[] { "Fail()", "Nope()", "Boom()", "Note(after)" }));
            Assert.That(replies.Select(ExitCodes.FromReply), Is.EqualTo(new[] { 1, 2, 70, 0 }),
                "result failure, parse error, unexpected, success");
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Help_at_the_prompt_lists_only_mapped_commands()
    {
        await using var session = await StartAppAsync(app => app.MapAttach<NoteCommand>());

        var code = await Client(Input("Help()", "Secret()"), "-r");

        var replies = Replies();
        var help = replies[0];
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(replies, Has.Length.EqualTo(2));
            Assert.That(Json(help).GetProperty("kind").GetString(), Is.EqualTo("help"));
            Assert.That(help, Does.Contain("Note").And.Contain("Help").And.Contain("Exit"));
            Assert.That(help, Does.Not.Contain("Secret"));
            Assert.That(Json(replies[1]).GetProperty("kind").GetString(), Is.EqualTo("parseError"), "Secret() is unknown");
            Assert.That(_sink.Requests, Has.None.TypeOf<SecretCommand>(), "Secret() never reached the session");
        });
    }

    [Test]
    public async Task Exit_ends_this_client_only()
    {
        await using var session = await StartAppAsync();

        var code = await Client(Input("Note(a)", "exit", "Note(b)"), "-r");
        var replies = Replies();
        var error = _error.ToString();
        var requests = _sink.Requests.ToList();

        _out.GetStringBuilder().Clear();
        var again = await Client(TextReader.Null, "-r", "Note(c)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(replies.Select(r => Json(r).GetProperty("line").GetString()), Is.EqualTo(new[] { "Note(a)" }), "exit has no reply");
            Assert.That(error, Is.Empty, "no closed-connection message");
            Assert.That(requests, Is.EqualTo(new object[] { new NoteCommand("a") }), "Note(b) was not sent");
            Assert.That(again, Is.EqualTo(0), "the session is still open");
            Assert.That(_sink.Requests.Last(), Is.EqualTo(new NoteCommand("c")));
        });
    }

    [Test]
    public async Task Blank_line_gives_the_prompt_again()
    {
        await using var session = await StartAppAsync();

        var code = await Client(Input("", "   ", "Note(hi)"), "-r");

        var reply = new JsonFormatter().Format(_sink.Outcomes.Single());
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_out.ToString(), Is.EqualTo(Prompt() + Prompt() + Prompt() + reply + Environment.NewLine + Prompt()));
            Assert.That(AuditEvents, Has.Count.EqualTo(1), "only Note(hi) was sent");
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Idle_close_reconnects_quietly()
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var served = AttachStub.ServeThenCloseIdleAsync(listener, StubReply, closed, serveAgain: true);
        var input = new BlockingInput();

        var client = Client(input, "-r");
        input.Give("Note(a)");
        await closed.Task.WaitAsync(Patience);
        await Task.Delay(200); // the close reaches the client's pending read
        input.Give("Note(b)");
        var requests = await served.WaitAsync(Patience);
        input.Give(null);
        var code = await client;

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(requests.Select(r => Json(r).GetProperty("line").GetString()), Is.EqualTo(new[] { "Note(a)", "Note(b)" }),
                "Note(b) came on the new connection");
            Assert.That(Replies(), Is.EqualTo(new[] { StubReply, StubReply }));
            Assert.That(_error.ToString(), Is.Empty, "no message");
        });
    }

    [Test]
    public async Task Idle_close_with_the_app_gone_gives_70()
    {
        var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var served = AttachStub.ServeThenCloseIdleAsync(listener, StubReply, closed, serveAgain: false);
        var input = new BlockingInput();

        var client = Client(input, "-r");
        input.Give("Note(a)");
        await closed.Task.WaitAsync(Patience);
        await served.WaitAsync(Patience);
        await listener.DisposeAsync();
        await Task.Delay(200);
        input.Give("Note(b)");
        var code = await client;

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo("The running app closed the connection."));
            Assert.That(Replies(), Is.EqualTo(new[] { StubReply }), "Note(b) got no reply");
        });
    }

    [TestCase("Exit()", true)]
    [TestCase("exit", true)]
    [TestCase("Exit()", false)]
    public async Task Exit_after_idle_close_with_the_app_gone_gives_0(string exit, bool closeReachedClient)
    {
        var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var served = AttachStub.ServeThenCloseIdleAsync(listener, StubReply, closed, serveAgain: false);
        var input = new BlockingInput();

        // the prompt's read after Note(a)'s reply, the one that sees the idle close
        var idleRead = new TaskCompletionSource<Task<string?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        AttachPrompt.ReadStarted.Value = read =>
        {
            if (Interlocked.Increment(ref reads) == 2)
                idleRead.TrySetResult(read);
        };

        var client = Client(input, "-r");
        input.Give("Note(a)");
        await StubStepAsync(closed.Task, client, "close after Note(a)");
        await served.WaitAsync(Patience);
        await listener.DisposeAsync();
        if (closeReachedClient)
        {
            // the close has reached the client: its pending read ended; without this the close may still be in flight
            var read = await idleRead.Task.WaitAsync(Patience);
            Assert.That(await read.WaitAsync(Patience), Is.Null, "the pending read ends with the close");
        }

        input.Give(exit);
        input.Give("Note(b)");
        var code = await client;

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_error.ToString(), Is.Empty, "no closed-connection message");
            Assert.That(Replies(), Is.EqualTo(new[] { StubReply }));
            Assert.That(input.Unread, Is.EqualTo(1), "the input after the exit line is not read");
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Exit_after_idle_close_opens_no_connection(bool closeReachedClient)
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var served = AttachStub.ServeThenCloseIdleAsync(listener, StubReply, closed, serveAgain: false);
        var input = new BlockingInput();

        var client = Client(input, "-r");
        input.Give("Note(a)");
        await closed.Task.WaitAsync(Patience);
        await served.WaitAsync(Patience);
        if (closeReachedClient)
            await Task.Delay(200); // the close reaches the client's pending read; without it the close may be in flight
        input.Give("Exit()");
        var code = await client;

        // a connection the client opened is accepted at once (or breaks the accept, if it already left)
        using var quiet = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var connected = true;
        try
        {
            await using var stream = await listener.AcceptAsync(quiet.Token);
        }
        catch (OperationCanceledException)
        {
            connected = false;
        }
        catch (IOException)
        {
            // a client that connected and left
        }

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(Replies(), Is.EqualTo(new[] { StubReply }));
            Assert.That(connected, Is.False, "no new connection after the idle close");
        });
    }

    [Test]
    public async Task Close_during_a_line_gives_70()
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var served = AttachStub.ServeOnceAsync(listener, reply: null);

        var code = await Client(Input("Note(a)", "Note(b)"), "-r");
        var request = await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(Json(request).GetProperty("line").GetString(), Is.EqualTo("Note(a)"));
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo("The running app closed the connection."));
            Assert.That(_out.ToString(), Is.EqualTo(Prompt()), "the prompt is not written again");
        });
    }

    [Test]
    public async Task Reply_timeout_ends_the_prompt_with_70()
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var served = AttachStub.ServeSilentAsync(listener);
        var input = new CountingInput("Note(hi)", "Note(again)");

        var code = await Client(input, "-r", "--timeout", "1");
        var request = await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(Json(request).GetProperty("line").GetString(), Is.EqualTo("Note(hi)"));
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo("The running app did not reply within 1 s."));
            Assert.That(_out.ToString(), Is.EqualTo(Prompt()), "no reply, the prompt is not written again");
            Assert.That(input.Reads, Is.EqualTo(1), "the input after the line is not read");
        });
    }

    [Test]
    public async Task Prompt_finds_the_instance_like_a_line()
    {
        var none = new CountingInput("Note(a)");
        var noneCode = await Client(none, "-r");
        var noneError = _error.ToString().Trim();
        var noneOut = _out.ToString();

        // the chosen instance is this process, so its pipe passes the client's owner check (R8)
        int first = Environment.ProcessId + 100_000, second = Environment.ProcessId;
        await using var a = AttachEndpoint.Listen(_appName, first);
        await using var b = AttachEndpoint.Listen(_appName, second);

        _error.GetStringBuilder().Clear();
        var several = new CountingInput("Note(a)");
        var severalCode = await Client(several, "-r");
        var severalError = _error.ToString().Trim();
        var severalOut = _out.ToString();

        var served = AttachStub.ServeOnceAsync(b, StubReply);
        var chosenCode = await Client(Input("Note(a)"), "-r", "--pid", second.ToString());
        var request = await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(noneCode, Is.EqualTo(70));
            Assert.That(noneError,
                Is.EqualTo($"No running {_appName} accepts -r. Start it with attach enabled, or use -p to run the line in a new process."));
            Assert.That(noneOut, Is.Empty, "no prompt");
            Assert.That(none.Reads, Is.Zero, "nothing read");
            Assert.That(severalCode, Is.EqualTo(64));
            Assert.That(severalError,
                Is.EqualTo($"2 instances of {_appName} are running (pids: {second}, {first}). Choose one with --pid."));
            Assert.That(severalOut, Is.Empty, "no prompt");
            Assert.That(several.Reads, Is.Zero, "nothing read");
            Assert.That(chosenCode, Is.EqualTo(0));
            Assert.That(Json(request).GetProperty("line").GetString(), Is.EqualTo("Note(a)"), "the line reached that pid");
            Assert.That(_out.ToString(), Does.StartWith(Prompt(second) + StubReply), "the prompt shows that pid");
        });
    }

    [TestCase(new[] { "-r", "--continue" }, "--continue")]
    [TestCase(new[] { "-r", "-r", "A()" }, "-r")]
    [TestCase(new[] { "-r", "A()", "-r" }, "-r")]
    [TestCase(new[] { "-r", "--script" }, "--script")]
    [TestCase(new[] { "-p", "A()", "-r" }, "-p and -r")]
    [TestCase(new[] { "-r", "--timeout", "x" }, "--timeout")]
    public async Task Prompt_misuse_gives_64(string[] args, string named)
    {
        await using var session = await StartAppAsync();
        var input = new CountingInput("Note(a)");

        var code = await Client(input, args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().Trim().Split(Environment.NewLine), Has.Length.EqualTo(1), "one message");
            Assert.That(_error.ToString(), Does.Contain(named));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(input.Reads, Is.Zero);
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    [TestCase("--output", "json")]
    [TestCase("--pid", "<this pid>")]
    public async Task Prompt_accepts_output_json_and_pid(string name, string value)
    {
        await using var session = await StartAppAsync();
        var argument = value == "<this pid>" ? Environment.ProcessId.ToString() : value;

        var code = await Client(TextReader.Null, "-r", name, argument);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_out.ToString(), Is.EqualTo(Prompt()));
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Cancelled_Exits130()
    {
        // Ctrl+C in the -r prompt (A2, design D37): no two presses, it stops waiting for the reply and exits 130
        var log = new HandlerLog();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        log.BeforeNote = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };
        var app = CommandeerApp.CreateBuilder([]);
        app.AddOutput(_sink);
        app.Services.AddSingleton(log);
        app.EnableAttach(o => o.AppName = _appName);
        app.MapAttachAll();
        await using var session = await app.BuildSessionAsync(typeof(AttachPromptTests).Assembly);
        using var interrupted = new CancellationTokenSource();

        var client = CommandeerAttach.RunClientAsync(
            ["-r"], o => o.AppName = _appName, Input("Note(a)", "Note(b)"), _out, _error, interrupted.Token);
        int? code;
        try
        {
            await started.Task.WaitAsync(Patience);
            await interrupted.CancelAsync();
            code = await client.WaitAsync(Patience);
        }
        finally
        {
            // the held line ends, so the session can be disposed
            release.TrySetResult();
        }

        var deadline = DateTime.UtcNow + Patience;
        while (_sink.Outcomes.Count == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(5);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(130));
            Assert.That(_out.ToString(), Is.EqualTo(Prompt()), "nothing after the prompt");
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }), "the line ran on in the app");
        });
    }
}
