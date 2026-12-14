using Microsoft.Extensions.DependencyInjection;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// <c>-p</c> runs through <see cref="CommandeerAppExtensions.RunOrProcessAsync(CommandeerApp, System.Reflection.Assembly[])"/>:
/// lines and scripts in this process, exit codes from each outcome (design 6.3, D26-D29).
/// </summary>
public class ProcessRunTests
{
    // this assembly is scanned as the app: these become Note(text), Fail() and Boom()
    public record NoteCommand(string Text) : ICommand;

    public record FailCommand : ICommand;

    public record BoomCommand : ICommand;

    private sealed class NoteCommandHandler : ICommandHandler<NoteCommand>
    {
        public Task<Result<Unit>> HandleAsync(NoteCommand request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(Unit.Value));
    }

    private sealed class FailCommandHandler : ICommandHandler<FailCommand>
    {
        public Task<Result<Unit>> HandleAsync(FailCommand request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<Unit>(Error.Validation("It fails.")));
    }

    private sealed class BoomCommandHandler : ICommandHandler<BoomCommand>
    {
        public Task<Result<Unit>> HandleAsync(BoomCommand request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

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

    [TestCase(new[] { "-p" }, "-p")]
    [TestCase(new[] { "-p", "--script" }, "--script")]
    [TestCase(new[] { "-p", "--script", "missing.cmdr" }, "missing.cmdr")]
    [TestCase(new[] { "-p", "X()", "-r", "Y()" }, "-r")]
    [TestCase(new[] { "--script", "f.cmdr" }, "--script")]
    [TestCase(new[] { "-p", "Setup()", "--script", "f.cmdr" }, "--script")]
    [TestCase(new[] { "-p", "--script", ExistingScript, "--script", "b.cmdr" }, "--script")]
    [TestCase(new[] { "--continue" }, "--continue")]
    [TestCase(new[] { "-r", "X()" }, "CommandeerAttach.TryRunClientAsync(args)")]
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
}
