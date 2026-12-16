using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Commandeer.App;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

public class CommandeerAppTests
{
    public record NoteCommand(string Text) : ICommand;

    private sealed class NoteCommandHandler : ICommandHandler<NoteCommand>
    {
        public Task<Result<Unit>> HandleAsync(NoteCommand request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(Unit.Value));
    }

    public readonly record struct StampCommand(string Text) : ICommand;

    private sealed class StampCommandHandler : ICommandHandler<StampCommand>
    {
        public Task<Result<Unit>> HandleAsync(StampCommand request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(Unit.Value));
    }

    // Commands with no handler class. Run registers a handler for each unless a test leaves it out.
    public record OrphanCommand : ICommand;

    public record OrphanReplyCommand : ICommand<int>;

    public record OrphanLookupQuery : IQuery<string>;

    public record OrphanListQuery : IQuery<Dictionary<string, int[]>>;

    public record struct OrphanStructCommand : ICommand;

    // a value JSON cannot write: it points to itself
    public sealed class Loop
    {
        public Loop Next => this;
    }

    public record LoopQuery : IQuery<Loop>;

    private sealed class LoopQueryHandler : IQueryHandler<LoopQuery, Loop>
    {
        public Task<Result<Loop>> HandleAsync(LoopQuery request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new Loop()));
    }

    private static readonly Type[] Orphans =
        [typeof(OrphanCommand), typeof(OrphanReplyCommand), typeof(OrphanLookupQuery), typeof(OrphanListQuery), typeof(OrphanStructCommand)];

    // what the app's outputs get: each outcome, and a short description of the ones a shell used to "show"
    private sealed class RecordingSink : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];
        public List<string> Calls { get; } = [];
        public List<object> Requests { get; } = [];
        public List<Result<object>> Results { get; } = [];

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);

            switch (outcome.Kind)
            {
                case OutcomeKind.Result:
                    Requests.Add(outcome.Request!);
                    Results.Add(outcome.Result);
                    break;
                case OutcomeKind.ParseError:
                    Calls.Add($"error {outcome.Result.Error.Code}");
                    break;
                case OutcomeKind.Help:
                    Calls.Add("help " + string.Join(",", ((IReadOnlyList<CommandInfo>)outcome.Result.Value).Select(c => c.Name)));
                    break;
                case OutcomeKind.Exit:
                    Calls.Add($"exit [{outcome.Line}]");
                    break;
            }

            return ValueTask.CompletedTask;
        }
    }

    // text for each outcome: its line and kind
    private sealed class LineFormatter : IOutputFormatter
    {
        public string Format(SessionOutcome outcome) => $"{outcome.Kind} [{outcome.Line}]";
    }

    private RecordingSink _sink = null!;
    private StringWriter _console = null!;

    private async Task<RecordingSink> Run(string[] lines, Action<CommandeerApp>? configure = null, params Type[] withoutHandler)
    {
        var app = CreateApp(lines, withoutHandler);
        app.AddOutput(_sink);
        configure?.Invoke(app);

        await app.RunAsync(typeof(CommandeerAppTests).Assembly);

        return _sink;
    }

    // an app on the test console with every orphan's handler, and no output attached yet
    private CommandeerApp CreateApp(string[] lines, params Type[] withoutHandler)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.Input = new StringReader(string.Join(Environment.NewLine, lines));
        app.Console.Output = _console;

        RegisterOrphanHandlers(app.Services, withoutHandler);

        return app;
    }

    // this assembly is scanned as an app: every orphan command needs a handler, but the ones a test leaves out
    internal static void RegisterOrphanHandlers(IServiceCollection services, params Type[] withoutHandler)
    {
        foreach (var orphan in Orphans.Except(withoutHandler))
            RegisterHandlerFactory(services, orphan);
    }

    // the app registers the handler itself, as a factory: there is no handler class to scan
    private static void RegisterHandlerFactory(IServiceCollection services, Type request)
    {
        var response = request.GetInterfaces()
            .Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))
            .GetGenericArguments()[0];

        services.AddTransient(
            typeof(IRequestHandler<,>).MakeGenericType(request, response),
            _ => throw new NotSupportedException("never sent in these tests"));
    }

    [SetUp]
    public void SetUp()
    {
        _sink = new RecordingSink();
        _console = new StringWriter();
    }

    [TearDown]
    public void TearDown() => _console.Dispose();

    [Test]
    public void RequestWithoutHandler_StopsRunAsync()
    {
        var failure = Assert.ThrowsAsync<InvalidOperationException>(() => Run(["Exit()"], withoutHandler: typeof(OrphanCommand)));

        Assert.That(failure!.Message,
            Is.EqualTo("Command 'Orphan' has no handler: add a class implementing ICommandHandler<OrphanCommand>."));
    }

    [Test]
    public void RequestWithoutHandler_FailsBeforeStartupWork()
    {
        var startupRan = false;

        Assert.ThrowsAsync<InvalidOperationException>(() => Run(["Note(x)", "Exit()"],
            app => app.OnStart(_ =>
            {
                startupRan = true;
                return Task.CompletedTask;
            }),
            typeof(OrphanCommand)));

        Assert.Multiple(() =>
        {
            Assert.That(startupRan, Is.False);
            Assert.That(_sink.Outcomes, Is.Empty);
            Assert.That(_sink.Requests, Is.Empty);
        });
    }

    [TestCase(typeof(OrphanReplyCommand), "Command 'OrphanReply' has no handler: add a class implementing ICommandHandler<OrphanReplyCommand, Int32>.")]
    [TestCase(typeof(OrphanLookupQuery), "Command 'OrphanLookup' has no handler: add a class implementing IQueryHandler<OrphanLookupQuery, String>.")]
    [TestCase(typeof(OrphanStructCommand), "Command 'OrphanStruct' has no handler: add a class implementing ICommandHandler<OrphanStructCommand>.")]
    [TestCase(typeof(OrphanListQuery), "Command 'OrphanList' has no handler: add a class implementing IQueryHandler<OrphanListQuery, Dictionary<String, Int32[]>>.")]
    public void MissingHandler_MessageNamesTheHandlerToWrite(Type request, string message)
    {
        var failure = Assert.ThrowsAsync<InvalidOperationException>(() => Run(["Exit()"], withoutHandler: request));

        Assert.That(failure!.Message, Is.EqualTo(message));
    }

    [Test]
    public void RequestsWithoutHandlers_AreAllNamed()
    {
        var failure = Assert.ThrowsAsync<InvalidOperationException>(
            () => Run(["Exit()"], withoutHandler: [typeof(OrphanLookupQuery), typeof(OrphanCommand)]));

        Assert.That(failure!.Message.Split(Environment.NewLine), Is.EqualTo(new[]
        {
            "Command 'Orphan' has no handler: add a class implementing ICommandHandler<OrphanCommand>.",
            "Command 'OrphanLookup' has no handler: add a class implementing IQueryHandler<OrphanLookupQuery, String>.",
        }));
    }

    [Test]
    public async Task HandlerRegisteredByTheApp_Counts()
    {
        // Run registers the orphans' handlers as factories, the way an app can do it itself
        var sink = await Run(["Exit()"]);

        Assert.That(sink.Calls, Is.EqualTo(new[] { "exit [Exit()]" }));
    }

    [Test]
    public async Task TypedRequests_ReachTheOutputs_UntilExit()
    {
        var sink = await Run(["Note(x)", "Exit()", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(sink.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(sink.Results.Select(r => r.Value), Is.EqualTo(new object[] { Unit.Value }));
            Assert.That(sink.Calls, Is.EqualTo(new[] { "exit [Exit()]" }));
        });
    }

    [Test]
    public async Task EndOfInput_Leaves()
    {
        var sink = await Run([]);

        Assert.That(sink.Calls, Is.EqualTo(new[] { "exit []" }));
    }

    [Test]
    public async Task BlankLines_ShowThePromptAgain()
    {
        var sink = await Run(["", "   ", "Note(x)"], app => app.Console.Prompt = "> ");

        Assert.Multiple(() =>
        {
            Assert.That(sink.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(_console.ToString(), Is.EqualTo("> > > > "));
            Assert.That(sink.Calls, Is.EqualTo(new[] { "exit []" }));
        });
    }

    [Test]
    public async Task LineThatIsNoCommand_IsShownAsError()
    {
        var sink = await Run(["Nope()"]);

        Assert.That(sink.Calls, Does.Contain($"error {ConsoleCommands.UnknownCommandCode}"));
    }

    [Test]
    public async Task NoOutputAttached_WritesJsonToTheConsole()
    {
        var app = CreateApp(["Note(x)"]);

        await app.RunAsync(typeof(CommandeerAppTests).Assembly);

        Assert.That(_console.ToString().Split(Environment.NewLine), Is.EqualTo(new[]
        {
            """{"line":"Note(x)","kind":"result","request":{"text":"x"},"value":null}""",
            """{"line":"","kind":"exit","request":null,"value":null}""",
            "",
        }));
    }

    [Test]
    public async Task JsonOutput_NextToTextOutput()
    {
        var json = new StringWriter();
        var text = new StringWriter();
        var app = CreateApp(["Note(x)", "Nope()"]);
        app.AddJsonOutput(json).AddTextOutput(text, new LineFormatter());
        app.Console.Prompt = "> ";

        await app.RunAsync(typeof(CommandeerAppTests).Assembly);

        Assert.Multiple(() =>
        {
            var lines = json.ToString().Split(Environment.NewLine);
            Assert.That(lines, Has.Length.EqualTo(4));
            Assert.That(lines[0], Does.StartWith("""{"line":"Note(x)","kind":"result","""));
            Assert.That(lines[1], Does.StartWith("""{"line":"Nope()","kind":"parseError","""));
            Assert.That(lines[2], Does.StartWith("""{"line":"","kind":"exit","""));
            Assert.That(text.ToString(), Is.EqualTo(string.Join(Environment.NewLine,
                "Result [Note(x)]", "ParseError [Nope()]", "Exit []", "")));
            Assert.That(_console.ToString(), Is.EqualTo("> > > "));
        });
    }

    [Test]
    [NonParallelizable]
    public async Task ConsoleSetOut_AfterCreateBuilder_GetsThePrompt()
    {
        var original = System.Console.Out;
        var console = new StringWriter();
        var explicitOutput = new StringWriter();

        try
        {
            var app = CommandeerApp.CreateBuilder([]);
            var other = CommandeerApp.CreateBuilder([]);
            System.Console.SetOut(console);

            foreach (var a in new[] { app, other })
            {
                a.Input = new StringReader("");
                a.Console.Prompt = "> ";
                a.AddOutput(new RecordingSink());
                foreach (var orphan in Orphans)
                    RegisterHandlerFactory(a.Services, orphan);
            }

            other.Console.Output = explicitOutput;

            await app.RunAsync(typeof(CommandeerAppTests).Assembly);
            await other.RunAsync(typeof(CommandeerAppTests).Assembly);
        }
        finally
        {
            System.Console.SetOut(original);
        }

        Assert.Multiple(() =>
        {
            Assert.That(console.ToString(), Is.EqualTo("> "));
            Assert.That(explicitOutput.ToString(), Is.EqualTo("> "));
        });
    }

    [Test]
    public void AddJsonOutput_NullWriter_Throws()
    {
        var app = CommandeerApp.CreateBuilder([]);

        Assert.Throws<ArgumentNullException>(() => app.AddJsonOutput(null!));
    }

    [Test]
    public async Task UnserializableValue_GivesUnexpectedJson()
    {
        var json = new StringWriter();

        var sink = await Run(["Loop()", "Note(x)"], app => app.AddJsonOutput(json));

        var lines = json.ToString().Split(Environment.NewLine);
        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Does.StartWith(
                """{"line":"Loop()","kind":"result","request":null,"error":{"code":"Unexpected","message":"""));
            Assert.That(lines[1], Does.StartWith("""{"line":"Note(x)","kind":"result","""));
            Assert.That(sink.Results[0].Value, Is.TypeOf<Loop>());
            Assert.That(sink.Requests, Is.EqualTo(new object[] { new LoopQuery(), new NoteCommand("x") }));
        });
    }

    [Test]
    public async Task Outputs_SeeEveryLine_UntilEndOfInput()
    {
        var text = new StringWriter();

        var sink = await Run(["Note(x)", "   "], app =>
        {
            app.AddTextOutput(text, new LineFormatter());
            app.Console.Prompt = "> ";
        });

        Assert.Multiple(() =>
        {
            Assert.That(sink.Outcomes.Select(o => (o.Line, o.Kind)),
                Is.EqualTo(new[] { ("Note(x)", OutcomeKind.Result), ("", OutcomeKind.Exit) }));
            Assert.That(text.ToString(), Is.EqualTo(
                "Result [Note(x)]" + Environment.NewLine + "Exit []" + Environment.NewLine));
            Assert.That(_console.ToString(), Is.EqualTo("> > > "));
        });
    }

    [Test]
    public async Task Exit_GivesOneExitOutcome()
    {
        var sink = await Run(["Exit()", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(sink.Outcomes.Select(o => (o.Line, o.Kind)), Is.EqualTo(new[] { ("Exit()", OutcomeKind.Exit) }));
            Assert.That(sink.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Help_ListsBuiltInsLast_AndTheyCanBeAliased()
    {
        var sink = await Run(["h()"], app => app.Aliases["Help"] = "h");

        Assert.That(sink.Calls[0], Does.StartWith("help ").And.Contain("Note").And.EndWith(",Help,Exit"));
    }

    [Test]
    public async Task StructCommand_IsHandedToTheOutputs()
    {
        var sink = await Run(["Stamp(x)"]);

        Assert.That(sink.Requests, Is.EqualTo(new object[] { new StampCommand("x") }));
    }

    [Test]
    public async Task BuiltIns_MatchIgnoringCase()
    {
        var sink = await Run(["help()", "exit()", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(sink.Calls, Has.Count.EqualTo(2));
            Assert.That(sink.Calls[0], Does.StartWith("help "));
            Assert.That(sink.Calls[1], Is.EqualTo("exit [exit()]"));
            Assert.That(sink.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task StartupWork_RunsBeforeTheFirstLine()
    {
        var order = new List<string>();

        await Run(["Note(x)"], app => app.OnStart(_ =>
        {
            order.Add($"start, outcomes so far: {_sink.Requests.Count}");
            return Task.CompletedTask;
        }));

        Assert.That(order, Is.EqualTo(new[] { "start, outcomes so far: 0" }));
    }

    [Test]
    public void RequiredArgument_ReadsTheCommandLine()
    {
        var app = CommandeerApp.CreateBuilder(["--hotels", "h.json"]);

        Assert.Multiple(() =>
        {
            Assert.That(app.RequiredArgument("hotels"), Is.EqualTo("h.json"));
            var missing = Assert.Throws<ArgumentException>(() => app.RequiredArgument("bookings"));
            Assert.That(missing!.Message, Does.Contain("--bookings"));
        });
    }

    [Test]
    public void RequiredArgument_SkipsCommandeerSwitches()
    {
        var app = CommandeerApp.CreateBuilder(["--hotels", "h", "-p", "--script", "f", "--continue", "--output", "json", "--bookings", "b"]);

        Assert.Multiple(() =>
        {
            Assert.That(app.RequiredArgument("bookings"), Is.EqualTo("b"));
            Assert.That(app.RequiredArgument("hotels"), Is.EqualTo("h"));
        });
    }

    /// <summary>The startup arguments of an app that reads orders; private, so the scan never sees it.</summary>
    /// <param name="Orders">The orders file.</param>
    private sealed record OrdersArgs(string Orders);

    [Test]
    public void Arguments_BindTheStartupRecord()
    {
        string[] args = ["--orders", "o.json", "-p", "Note(a)"];
        var app = CommandeerApp.CreateBuilder(args);

        Assert.Multiple(() =>
        {
            Assert.That(app.Arguments<OrdersArgs>(), Is.EqualTo(new OrdersArgs("o.json")));
            Assert.That(app.CommandLine, Is.EqualTo(args));
        });
    }

    [Test]
    public void Builder_is_an_AppBuilder()
    {
        var app = CommandeerApp.CreateBuilder([]);

        CommandeerApp chained = app.OnStart(_ => Task.CompletedTask);

        Assert.Multiple(() =>
        {
            Assert.That(app, Is.InstanceOf<AppBuilder>());
            Assert.That(chained, Is.SameAs(app));
        });
    }

    [Test]
    public async Task RunMode_IsRegisteredForTheHost()
    {
        var modes = new List<RunMode>();

        await Run([], app => app.OnStart(services =>
        {
            modes.Add(services.GetRequiredService<RunMode>());
            return Task.CompletedTask;
        }));

        var embedded = CreateApp([]);
        embedded.OnStart(services =>
        {
            modes.Add(services.GetRequiredService<RunMode>());
            return Task.CompletedTask;
        });
        await using var session = await embedded.BuildSessionAsync(typeof(CommandeerAppTests).Assembly);

        Assert.That(modes, Is.EqualTo(new[] { RunMode.Prompt, RunMode.Embedded }));
    }

    // a service the app's provider owns: disposed with it
    private sealed class Store : IAsyncDisposable
    {
        public bool Disposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    [Test]
    public async Task BuildSessionAsync_RunsOnStart_WritesNoConsole()
    {
        var app = CreateApp([]);
        app.Console.Prompt = "> ";
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        await using var session = await app.BuildSessionAsync(typeof(CommandeerAppTests).Assembly);
        var startedBeforeReturn = started;
        var outcome = await session.ExecuteAsync("Note(x)");

        Assert.Multiple(() =>
        {
            Assert.That(startedBeforeReturn, Is.True);
            Assert.That(outcome.Request, Is.EqualTo(new NoteCommand("x")));
            Assert.That(outcome.Result.IsSuccess, Is.True);
            Assert.That(_console.ToString(), Is.Empty, "no prompt and no JSON default");
        });
    }

    [Test]
    public async Task DisposingABuiltSession_DisposesItsServices()
    {
        var app = CreateApp([]);
        app.AddOutput(_sink);
        app.Services.AddSingleton<Store>();
        Store? store = null;
        app.OnStart(services => { store = services.GetRequiredService<Store>(); return Task.CompletedTask; });

        var session = await app.BuildSessionAsync(typeof(CommandeerAppTests).Assembly);
        await session.DisposeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(store!.Disposed, Is.True);
            Assert.That(session.IsClosed, Is.True);
            Assert.That(_sink.Outcomes, Is.Empty, "no exit outcome on dispose");
        });
    }

    [Test]
    public async Task BuildingTwice_Throws_NamingTheCause()
    {
        var app = CreateApp([]);
        await using var session = await app.BuildSessionAsync(typeof(CommandeerAppTests).Assembly);

        var again = Assert.ThrowsAsync<InvalidOperationException>(() => app.BuildSessionAsync(typeof(CommandeerAppTests).Assembly));
        var run = Assert.ThrowsAsync<InvalidOperationException>(() => app.RunAsync(typeof(CommandeerAppTests).Assembly));

        Assert.Multiple(() =>
        {
            Assert.That(again!.Message, Does.Contain("already built"));
            Assert.That(run!.Message, Does.Contain("already built"));
        });
    }

    /// <summary>Options bound from the section <c>UserInterface</c>; private, so the scan never sees them.</summary>
    private sealed class WidthOptions
    {
        /// <summary>A number with a default, to see the bound value.</summary>
        public int Width { get; set; } = 40;
    }

    /// <summary>
    /// Asks for the width a handler reads from its options. Public on purpose, as the lesson "Test assemblies are
    /// scanned as apps" allows for a request a test sends as a command:
    /// <c>Handler_gets_options_bound_with_Options</c> sends it as <c>Width()</c>, and the scan makes commands only of
    /// exported types (<c>GetExportedTypes</c>). Its handler,
    /// <see cref="WidthQueryHandler"/>, is in the same assembly, so every other scan of this assembly finds it too and
    /// no test needs an orphan handler for it.
    /// </summary>
    public record WidthQuery : IQuery<int>;

    /// <summary>Answers <see cref="WidthQuery"/> from the <see cref="WidthOptions"/> it takes.</summary>
    /// <param name="options">The options bound with <c>Options&lt;WidthOptions&gt;</c>.</param>
    private sealed class WidthQueryHandler(IOptions<WidthOptions> options) : IQueryHandler<WidthQuery, int>
    {
        /// <inheritdoc />
        public Task<Result<int>> HandleAsync(WidthQuery request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(options.Value.Width));
    }

    [Test]
    public async Task Handler_gets_options_bound_with_Options()
    {
        var app = CommandeerApp.CreateBuilder(["--UserInterface:Width", "80"]);
        app.Console.Output = _console;
        RegisterOrphanHandlers(app.Services);
        app.Options<WidthOptions>("UserInterface");

        await using var session = await app.BuildSessionAsync(typeof(CommandeerAppTests).Assembly);
        var outcome = await session.ExecuteAsync("Width()");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Result.IsSuccess, Is.True);
            Assert.That(outcome.Result.Value, Is.EqualTo(80));
        });
    }

    /// <summary>Options bound from the section <c>Paging</c>; private, so the scan never makes them a command.</summary>
    private sealed class PagingOptions
    {
        /// <summary>Lines per page; more than 0.</summary>
        public int PageSize { get; set; } = 20;
    }

    /// <summary>The rule for <see cref="PagingOptions"/>; the assembly scan registers it, nothing else does.</summary>
    private sealed class PagingOptionsValidator : AbstractValidator<PagingOptions>
    {
        /// <summary>Sets the rule: more than 0 lines per page.</summary>
        public PagingOptionsValidator() => RuleFor(o => o.PageSize).GreaterThan(0);
    }

    [Test]
    public void Scanned_options_validator_stops_startup()
    {
        var app = CommandeerApp.CreateBuilder(["--Paging:PageSize", "0"]);
        app.Console.Output = _console;
        RegisterOrphanHandlers(app.Services);
        app.Options<PagingOptions>("Paging");
        var started = false;
        app.OnStart(_ => { started = true; return Task.CompletedTask; });

        var failure = Assert.ThrowsAsync<StartupException>(() => app.BuildSessionAsync(typeof(CommandeerAppTests).Assembly));

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Problems, Is.EqualTo(new[] { "Paging: 'Page Size' must be greater than '0'." }));
            Assert.That(started, Is.False);
        });
    }
}
