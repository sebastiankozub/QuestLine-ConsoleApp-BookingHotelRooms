using Microsoft.Extensions.DependencyInjection;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text.Json;
using Commandeer.Cmd.Attach;
using Commandeer.Console;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// The <c>-r</c> client (R2, design D26, D27, D33): <see cref="CommandeerAttach.TryRunClientAsync"/> sends the lines of
/// <c>-r</c> to a running instance over its attach pipe and exits with A3's codes. The running instance is a test app
/// with attach on in this process, each test with its own app name; the slice's <c>Echo(hi)</c> is this assembly's
/// <c>Note(hi)</c>.
/// </summary>
public class AttachClientTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private RecordingSink _sink = null!;
    private StringWriter _out = null!;
    private StringWriter _error = null!;
    private string _appName = null!;
    private string _folder = null!;

    [SetUp]
    public void SetUp()
    {
        _sink = new RecordingSink();
        _out = new StringWriter();
        _error = new StringWriter();
        _appName = "attach-client-tests-" + Guid.NewGuid().ToString("N")[..12];
        _folder = Path.Combine(Path.GetTempPath(), "commandeer-client-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void TearDown()
    {
        _out.Dispose();
        _error.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // the running instance: attach on under the given name (the test's by default), every request mapped
    private async Task<ICommandSession> StartAppAsync(string? appName = null, bool defaultName = false)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.AddOutput(_sink);
        if (defaultName)
            app.EnableAttach();
        else
            app.EnableAttach(o => o.AppName = appName ?? _appName);
        app.MapAttachAll();
        return await app.BuildSessionAsync(typeof(AttachClientTests).Assembly);
    }

    // the client, as TryRunClientAsync runs it, with the test's writers; null when it did not run
    private Task<int?> Client(params string[] args) => Client(o => o.AppName = _appName, args);

    private Task<int?> Client(Action<AttachOptions>? configure, params string[] args) =>
        CommandeerAttach.RunClientAsync(args, configure, TextReader.Null, _out, _error).WaitAsync(Patience);

    private string[] OutLines() =>
        _out.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    private static JsonElement Json(string reply) => JsonDocument.Parse(reply).RootElement;

    private string Script(params string[] lines)
    {
        var path = Path.Combine(_folder, "lines.cmdr");
        File.WriteAllLines(path, lines);
        return path;
    }

    private string NoInstanceMessage =>
        $"No running {_appName} accepts -r. Start it with attach enabled, or use -p to run the line in a new process.";

    private const string StubReply = "{\"line\":\"Note(hi)\",\"kind\":\"result\",\"request\":{\"text\":\"hi\"},\"value\":null}";

    [TestCase]
    [TestCase("-p", "X()")]
    [TestCase("--hotels", "h.json")]
    public async Task Without_r_the_client_does_not_run(params string[] args)
    {
        Environment.ExitCode = 0;

        var ran = await CommandeerAttach.TryRunClientAsync(args, o => o.AppName = _appName);
        var internalRun = await Client(args);

        Assert.Multiple(() =>
        {
            Assert.That(ran, Is.False);
            Assert.That(internalRun, Is.Null);
            Assert.That(Environment.ExitCode, Is.EqualTo(0));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Line_runs_in_the_running_instance()
    {
        await using var session = await StartAppAsync();

        var code = await Client("-r", "Note(hi)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(OutLines(), Has.Length.EqualTo(1));
            Assert.That(OutLines()[0], Is.EqualTo(new JsonFormatter().Format(_sink.Outcomes.Single())), "the server's reply as it came");
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("hi") }), "the app's output saw the line");
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Client_name_defaults_to_the_entry_assembly()
    {
        await using var session = await StartAppAsync(defaultName: true);

        // the default name is the test host's, which every test host on the machine shares: another one with attach on
        // (a second test run at the same time) would make two instances, so this one is chosen by its pid (F13)
        var code = await Client(configure: null, "--running", "Note(hi)", "--pid", Environment.ProcessId.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), _error.ToString());
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(Json(OutLines().Single()).GetProperty("line").GetString(), Is.EqualTo("Note(hi)"));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("hi") }));
        });
    }

    [TestCase("Fail()", 1, "result")]
    [TestCase("Nope()", 2, "parseError")]
    [TestCase("Bad(", 2, "parseError")]
    [TestCase("Boom()", 70, "result")]
    [TestCase("Help()", 0, "help")]
    public async Task Exit_code_comes_from_the_reply(string line, int expected, string kind)
    {
        await using var session = await StartAppAsync();

        var code = await Client("-r", line);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(expected));
            Assert.That(Json(OutLines().Single()).GetProperty("kind").GetString(), Is.EqualTo(kind));
            Assert.That(Json(OutLines().Single()).GetProperty("line").GetString(), Is.EqualTo(line));
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Repeated_r_stops_at_the_first_failure_unless_continue()
    {
        await using var session = await StartAppAsync();

        var stopped = await Client("-r", "Note(a)", "-r", "Fail()", "-r", "Note(b)");
        var stoppedLines = OutLines();
        var stoppedRequests = _sink.Requests.ToList();

        _out.GetStringBuilder().Clear();
        var continued = await Client("-r", "Note(a)", "-r", "Fail()", "-r", "Note(b)", "--continue");
        var continuedLines = OutLines();

        Assert.Multiple(() =>
        {
            Assert.That(stopped, Is.EqualTo(1));
            Assert.That(stoppedLines.Select(l => Json(l).GetProperty("line").GetString()), Is.EqualTo(new[] { "Note(a)", "Fail()" }));
            Assert.That(stoppedRequests, Is.EqualTo(new object[] { new NoteCommand("a"), new FailCommand() }));
            Assert.That(continued, Is.EqualTo(1));
            Assert.That(continuedLines.Select(l => Json(l).GetProperty("line").GetString()),
                Is.EqualTo(new[] { "Note(a)", "Fail()", "Note(b)" }));
        });
    }

    [Test]
    public async Task Script_runs_like_p_and_Exit_ends_it()
    {
        await using var session = await StartAppAsync();

        var failing = Script("", "# a comment", "Fail()", "Exit()", "Note(after)");
        var code = await Client("-r", "--script", failing, "--continue");
        var lines = OutLines();
        var error = _error.ToString();
        var requests = _sink.Requests.ToList();

        _out.GetStringBuilder().Clear();
        var clean = Script("Note(a)", "Exit()");
        var cleanCode = await Client("-r", "--script", clean);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1));
            Assert.That(lines.Select(l => Json(l).GetProperty("line").GetString()), Is.EqualTo(new[] { "Fail()" }), "Exit() has no reply");
            Assert.That(requests, Is.EqualTo(new object[] { new FailCommand() }), "Note(after) was not sent");
            Assert.That(error, Is.Empty, "no closed-connection message");
            Assert.That(cleanCode, Is.EqualTo(0));
            Assert.That(OutLines(), Has.Length.EqualTo(1));
        });
    }

    [Test]
    public async Task No_running_instance_gives_70()
    {
        var never = await Client("-r", "Note(hi)");
        var neverError = _error.ToString();
        var neverOut = _out.ToString();

        // one that started and closed
        await (await StartAppAsync()).DisposeAsync();
        _error.GetStringBuilder().Clear();
        var closed = await Client("-r", "Note(hi)");

        Assert.Multiple(() =>
        {
            Assert.That(never, Is.EqualTo(70));
            Assert.That(neverError.Trim(), Is.EqualTo(NoInstanceMessage));
            Assert.That(neverOut, Is.Empty);
            Assert.That(closed, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo(NoInstanceMessage));
            Assert.That(_out.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Several_instances_need_pid()
    {
        // the chosen instance is this process, so its pipe passes the client's owner check (R8)
        int first = Environment.ProcessId + 100_000, second = Environment.ProcessId;
        await using var a = AttachEndpoint.Listen(_appName, first);
        await using var b = AttachEndpoint.Listen(_appName, second);

        var ambiguous = await Client("-r", "Note(hi)");
        var ambiguousError = _error.ToString();
        var ambiguousOut = _out.ToString();

        var served = AttachStub.ServeOnceAsync(b, StubReply);
        var chosen = await Client("-r", "Note(hi)", "--pid", second.ToString());
        var request = await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(ambiguous, Is.EqualTo(64));
            Assert.That(ambiguousError.Trim(),
                Is.EqualTo($"2 instances of {_appName} are running (pids: {second}, {first}). Choose one with --pid."));
            Assert.That(ambiguousOut, Is.Empty);
            Assert.That(chosen, Is.EqualTo(0));
            Assert.That(Json(request).GetProperty("line").GetString(), Is.EqualTo("Note(hi)"), "the line reached that pid");
            Assert.That(OutLines(), Is.EqualTo(new[] { StubReply }));
        });
    }

    [Test]
    public async Task Pid_not_listening_gives_70()
    {
        await using var session = await StartAppAsync();
        var pid = Environment.ProcessId + 200_000;

        var code = await Client("-r", "Note(hi)", "--pid", pid.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo($"No {_appName} with pid {pid} accepts -r."));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_sink.Outcomes, Is.Empty);
        });
    }

    [Test]
    public async Task Closed_connection_gives_70()
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var served = AttachStub.ServeOnceAsync(listener, reply: null);

        var code = await Client("-r", "Note(hi)");
        var request = await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(request, Is.Not.Null, "the request was read before the server closed");
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo("The running app closed the connection."));
            Assert.That(_out.ToString(), Is.Empty);
        });
    }

    private const string FailReply =
        "{\"line\":\"Fail()\",\"kind\":\"result\",\"request\":{},\"error\":{\"code\":\"Validation\",\"message\":\"No.\"}}";

    [Test]
    public void Script_removed_after_the_check_still_sends()
    {
        var script = Script("Note(a)", "# a comment", "Note(b)");

        var arguments = ClientArguments.Parse(["-r", "--script", script]);
        File.Delete(script);

        Assert.Multiple(() =>
        {
            Assert.That(arguments.Misuse, Is.Null);
            Assert.That(arguments.Items.SelectMany(item => item.Lines()), Is.EqualTo(new[] { "Note(a)", "Note(b)" }));
        });
    }

    [Test]
    public async Task Unreadable_script_gives_64()
    {
        await using var session = await StartAppAsync();
        var script = Script("Note(a)");
        int? code;

        using (new FileStream(script, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            code = await Client("-r", "--script", script);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().Trim().Split(Environment.NewLine), Has.Length.EqualTo(1), "one message");
            Assert.That(_error.ToString(), Does.StartWith($"Cannot read script file {script}: "));
            Assert.That(_error.ToString().TrimEnd(), Does.EndWith(".").And.Not.EndWith(".."));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    [Test]
    public async Task Empty_line_gives_2()
    {
        await using var session = await StartAppAsync();

        var code = await Client("-r", "");

        var reply = Json(OutLines().Single());
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(2));
            Assert.That(reply.GetProperty("kind").GetString(), Is.EqualTo("parseError"));
            Assert.That(reply.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("Validation"));
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public async Task Busy_instance_has_its_own_message()
    {
        // one server instance only, already taken by another client: the client's connect waits its 5 s and times out
        var pid = Environment.ProcessId;
        await using var busy = new System.IO.Pipes.NamedPipeServerStream(
            AttachEndpoint.PipeName(_appName, pid), System.IO.Pipes.PipeDirection.InOut, maxNumberOfServerInstances: 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        var accepted = busy.WaitForConnectionAsync();
        await using var first = new System.IO.Pipes.NamedPipeClientStream(".", AttachEndpoint.PipeName(_appName, pid),
            System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        await first.ConnectAsync(5000);
        await accepted;

        var code = await Client("-r", "Note(hi)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(),
                Is.EqualTo($"{_appName} (pid {pid}) is running but did not accept the connection within 5 s. Try again."));
            Assert.That(_out.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task Continue_keeps_the_first_code_when_the_connection_closes()
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var served = AttachStub.ServeOnceAsync(listener, FailReply);

        var code = await Client("-r", "Fail()", "-r", "Note(b)", "--continue");
        await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1), "the first failure's code, not 70");
            Assert.That(OutLines(), Is.EqualTo(new[] { FailReply }));
            Assert.That(_error.ToString().Trim(), Is.EqualTo("The running app closed the connection."));
        });
    }

    [Test]
    public async Task Reply_timeout_gives_70()
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var served = AttachStub.ServeSilentAsync(listener);

        var code = await Client("-r", "Note(hi)", "--timeout", "1");
        var request = await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(Json(request).GetProperty("line").GetString(), Is.EqualTo("Note(hi)"));
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo("The running app did not reply within 1 s."));
            Assert.That(_out.ToString(), Is.Empty);
        });
    }

    [TestCase(new string[0], 60)]
    [TestCase(new[] { "--timeout", "5" }, 5)]
    [TestCase(new[] { "--timeout", "0" }, -1)]
    [TestCase(new[] { "--timeout", "4294967" }, 4294967)]
    [TestCase(new[] { "--timeout", "4294968" }, -1)]
    [TestCase(new[] { "--timeout", "2147483647" }, -1)]
    public void Reply_timeout_defaults_to_60_s(string[] timeout, int seconds)
    {
        var arguments = ClientArguments.Parse(["-r", "A()", .. timeout]);

        var expected = seconds < 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(seconds);
        Assert.Multiple(() =>
        {
            Assert.That(arguments.Misuse, Is.Null);
            Assert.That(arguments.ReplyTimeout, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task Timeout_0_waits_for_a_late_reply()
    {
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);
        var served = AttachStub.ServeOnceAsync(listener, StubReply, delay: TimeSpan.FromSeconds(2));

        var code = await Client("-r", "Note(hi)", "--timeout", "0");
        await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(OutLines(), Is.EqualTo(new[] { StubReply }));
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    // stands in a test case for a script file that exists
    private const string ExistingScript = "<existing script>";

    [TestCase(new[] { "-r", "--script", "missing.cmdr" }, "missing.cmdr")]
    [TestCase(new[] { "-r", "--script" }, "--script")]
    [TestCase(new[] { "-p", "A()", "-r", "B()" }, "-p and -r")]
    [TestCase(new[] { "-r", "B()", "-p", "A()" }, "-p and -r")]
    [TestCase(new[] { "-p", "X()", "-r", "Y()", "--output", "xml" }, "-p and -r")]
    [TestCase(new[] { "-r", "A()", "--output", "xml" }, "--output")]
    [TestCase(new[] { "-r", "A()", "--output" }, "--output")]
    [TestCase(new[] { "-r", "A()", "--pid", "abc" }, "--pid")]
    [TestCase(new[] { "-r", "A()", "--pid" }, "--pid")]
    [TestCase(new[] { "-r", "A()", "--script", ExistingScript }, "--script")]
    [TestCase(new[] { "--script", ExistingScript, "-r", "A()" }, "--script")]
    [TestCase(new[] { "-r", "A()", "--timeout" }, "--timeout")]
    [TestCase(new[] { "-r", "A()", "--timeout", "abc" }, "--timeout")]
    [TestCase(new[] { "-r", "A()", "--timeout", "-1" }, "--timeout")]
    [TestCase(new[] { "-r", "A()", "--timeout", "1.5" }, "--timeout")]
    [TestCase(new[] { "-r", "A()", "--timeout", "-r" }, "--timeout")]
    [TestCase(new[] { "-r", "A()", "--app-account" }, "--app-account takes an account name: -r \"Command(...)\" --app-account <name>.")]
    [TestCase(new[] { "-r", "A()", "--app-account", "--pid", "3" }, "--app-account takes an account name: -r \"Command(...)\" --app-account <name>.")]
    public async Task Misused_switches_give_64(string[] args, string named)
    {
        var script = Script("Note(a)");
        await using var session = await StartAppAsync();

        var code = await Client(args.Select(arg => arg == ExistingScript ? script : arg).ToArray());

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().Trim().Split(Environment.NewLine), Has.Length.EqualTo(1), "one message");
            Assert.That(_error.ToString(), Does.Contain(named));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    // design D34: one of Commandeer's switches written with '=' is a misuse with a hint
    [TestCase(new[] { "-r", "A()", "--timeout=5" },
        "--timeout takes its value after a space: write '--timeout 5', not '--timeout=5'.")]
    [TestCase(new[] { "-r", "A()", "--pid=42" },
        "--pid takes its value after a space: write '--pid 42', not '--pid=42'.")]
    [TestCase(new[] { "-r", "--script=f.cmdr" },
        "--script takes its value after a space: write '--script f.cmdr', not '--script=f.cmdr'.")]
    [TestCase(new[] { "-r", "A()", "--output=json" },
        "--output takes its value after a space: write '--output json', not '--output=json'.")]
    [TestCase(new[] { "-r", "A()", "--continue=1" }, "--continue takes no value.")]
    [TestCase(new[] { "-r", "A()", "--app-account=alice" },
        "--app-account takes its value after a space: write '--app-account alice', not '--app-account=alice'.")]
    public async Task Switch_with_equals_gives_64(string[] args, string message)
    {
        await using var session = await StartAppAsync();

        var code = await Client(args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().TrimEnd(), Is.EqualTo(message));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    [TestCase(new[] { "-r", "-r", "A()", "--output", "xml" }, "-r needs a line or a script: ")]
    [TestCase(new[] { "-r", "A()", "-r", "--output", "xml" }, "-r needs a line or a script: ")]
    [TestCase(new[] { "-r", "--continue", "--output", "xml" }, "--continue works only with lines or a script: ")]
    [TestCase(new[] { "--output", "xml", "-r", "-r", "A()" }, "--output takes one value, json")]
    [TestCase(new[] { "-r", "A()", "--pid=42", "--output", "xml" }, "--pid takes its value after a space: ")]
    public async Task Misuse_is_reported_left_to_right(string[] args, string message)
    {
        await using var session = await StartAppAsync();

        var code = await Client(args);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().Trim().Split(Environment.NewLine), Has.Length.EqualTo(1), "one message");
            Assert.That(_error.ToString(), Does.StartWith(message), "the first misuse, left to right");
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    // R11: the own account named as the app account still resolves, and the own pipe is still trusted
    [TestCase("Win", IncludePlatform = "Win")]
    [TestCase("Linux", IncludePlatform = "Linux")]
    public async Task App_account_of_own_user_runs_the_line(string platform)
    {
        await using var session = await StartAppAsync();

        var code = await Client("-r", "Note(a)", "--app-account", CurrentUser.Name);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), _error.ToString());
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(Json(OutLines().Single()).GetProperty("line").GetString(), Is.EqualTo("Note(a)"));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }));
        });
    }

    [Test]
    public async Task App_account_switch_wins_over_the_option()
    {
        await using var session = await StartAppAsync();

        // the option names no account: were it read, the client would stop with 64
        var code = await Client(o =>
        {
            o.AppName = _appName;
            o.AppAccount = "nobody-r11-option";
        }, "-r", "Note(a)", "--app-account", CurrentUser.Name);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), _error.ToString());
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }));
        });
    }

    [TestCase("switch", "Unknown account 'nobody-r11-xyz' given to --app-account.")]
    [TestCase("option", "Unknown account 'nobody-r11-xyz' given to AttachOptions.AppAccount.")]
    public async Task Unknown_app_account_gives_64(string given, string message)
    {
        await using var session = await StartAppAsync();

        var code = given == "switch"
            ? await Client("-r", "A()", "--app-account", "nobody-r11-xyz")
            : await Client(o =>
            {
                o.AppName = _appName;
                o.AppAccount = "nobody-r11-xyz";
            }, "-r", "A()");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().TrimEnd(), Is.EqualTo(message));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    // F21: a group resolves, but it is not one account (D35), so it gets a message of its own and 64
    [TestCase("switch", "Administrators", IncludePlatform = "Win")]
    [TestCase("switch", "BUILTIN\\Users", IncludePlatform = "Win")]
    [TestCase("option", "BUILTIN\\Users", IncludePlatform = "Win")]
    public async Task Group_app_account_gives_64(string given, string group)
    {
        await using var session = await StartAppAsync();

        var code = given == "switch"
            ? await Client("-r", "Note(a)", "--pid", Environment.ProcessId.ToString(), "--app-account", group)
            : await Client(o =>
            {
                o.AppName = _appName;
                o.AppAccount = group;
            }, "-r", "Note(a)");

        var givenTo = given == "switch" ? "--app-account" : "AttachOptions.AppAccount";
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().TrimEnd(), Is.EqualTo($"'{group}' given to {givenTo} is not a user or service account."));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    // F21: a well-known service account is one account, not a group; the own pipe is still trusted beside it
    [Test]
    [Platform("Win")]
    public async Task Service_app_account_is_accepted()
    {
        await using var session = await StartAppAsync();

        var code = await Client("-r", "Note(a)", "--pid", Environment.ProcessId.ToString(),
            "--app-account", @"NT AUTHORITY\NETWORK SERVICE");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), _error.ToString());
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }));
        });
    }

    [TestCase("")]
    [TestCase("  ")]
    public async Task Blank_app_account_switch_gives_64(string blank)
    {
        await using var session = await StartAppAsync();

        var code = await Client("-r", "Note(a)", "--app-account", blank);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().TrimEnd(),
                Is.EqualTo("--app-account takes an account name: -r \"Command(...)\" --app-account <name>."));
            Assert.That(_out.ToString(), Is.Empty);
            Assert.That(_sink.Outcomes, Is.Empty, "nothing was sent");
        });
    }

    // F21: an option bound from empty configuration is not set
    [TestCase("")]
    [TestCase("  ")]
    public async Task Blank_app_account_option_is_no_account(string blank)
    {
        await using var session = await StartAppAsync();

        var code = await Client(o =>
        {
            o.AppName = _appName;
            o.AppAccount = blank;
        }, "-r", "Note(a)", "--pid", Environment.ProcessId.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), _error.ToString());
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }));
        });
    }

    // F21: a stale file in the own folder with the pid of the live app-account instance (pid reuse) does not hide it;
    // the client connects where the listing found the instance
    [Test]
    [Platform("Linux")]
    [NonParallelizable]
    public async Task Stale_own_socket_does_not_hide_the_app_account_instance()
    {
        // short, for the socket path's limit; the app account's folder is <runtime>/commandeer
        var runtime = Path.Combine(Path.GetTempPath(), "cmdr-" + Guid.NewGuid().ToString("N")[..8]);
        var own = AttachEndpoint.Describe(_appName, Environment.ProcessId);
        var accountFolder = AttachEndpoint.AccountFolder;
        AttachEndpoint.AccountFolder = _ => Path.Combine(runtime, "commandeer");
        int? code;
        try
        {
            var app = CommandeerApp.CreateBuilder([]);
            app.AddOutput(_sink);
            app.EnableAttach(o => o.AppName = _appName);
            AttachExtensions.SetupOf(app).Listen = (name, pid) => AttachEndpoint.Listen(name, pid, null, runtime);
            app.MapAttachAll();
            await using var session = await app.BuildSessionAsync(typeof(AttachClientTests).Assembly);
            MakeStaleSocket(own);

            code = await Client("-r", "Note(a)", "--pid", Environment.ProcessId.ToString(), "--app-account", CurrentUser.Name);
        }
        finally
        {
            AttachEndpoint.AccountFolder = accountFolder;
            File.Delete(own);
            if (Directory.Exists(runtime))
                Directory.Delete(runtime, recursive: true);
        }

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), _error.ToString());
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }));
        });
    }

    /// <summary>
    /// Makes a socket file nothing listens on, as a killed process leaves it: .NET removes a socket's file when the
    /// socket that bound it is disposed, so it is bound under another name and moved into place (lessons).
    /// </summary>
    private static void MakeStaleSocket(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bound = path + ".bound";
        using (var stale = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            stale.Bind(new UnixDomainSocketEndPoint(bound));
            File.Move(bound, path);
        }

        Assert.That(File.Exists(path), Is.True, "the stale file was made");
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    [NonParallelizable]
    public async Task Unreadable_app_account_folder_gives_70()
    {
        // the app account's socket folder stands in for another account's: it exists, and this user cannot list it
        var folder = Path.Combine(_folder, "account");
        Directory.CreateDirectory(folder);
        File.SetUnixFileMode(folder, UnixFileMode.None);
        var accountFolder = AttachEndpoint.AccountFolder;
        AttachEndpoint.AccountFolder = _ => folder;
        int? code;
        try
        {
            // root (or a capability such as CAP_DAC_READ_SEARCH) lists a 0000 folder: the test has nothing to show there
            if (CanList(folder))
                Assert.Inconclusive($"a 0000 folder is readable to this user (uid {CurrentUser.UserId}, root?): {folder}");

            code = await Client("-r", "Note(a)", "--app-account", CurrentUser.Name);
        }
        finally
        {
            AttachEndpoint.AccountFolder = accountFolder;
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70));
            Assert.That(_error.ToString().TrimEnd(), Is.EqualTo(
                $"No running {_appName} found for this user or for {CurrentUser.Name} (cannot open {folder}: permission denied)."));
            Assert.That(_out.ToString(), Is.Empty);
        });
    }

    /// <summary>Whether this user can list a folder, as the client's listing would.</summary>
    private static bool CanList(string folder)
    {
        try
        {
            _ = Directory.EnumerateFiles(folder).ToList();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    [Test]
    public async Task Output_json_is_accepted_with_r()
    {
        await using var session = await StartAppAsync();

        var code = await Client("-r", "Note(hi)", "--output", "json");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(Json(OutLines().Single()).GetProperty("kind").GetString(), Is.EqualTo("result"));
        });
    }

    // a Main shaped as D26: the client line first, then an app that needs --hotels
    private static async Task<bool> MainShapedAsD26(string[] args, string appName)
    {
        if (await CommandeerAttach.TryRunClientAsync(args, o => o.AppName = appName))
            return false;

        var app = CommandeerApp.CreateBuilder(args);
        app.RequiredArgument("hotels");
        return true;
    }

    [Test]
    [NonParallelizable]
    public async Task Client_line_returns_before_the_app_is_built()
    {
        await using var session = await StartAppAsync();
        var originalOut = System.Console.Out;
        var originalError = System.Console.Error;
        var originalCode = Environment.ExitCode;
        bool builderReached;
        int exitCode;

        try
        {
            System.Console.SetOut(_out);
            System.Console.SetError(_error);
            Environment.ExitCode = 99;

            builderReached = await MainShapedAsD26(["-r", "Fail()"], _appName).WaitAsync(Patience);
            exitCode = Environment.ExitCode;
        }
        finally
        {
            System.Console.SetOut(originalOut);
            System.Console.SetError(originalError);
            Environment.ExitCode = originalCode;
        }

        Assert.Multiple(() =>
        {
            Assert.That(builderReached, Is.False, "Main returned before CreateBuilder");
            Assert.That(exitCode, Is.EqualTo(1), "TryRunClientAsync set the exit code");
            Assert.That(Json(OutLines().Single()).GetProperty("line").GetString(), Is.EqualTo("Fail()"));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new FailCommand() }));
        });
    }

    [TestCase(typeof(UnauthorizedAccessException), true)]
    [TestCase(typeof(TimeoutException), true)]
    [TestCase(typeof(IOException), true)]
    [TestCase(typeof(SocketException), true)]
    [TestCase(typeof(InvalidOperationException), false)]
    public void Connect_refused_or_gone_is_not_listening(Type exception, bool notListening)
    {
        // UnauthorizedAccessException: a pipe of another user on the same Windows host, which its ACL shuts this user out of
        var thrown = (Exception)Activator.CreateInstance(exception)!;

        Assert.That(AttachClient.IsNotListening(thrown), Is.EqualTo(notListening));
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public async Task Pipe_of_another_user_is_not_an_instance()
    {
        // pipe names are machine-wide: this one stands in for another user's instance, its ACL denies this user
        var foreign = Environment.ProcessId + 400_000;
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var security = new System.IO.Pipes.PipeSecurity();
        security.AddAccessRule(new System.IO.Pipes.PipeAccessRule(
            identity.User!, System.IO.Pipes.PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Deny));
        await using var other = System.IO.Pipes.NamedPipeServerStreamAcl.Create(
            AttachEndpoint.PipeName(_appName, foreign), System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous, 0, 0, security);
        await using var session = await StartAppAsync();

        var own = await Client("-r", "Note(hi)");
        var ownError = _error.ToString();
        var ownOut = OutLines();

        _error.GetStringBuilder().Clear();
        _out.GetStringBuilder().Clear();
        var chosen = await Client("-r", "Note(hi)", "--pid", foreign.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(AttachEndpoint.Instances(_appName), Is.EqualTo(new[] { Environment.ProcessId }));
            Assert.That(own, Is.EqualTo(0), ownError);
            Assert.That(ownOut, Has.Length.EqualTo(1), "the line ran in this user's instance");
            Assert.That(chosen, Is.EqualTo(70));
            Assert.That(_error.ToString().Trim(), Is.EqualTo($"No {_appName} with pid {foreign} accepts -r."));
            Assert.That(_out.ToString(), Is.Empty);
        });
    }

    [Test]
    [Platform("Linux")]
    public async Task Stale_socket_is_not_an_instance()
    {
        var path = AttachEndpoint.Describe(_appName, Environment.ProcessId + 300_000);
        MakeStaleSocket(path);

        try
        {
            var code = await Client("-r", "Note(hi)");

            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(path), Is.True, "the stale file is there");
                Assert.That(code, Is.EqualTo(70));
                Assert.That(_error.ToString().Trim(), Is.EqualTo(NoInstanceMessage));
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task Cancelled_Exits130AndTheLineRunsOn()
    {
        // Ctrl+C in the client (A2, design D37): it stops waiting, the line runs on in the app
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
        await using var session = await app.BuildSessionAsync(typeof(AttachClientTests).Assembly);
        using var interrupted = new CancellationTokenSource();

        var client = CommandeerAttach.RunClientAsync(
            ["-r", "Note(a)", "-r", "Note(b)"], o => o.AppName = _appName, TextReader.Null, _out, _error, interrupted.Token);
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
            Assert.That(_out.ToString(), Is.Empty, "nothing more on stdout");
            Assert.That(_sink.Outcomes.Select(o => o.Request), Is.EqualTo(new object[] { new NoteCommand("a") }), "Note(a) ran on; Note(b) was never sent");
            Assert.That(_sink.Outcomes[0].Result.IsSuccess, Is.True, "the line was not cancelled");
        });
    }
}
