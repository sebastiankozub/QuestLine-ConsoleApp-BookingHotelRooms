using Microsoft.Extensions.DependencyInjection;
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
        var app = CommandeerApp.CreateBuilder([]);
        app.Input = new StringReader(string.Join(Environment.NewLine, lines));
        app.Console.Output = _console;
        app.AddOutput(_sink);

        foreach (var orphan in Orphans.Except(withoutHandler))
            RegisterHandlerFactory(app.Services, orphan);

        configure?.Invoke(app);

        await app.RunAsync(typeof(CommandeerAppTests).Assembly);

        return _sink;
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
    public void NoOutputAttached_StopsRunAsync()
    {
        var startupRan = false;
        var app = CommandeerApp.CreateBuilder([]);
        app.Input = new StringReader("Note(x)");
        app.OnStart(_ =>
        {
            startupRan = true;
            return Task.CompletedTask;
        });

        foreach (var orphan in Orphans)
            RegisterHandlerFactory(app.Services, orphan);

        var failure = Assert.ThrowsAsync<InvalidOperationException>(() => app.RunAsync(typeof(CommandeerAppTests).Assembly));

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Message, Does.Contain("AddTextOutput"));
            Assert.That(startupRan, Is.False);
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
}
