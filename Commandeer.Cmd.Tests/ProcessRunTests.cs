using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.App;
using Commandeer.Console;
using Commandeer.Cqrs;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// <c>-p</c> runs through <see cref="CommandeerAppExtensions.RunOrProcessAsync(CommandeerApp, System.Reflection.Assembly[])"/>:
/// lines and scripts in this process, exit codes from each outcome (design 6.3, D26-D29).
/// </summary>
public class ProcessRunTests
{
    // this assembly is scanned as the app: its commands (Note(text), Fail(), Boom(), ...) are in TestApp.cs

    // every outcome the app's output gets
    private sealed class RecordingSink : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];

        public IEnumerable<object> Requests => Outcomes.Where(o => o.Request is not null).Select(o => o.Request!);

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            return ValueTask.CompletedTask;
        }
    }

    // an app's own console text, such as the booking sample's tables
    private sealed class TextFormatter : IOutputFormatter
    {
        public string Format(SessionOutcome outcome) => $"TEXT {outcome.Kind} [{outcome.Line}]";
    }

    // a -p run never reads the prompt's input
    private sealed class UnreadableInput : TextReader
    {
        public override int Read() => throw new AssertionException("Input was read.");

        public override string? ReadLine() => throw new AssertionException("Input was read.");
    }

    private RecordingSink _sink = null!;
    private StringWriter _console = null!;
    private StringWriter _error = null!;
    private string _folder = null!;

    [SetUp]
    public void SetUp()
    {
        _sink = new RecordingSink();
        _console = new StringWriter();
        _error = new StringWriter();
        _folder = Path.Combine(Path.GetTempPath(), "commandeer-cmd-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void TearDown()
    {
        _console.Dispose();
        _error.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // an app on the test console, with a prompt that must not show in a -p run
    private CommandeerApp CreateApp(string[] args, TextReader? input = null)
    {
        var app = CommandeerApp.CreateBuilder(args);
        app.Input = input ?? new UnreadableInput();
        app.Console.Output = _console;
        app.Console.Prompt = "PROMPT> ";
        return app;
    }

    private Task<int> Run(CommandeerApp app) =>
        CommandeerAppExtensions.RunOrProcessAsync(app, _error, [typeof(ProcessRunTests).Assembly]);

    private Task<int> Run(params string[] args)
    {
        var app = CreateApp(args);
        app.AddOutput(_sink);
        return Run(app);
    }

    // stands in a test case for a script file that exists
    private const string ExistingScript = "<existing script>";

    private string Script(params string[] lines)
    {
        var path = Path.Combine(_folder, "lines.cmdr");
        File.WriteAllLines(path, lines);
        return path;
    }

    [TestCase("-p")]
    [TestCase("--process")]
    public async Task OneLine_RunsWithoutPromptAndExitsZero(string process)
    {
        var code = await Run(process, "Note(x)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.Exit }));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(_console.ToString(), Is.Empty, "no prompt");
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [TestCase("Fail()", 1)]
    [TestCase("Bad(", 2)]
    [TestCase("Boom()", 70)]
    [TestCase("Help()", 0)]
    [TestCase("Exit()", 0)]
    public async Task ExitCode_FollowsTheOutcome(string line, int expected)
    {
        var code = await Run("-p", line);

        Assert.That(code, Is.EqualTo(expected));
    }

    [Test]
    public async Task RepeatedLines_StopAtTheFirstFailure()
    {
        var code = await Run("-p", "Note(a)", "-p", "Fail()", "-p", "Note(b)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a"), new FailCommand() }));
            Assert.That(_sink.Outcomes[^1].Kind, Is.EqualTo(OutcomeKind.Exit));
        });
    }

    [Test]
    public async Task Continue_RunsEveryLineAndExitsWithTheFirstFailure()
    {
        var code = await Run("-p", "Bad(", "-p", "Fail()", "-p", "Note(b)", "--continue");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(2));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Bad(", "Fail()", "Note(b)", "" }));
        });
    }

    [Test]
    public async Task Script_SkipsBlankAndCommentLines()
    {
        var script = Script("", "# comment", "  # indented comment", "Note(a)", "Note(b)");

        var code = await Run("-p", "--script", script);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Note(a)", "Note(b)", "" }));
        });
    }

    [Test]
    public async Task Script_ExitEndsItAndKeepsTheFailure()
    {
        var script = Script("Fail()", "Exit()", "Note(c)");

        var code = await Run("-p", "--script", script, "--continue");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Fail()", "Exit()" }));
        });
    }

    [Test]
    public async Task LineThenScript_RunInTheOrderGiven()
    {
        var script = Script("Note(b)", "Note(c)");

        var code = await Run("-p", "Note(a)", "-p", "--script", script);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Note(a)", "Note(b)", "Note(c)", "" }));
        });
    }

    [Test]
    public async Task ExitLine_EndsTheRun()
    {
        var code = await Run("-p", "Note(a)", "-p", "Exit()", "-p", "Note(b)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Note(a)", "Exit()" }));
        });
    }

    [Test]
    public async Task ExitFirst_EndsTheRunBeforeLaterItems()
    {
        var code = await Run("-p", "Exit()", "-p", "Note(b)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Exit()" }));
        });
    }

    [Test]
    public async Task ScriptExit_EndsTheWholeRun()
    {
        var script = Script("Note(a)", "Exit()", "Note(c)");

        var code = await Run("-p", "--script", script, "-p", "Note(b)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Note(a)", "Exit()" }));
        });
    }

    [Test]
    public async Task ScriptThenLine_RunInTheOrderGiven()
    {
        var script = Script("Note(b)", "Note(c)");

        var code = await Run("-p", "--script", script, "-p", "Note(d)");

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Line), Is.EqualTo(new[] { "Note(b)", "Note(c)", "Note(d)", "" }));
        });
    }

    // design D34: one of Commandeer's switches written with '=' is a misuse with a hint, not a quiet prompt
    [TestCase(new[] { "--script=f.cmdr" },
        "--script takes its value after a space: write '--script f.cmdr', not '--script=f.cmdr'.")]
    [TestCase(new[] { "-p", "A()", "--output=json" },
        "--output takes its value after a space: write '--output json', not '--output=json'.")]
    [TestCase(new[] { "-p=A()" }, "-p takes its value after a space: write '-p A()', not '-p=A()'.")]
    [TestCase(new[] { "--process=A()" },
        "--process takes its value after a space: write '--process A()', not '--process=A()'.")]
    [TestCase(new[] { "-r=A()" }, "-r takes its value after a space: write '-r A()', not '-r=A()'.")]
    [TestCase(new[] { "--running=A()" },
        "--running takes its value after a space: write '--running A()', not '--running=A()'.")]
    [TestCase(new[] { "-p", "A()", "--pid=42" },
        "--pid takes its value after a space: write '--pid 42', not '--pid=42'.")]
    [TestCase(new[] { "-p", "A()", "--timeout=5" },
        "--timeout takes its value after a space: write '--timeout 5', not '--timeout=5'.")]
    [TestCase(new[] { "-p", "A()", "--continue=yes" }, "--continue takes no value.")]
    [TestCase(new[] { "-p", "--script=f.cmdr" },
        "--script takes its value after a space: write '--script f.cmdr', not '--script=f.cmdr'.")]
    [TestCase(new[] { "-p", "--output=json" },
        "--output takes its value after a space: write '--output json', not '--output=json'.")]
    [TestCase(new[] { "--output=json", "-p" },
        "--output takes its value after a space: write '--output json', not '--output=json'.")]
    public async Task SwitchWithEquals_Exit64WithAHint(string[] args, string message)
    {
        var app = CreateApp(args);
        app.AddOutput(_sink);
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().TrimEnd(), Is.EqualTo(message));
            Assert.That(started, Is.False, "OnStart ran");
            Assert.That(_sink.Outcomes, Is.Empty);
            Assert.That(_console.ToString(), Is.Empty);
        });
    }

    // a startup check that fails (P9's validators), at the prompt and in a -p run
    [TestCase("-p")]
    [TestCase("prompt")]
    public async Task StartupException_ExitsWithUsageAndTheMessage(string mode)
    {
        var app = CreateApp(mode == "-p" ? ["-p", "Note(a)"] : []);
        app.AddOutput(_sink);
        var failure = new StartupException(["--orders is missing."], "Usage: orders --orders <orders>");
        app.OnStart(_ => throw failure);

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString(), Is.EqualTo(failure.Message + Environment.NewLine));
            Assert.That(_sink.Outcomes, Is.Empty, "no line ran");
            Assert.That(_console.ToString(), Is.Empty);
        });
    }

    /// <summary>
    /// Options bound with <c>Options&lt;T&gt;</c>, whose page size can be given badly on the command line.
    /// </summary>
    private sealed class PageOptions
    {
        public int PageSize { get; set; } = 20;
    }

    // a setting the binder cannot convert is a startup problem (F33), not Microsoft's InvalidOperationException
    [Test]
    public async Task UnconvertibleOption_ExitsWith64()
    {
        var app = CreateApp(["--Orders:PageSize", "abc", "-p", "Note(a)"]);
        app.AddOutput(_sink);
        app.Options<PageOptions>("Orders");
        var usage = "Usage: " + System.Reflection.Assembly.GetEntryAssembly()!.GetName().Name;
        var expected = new StartupException(["Orders: 'abc' is not a valid whole number for PageSize."], usage);

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString(), Is.EqualTo(expected.Message + Environment.NewLine));
            Assert.That(_sink.Outcomes, Is.Empty, "no line ran");
            Assert.That(_console.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task AppArgumentWithEquals_IsLeftToTheApp()
    {
        var app = CreateApp(["--orders=o.json", "-p", "Note(a)"]);
        app.AddOutput(_sink);

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_error.ToString(), Is.Empty);
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("a") }));
            Assert.That(app.RequiredArgument("orders"), Is.EqualTo("o.json"));
        });
    }

    [TestCase(new[] { "-p" }, "-p")]
    [TestCase(new[] { "-p", "--script" }, "--script")]
    [TestCase(new[] { "-p", "--script", "missing.cmdr" }, "missing.cmdr")]
    [TestCase(new[] { "-p", "X()", "-r", "Y()" }, "-r")]
    [TestCase(new[] { "--script", "f.cmdr" }, "--script")]
    [TestCase(new[] { "-p", "Setup()", "--script", "f.cmdr" }, "--script")]
    [TestCase(new[] { "-p", "--script", ExistingScript, "--script", "b.cmdr" }, "--script")]
    [TestCase(new[] { "--continue" }, "--continue")]
    [TestCase(new[] { "-r", "X()" }, "CommandeerAttach.TryRunClientAsync(args)")]
    [TestCase(new[] { "-p", "X()", "--output", "xml" }, "--output")]
    [TestCase(new[] { "-p", "X()", "--output", "JSON" }, "--output")]
    [TestCase(new[] { "-p", "X()", "--output" }, "--output")]
    [TestCase(new[] { "--output", "-p", "X()" }, "--output")]
    [TestCase(new[] { "-p", "X()", "--output", "--continue" }, "--output")]
    [TestCase(new[] { "--output", "json" }, "--output")]
    [TestCase(new[] { "-p", "-Note(a)" }, "-p needs a line or a script: ")]
    public async Task MisusedSwitches_Exit64BeforeAnythingIsBuilt(string[] args, string named)
    {
        var script = Script("Note(a)");
        var app = CreateApp(args.Select(arg => arg == ExistingScript ? script : arg).ToArray());
        app.AddOutput(_sink);
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString(), Does.Contain(named));
            Assert.That(started, Is.False, "OnStart ran");
            Assert.That(_sink.Outcomes, Is.Empty);
            Assert.That(_console.ToString(), Is.Empty);
        });
    }

    [TestCase("--pid", "42")]
    [TestCase("-p", "Note(x)", "--pid", "42")]
    public async Task Pid_without_r_gives_64(params string[] args)
    {
        var app = CreateApp(args);
        app.AddOutput(_sink);
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString(), Does.StartWith("--pid works only with -r: "));
            Assert.That(started, Is.False, "OnStart ran");
            Assert.That(_sink.Outcomes, Is.Empty);
        });
    }

    [TestCase("--timeout", "5")]
    [TestCase("-p", "Note(x)", "--timeout", "5")]
    public async Task Timeout_without_r_gives_64(params string[] args)
    {
        var app = CreateApp(args);
        app.AddOutput(_sink);
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString(), Does.StartWith("--timeout works only with -r: "));
            Assert.That(started, Is.False, "OnStart ran");
            Assert.That(_sink.Outcomes, Is.Empty);
        });
    }

    [TestCase("--app-account", "alice")]
    [TestCase("-p", "Note(x)", "--app-account", "alice")]
    public async Task App_account_without_r_gives_64(params string[] args)
    {
        var app = CreateApp(args);
        app.AddOutput(_sink);
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().TrimEnd(),
                Is.EqualTo("--app-account works only with -r: -r \"Command(...)\" --app-account <name>."));
            Assert.That(started, Is.False, "OnStart ran");
            Assert.That(_sink.Outcomes, Is.Empty);
        });
    }

    [TestCase("-p", "Note(x)")]
    [TestCase("-p", "Note(x)", "--output", "json")]
    public void BadLogLevel_FailsAtStartupBeforeOnStart(params string[] args)
    {
        var app = CreateApp(args);
        app.AddOutput(_sink);
        app.Configuration.AddInMemoryCollection([new KeyValuePair<string, string?>("Logging:LogLevel:Default", "Loud")]);
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        var failure = Assert.ThrowsAsync<InvalidOperationException>(() => Run(app));

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Message, Is.EqualTo(
                "Logging:LogLevel:Default is 'Loud', which is not a log level (Trace, Debug, Information, Warning, Error, Critical, None)."));
            Assert.That(started, Is.False, "OnStart ran");
            Assert.That(_sink.Outcomes, Is.Empty);
            Assert.That(_console.ToString(), Is.Empty, "a JSON consumer reads no line");
            Assert.That(_error.ToString(), Is.Empty);
        });
    }

    [Test]
    public void Script_removed_after_the_check_still_runs()
    {
        var script = Script("Note(a)", "", "# a comment", "Note(b)");

        var arguments = ProcessArguments.Parse(["-p", "--script", script]);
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
        var script = Script("Note(a)");
        var app = CreateApp(["-p", "--script", script]);
        app.AddOutput(_sink);
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });
        int code;

        using (new FileStream(script, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(_error.ToString().Trim().Split(Environment.NewLine), Has.Length.EqualTo(1), "one message");
            Assert.That(_error.ToString(), Does.StartWith($"Cannot read script file {script}: "));
            Assert.That(_error.ToString().TrimEnd(), Does.EndWith(".").And.Not.EndWith(".."));
            Assert.That(started, Is.False, "OnStart ran");
            Assert.That(_sink.Outcomes, Is.Empty);
            Assert.That(_console.ToString(), Is.Empty);
        });
    }

    [Test]
    public async Task JsonDefault_LeavesTheExitOutcomeOut()
    {
        var app = CreateApp(["-p", "Note(x)", "-p", "Note(y)"]);

        var code = await Run(app);

        var lines = _console.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(lines, Has.Length.EqualTo(2));
            Assert.That(lines, Has.All.StartWith("{"));
            Assert.That(lines[0], Does.Contain("Note(x)"));
            Assert.That(lines[1], Does.Contain("Note(y)"));
            Assert.That(_console.ToString(), Does.Not.Contain("PROMPT>"));
        });
    }

    private string[] ConsoleLines() =>
        _console.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    // an app with its own text on the console, as the booking sample has
    private CommandeerApp CreateTextApp(params string[] args)
    {
        var app = CreateApp(args);
        app.AddTextOutput(app.Console.Output, new TextFormatter());
        return app;
    }

    [Test]
    public async Task OutputJson_ReplacesTheConsoleText()
    {
        var json = CreateTextApp("-p", "Note(x)", "-p", "Note(y)", "--output", "json");

        var code = await Run(json);
        var lines = ConsoleLines();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(lines, Has.Length.EqualTo(2));
            Assert.That(lines, Has.All.StartWith("{\"line\":"));
            Assert.That(lines[0], Does.Contain("\"line\":\"Note(x)\"").And.Contain("\"kind\":\"result\""));
            Assert.That(lines[1], Does.Contain("\"line\":\"Note(y)\""));
            Assert.That(_console.ToString(), Does.Not.Contain("TEXT").And.Not.Contain("\"kind\":\"exit\"").And.Not.Contain("PROMPT>"));
            Assert.That(_error.ToString(), Is.Empty);
        });

        _console.GetStringBuilder().Clear();
        var text = CreateTextApp("-p", "Note(x)");

        await Run(text);

        Assert.That(_console.ToString(), Is.EqualTo($"TEXT Result [Note(x)]{Environment.NewLine}TEXT Exit []{Environment.NewLine}"),
            "the switch is what changes it");
    }

    [Test]
    public async Task OutputJson_KeepsTheOtherOutputs()
    {
        using var file = new StringWriter();
        var app = CreateTextApp("-p", "Note(x)", "--output", "json");
        app.AddOutput(_sink);
        app.AddTextOutput(file, new TextFormatter());

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.Exit }));
            Assert.That(file.ToString(), Is.EqualTo($"TEXT Result [Note(x)]{Environment.NewLine}TEXT Exit []{Environment.NewLine}"));
            Assert.That(ConsoleLines(), Has.Length.EqualTo(1));
            Assert.That(_console.ToString(), Does.Contain("\"line\":\"Note(x)\"").And.Not.Contain("TEXT"));
        });
    }

    [Test]
    [NonParallelizable]
    public async Task OutputJson_ReplacesConsoleOutButNotStderr()
    {
        var originalOut = System.Console.Out;
        var originalError = System.Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        string onConsoleOut, jsonForOut, onConsoleError, jsonForError;

        try
        {
            System.Console.SetOut(stdout);
            System.Console.SetError(stderr);

            var outApp = CreateApp(["-p", "Note(x)", "--output", "json"]);
            outApp.AddTextOutput(System.Console.Out, new TextFormatter());
            await Run(outApp);
            onConsoleOut = stdout.ToString();
            jsonForOut = _console.ToString();

            _console.GetStringBuilder().Clear();
            var errorApp = CreateApp(["-p", "Note(x)", "--output", "json"]);
            errorApp.AddTextOutput(System.Console.Error, new TextFormatter());
            await Run(errorApp);
            onConsoleError = stderr.ToString();
            jsonForError = _console.ToString();
        }
        finally
        {
            System.Console.SetOut(originalOut);
            System.Console.SetError(originalError);
        }

        Assert.Multiple(() =>
        {
            Assert.That(onConsoleOut, Is.Empty, "the Console.Out text output is replaced");
            Assert.That(jsonForOut, Does.StartWith("{\"line\":\"Note(x)\""));
            Assert.That(onConsoleError, Does.Contain("TEXT Result [Note(x)]"), "the Console.Error text output is kept");
            Assert.That(jsonForError, Does.StartWith("{\"line\":\"Note(x)\""));
        });
    }

    [Test]
    public async Task OutputJson_ReplacesAnAppJsonOutputOnTheConsole()
    {
        var app = CreateApp(["-p", "Note(x)", "--output", "json"]);
        app.AddJsonOutput(app.Console.Output);

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(ConsoleLines(), Has.Length.EqualTo(1));
            Assert.That(ConsoleLines()[0], Does.StartWith("{\"line\":\"Note(x)\""));
        });
    }

    [Test]
    public async Task OutputJson_WithNoOutputIsTheDefault()
    {
        var code = await Run(CreateApp(["-p", "Note(x)", "--output", "json"]));
        var json = _console.ToString();

        _console.GetStringBuilder().Clear();
        await Run(CreateApp(["-p", "Note(x)"]));

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(json, Is.EqualTo(_console.ToString()));
            Assert.That(json.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries), Has.Length.EqualTo(1));
        });
    }

    [TestCase("Fail()", 1, "\"kind\":\"result\"", "\"error\":{\"code\":\"Validation\"")]
    [TestCase("Bad(", 2, "\"kind\":\"parseError\"", "\"error\":")]
    [TestCase("Boom()", 70, "\"kind\":\"result\"", "\"error\":{\"code\":\"Unexpected\"")]
    [TestCase("Help()", 0, "\"kind\":\"help\"", "\"value\":")]
    public async Task OutputJson_KeepsTheExitCodes(string line, int expected, string kind, string body)
    {
        var code = await Run(CreateTextApp("-p", line, "--output", "json"));

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(expected));
            Assert.That(ConsoleLines(), Has.Length.EqualTo(1));
            Assert.That(ConsoleLines()[0], Does.Contain(kind).And.Contain(body));
            Assert.That(_console.ToString(), Does.Not.Contain("TEXT"));
        });
    }

    [Test]
    public async Task OutputJson_KeepsTheExitCodesWithContinue()
    {
        var code = await Run(CreateTextApp("-p", "Note(a)", "-p", "Fail()", "-p", "Bad(", "--continue", "--output", "json"));
        var lines = ConsoleLines();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1), "the first failure's code");
            Assert.That(lines, Has.Length.EqualTo(3));
            Assert.That(lines[0], Does.Contain("\"line\":\"Note(a)\""));
            Assert.That(lines[1], Does.Contain("\"line\":\"Fail()\"").And.Contain("\"error\":"));
            Assert.That(lines[2], Does.Contain("\"line\":\"Bad(\"").And.Contain("\"kind\":\"parseError\""));
        });
    }

    [Test]
    public async Task WithoutP_RunsThePrompt()
    {
        var app = CreateApp(["--name", "v"], new StringReader("Note(x)"));
        app.AddOutput(_sink);

        var code = await Run(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_console.ToString(), Does.StartWith("PROMPT> "));
            Assert.That(_sink.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(app.RequiredArgument("name"), Is.EqualTo("v"));
        });
    }

    [Test]
    public async Task RunMode_IsProcessOnlyForP()
    {
        var modes = new List<RunMode>();

        foreach (var app in new[] { CreateApp(["-p", "Note(x)"]), CreateApp([], new StringReader("")) })
        {
            app.AddOutput(_sink);
            app.OnStart(services =>
            {
                modes.Add(services.GetRequiredService<RunMode>());
                return Task.CompletedTask;
            });
            await Run(app);
        }

        Assert.That(modes, Is.EqualTo(new[] { RunMode.Process, RunMode.Prompt }));
    }

    // Ctrl+C (A2, design D37): the app's interrupt source is a fake one the test presses

    /// <summary>Presses Ctrl+C once it has the first outcome, so the press comes between two lines.</summary>
    private sealed class PressingSink(FakeInterrupts interrupts) : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            if (Outcomes.Count == 1)
                interrupts.Press();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A console's input: ReadLine blocks until the test ends it.</summary>
    private sealed class BlockingInput : TextReader
    {
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void End() => _end.TrySetResult();

        public override string? ReadLine()
        {
            _end.Task.Wait();
            return null;
        }
    }

    [Test]
    public async Task Interrupt_StopsTheRunWith130()
    {
        var interrupts = new FakeInterrupts();
        var log = new HandlerLog();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        log.BeforeNote = async _ =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, log.NoteToken);
        };
        var app = CreateApp(["-p", "Note(a)", "-p", "Note(b)", "--continue"]);
        app.Interrupts = interrupts;
        app.Services.AddSingleton(log);
        app.AddOutput(_sink);

        var run = Run(app);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        interrupts.Press();
        var code = await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(130));
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.Exit }), "closed");
            Assert.That(_sink.Outcomes[0].Result.Error, Is.EqualTo(Error.Cancelled("Note was cancelled.")));
            Assert.That(log.Entries, Is.EqualTo(new[] { "start a" }), "Note(b) did not run, even with --continue");
            Assert.That(interrupts.Listeners, Is.Zero, "the run stopped listening");
        });
    }

    [Test]
    public async Task InterruptBetweenLines_Exits130()
    {
        var interrupts = new FakeInterrupts();
        var sink = new PressingSink(interrupts);
        var app = CreateApp(["-p", "Note(a)", "-p", "Note(b)"]);
        app.Interrupts = interrupts;
        app.AddOutput(sink);

        var code = await Run(app).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(130));
            Assert.That(sink.Outcomes.Select(o => o.Request), Is.EqualTo(new object?[] { new NoteCommand("a"), null }), "Note(a), then the exit");
            Assert.That(sink.Outcomes[0].Result.IsSuccess, Is.True);
        });
    }

    [Test]
    public async Task TwoInterrupts_AtThePrompt_Return0()
    {
        var interrupts = new FakeInterrupts();
        var input = new BlockingInput();
        var app = CreateApp([], input);
        app.Interrupts = interrupts;
        app.AddOutput(_sink);

        var run = Run(app);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (interrupts.Listeners == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(5);
        interrupts.Press();
        while (!_console.ToString().Contains("Press Ctrl+C again to exit.") && DateTime.UtcNow < deadline)
            await Task.Delay(5);
        interrupts.Press();
        int code;
        try
        {
            code = await run.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            input.End();
            input.Dispose();
        }

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Exit }));
            Assert.That(_console.ToString(), Does.Contain("Press Ctrl+C again to exit."));
        });
    }

    /// <summary>
    /// Outside Commandeer's exception behaviour: lets the caller's cancellation through as an exception, so the
    /// dispatcher the session sees throws it, as an <see cref="IDispatcher"/> without that behaviour does.
    /// </summary>
    private sealed class LettingCancellationThrough<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
        where TRequest : IRequest<TResponse>
    {
        public int Order => -500;

        public async Task<Result<TResponse>> HandleAsync(
            TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
        {
            var result = await next();
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
    }

    [Test]
    public async Task DispatcherLettingCancellationThrough_WritesACancelledLineAnd130()
    {
        var interrupts = new FakeInterrupts();
        var log = new HandlerLog();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        log.BeforeNote = async _ =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, log.NoteToken);
        };
        var app = CreateTextApp("-p", "Note(a)", "-p", "Note(b)", "--continue", "--output", "json");
        app.Interrupts = interrupts;
        app.Services.AddSingleton(log);
        app.Services.AddCommandeerBehavior(typeof(LettingCancellationThrough<,>));
        app.AddOutput(_sink);

        var run = Run(app);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        interrupts.Press();
        var code = await run.WaitAsync(TimeSpan.FromSeconds(10));
        var lines = ConsoleLines();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(130));
            Assert.That(lines, Has.Length.EqualTo(1));
            Assert.That(lines[0], Does.Contain("\"line\":\"Note(a)\"")
                .And.Contain("\"error\":{\"code\":\"Cancelled\"").And.Contain("Note was cancelled."));
            Assert.That(log.Entries, Is.EqualTo(new[] { "start a" }), "Note(b) did not run");
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.Exit }), "closed");
        });
    }
}
