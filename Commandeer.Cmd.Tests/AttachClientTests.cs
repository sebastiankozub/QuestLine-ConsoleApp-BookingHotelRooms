using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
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
        CommandeerAttach.RunClientAsync(args, configure, _out, _error).WaitAsync(Patience);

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

    // a server that is not an app: accepts the first client that sends a request (the client's probe for instances
    // connects and leaves first; on Windows a probe that left before the wait breaks that pipe instance, which the
    // listener reports as an IOException and replaces), keeps that request, answers with reply or closes when null
    private static async Task<string> ServeOnceAsync(AttachListener listener, string? reply)
    {
        while (true)
        {
            Stream accepted;
            try
            {
                accepted = await listener.AcceptAsync(CancellationToken.None);
            }
            catch (IOException)
            {
                continue;
            }

            await using var stream = accepted;
            using var reader = new StreamReader(stream, new UTF8Encoding(false), false, leaveOpen: true);
            var request = await reader.ReadLineAsync();
            if (request is null)
                continue;

            if (reply is not null)
            {
                var bytes = Encoding.UTF8.GetBytes(reply + "\n");
                await stream.WriteAsync(bytes);
                await stream.FlushAsync();
            }

            return request;
        }
    }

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

        var code = await Client(configure: null, "--running", "Note(hi)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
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
        int first = Environment.ProcessId, second = Environment.ProcessId + 100_000;
        await using var a = AttachEndpoint.Listen(_appName, first);
        await using var b = AttachEndpoint.Listen(_appName, second);

        var ambiguous = await Client("-r", "Note(hi)");
        var ambiguousError = _error.ToString();
        var ambiguousOut = _out.ToString();

        var served = ServeOnceAsync(b, StubReply);
        var chosen = await Client("-r", "Note(hi)", "--pid", second.ToString());
        var request = await served.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(ambiguous, Is.EqualTo(64));
            Assert.That(ambiguousError.Trim(),
                Is.EqualTo($"2 instances of {_appName} are running (pids: {first}, {second}). Choose one with --pid."));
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
        var served = ServeOnceAsync(listener, reply: null);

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

    // stands in a test case for a script file that exists
    private const string ExistingScript = "<existing script>";

    [TestCase(new[] { "-r" }, "-r")]
    [TestCase(new[] { "--running" }, "--running")]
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
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stale = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            // bound and closed: the file stays behind and nothing listens on it
            stale.Bind(new UnixDomainSocketEndPoint(path));
        }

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
}
