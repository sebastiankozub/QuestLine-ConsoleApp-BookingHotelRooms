using Microsoft.Extensions.DependencyInjection;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Core;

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

    private sealed class RecordingShell : IConsoleShell
    {
        public List<string> Calls { get; } = [];
        public List<object> Requests { get; } = [];
        public List<Result<object>> Results { get; } = [];
        public List<string> ErrorMessages { get; } = [];
        public bool ThrowOnShowResult { get; set; }
        public bool ThrowOnShowExit { get; set; }
        public int Prompts { get; private set; }

        public void ShowPrompt() => Prompts++;

        public void ShowResult(string line, object request, Result<object> result)
        {
            if (ThrowOnShowResult)
                throw new InvalidOperationException("wrapper", new FormatException("broken shell"));

            Requests.Add(request);
            Results.Add(result);
        }

        public void ShowError(string line, Error error)
        {
            Calls.Add($"error {error.Code}");
            ErrorMessages.Add(error.Message);
        }

        public void ShowHelp(string line, IReadOnlyList<CommandInfo> commands) =>
            Calls.Add("help " + string.Join(",", commands.Select(c => c.Name)));

        public void ShowExit(string line)
        {
            if (ThrowOnShowExit)
                throw new IOException("output closed");

            Calls.Add($"exit [{line}]");
        }
    }

    // a session that answers each line from a script, for host behaviour the real session never shows
    private sealed class ScriptedSession(Func<string, SessionOutcome> answer) : ICommandSession
    {
        public IReadOnlyList<CommandInfo> Commands { get; } = [];
        public bool IsClosed { get; private set; }

        public Task<SessionOutcome> ExecuteAsync(string line, CancellationToken cancellationToken = default)
        {
            var outcome = answer(line);
            IsClosed = outcome.Kind == OutcomeKind.Exit;
            return Task.FromResult(outcome);
        }
    }

    private static SessionOutcome Exited(string line) =>
        new(line, OutcomeKind.Exit, null, Result.Success<object>(Unit.Value));

    private Task Host(ScriptedSession session, params string[] lines) =>
        new ConsoleHost(new StringReader(string.Join(Environment.NewLine, lines)), session, _shell).RunAsync();

    private RecordingShell _shell = null!;

    private async Task<RecordingShell> Run(string[] lines, Action<CommandeerApp>? configure = null, params Type[] withoutHandler)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.Input = new StringReader(string.Join(Environment.NewLine, lines));
        app.Services.AddSingleton(_shell);

        foreach (var orphan in Orphans.Except(withoutHandler))
            RegisterHandlerFactory(app.Services, orphan);

        configure?.Invoke(app);

        await app.RunAsync<RecordingShell>(typeof(CommandeerAppTests).Assembly);

        return _shell;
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
    public void SetUp() => _shell = new RecordingShell();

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
            Assert.That(_shell.Calls, Is.Empty);
            Assert.That(_shell.Requests, Is.Empty);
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
        var shell = await Run(["Exit()"]);

        Assert.That(shell.Calls, Is.EqualTo(new[] { "exit [Exit()]" }));
    }

    [Test]
    public async Task TypedRequests_AreShownByTheShell_UntilExit()
    {
        var shell = await Run(["Note(x)", "Exit()", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(shell.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(shell.Results.Select(r => r.Value), Is.EqualTo(new object[] { Unit.Value }));
            Assert.That(shell.Calls, Is.EqualTo(new[] { "exit [Exit()]" }));
        });
    }

    [Test]
    public async Task EndOfInput_Leaves()
    {
        var shell = await Run([]);

        Assert.That(shell.Calls, Is.EqualTo(new[] { "exit []" }));
    }

    [Test]
    public async Task BlankLines_ShowThePromptAgain()
    {
        var shell = await Run(["", "   ", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(shell.Requests, Is.EqualTo(new object[] { new NoteCommand("x") }));
            Assert.That(shell.Prompts, Is.EqualTo(4));
            Assert.That(shell.Calls, Is.EqualTo(new[] { "exit []" }));
        });
    }

    [Test]
    public async Task LineThatIsNoCommand_IsShownAsError()
    {
        var shell = await Run(["Nope()"]);

        Assert.That(shell.Calls, Does.Contain($"error {ConsoleCommands.UnknownCommandCode}"));
    }

    [Test]
    public async Task ShellThatThrows_DoesNotEndTheSession()
    {
        _shell.ThrowOnShowResult = true;

        var shell = await Run(["Note(x)", "Exit()"]);

        Assert.Multiple(() =>
        {
            Assert.That(shell.Calls, Is.EqualTo(new[] { $"error {Error.UnexpectedCode}", "exit [Exit()]" }));
            Assert.That(shell.ErrorMessages, Is.EqualTo(new[] { "wrapper" }));    // the outer message, as the dispatcher reports
        });
    }

    [Test]
    public async Task SessionThatThrows_DoesNotEndTheHost()
    {
        await Host(new ScriptedSession(line => line == "Exit()"
            ? Exited(line)
            : throw new OperationCanceledException("Stopped by the user.", new TimeoutException("inner"))), "Slow()", "Exit()");

        Assert.Multiple(() =>
        {
            Assert.That(_shell.Calls, Is.EqualTo(new[] { $"error {Error.UnexpectedCode}", "exit [Exit()]" }));
            Assert.That(_shell.ErrorMessages, Is.EqualTo(new[] { "Stopped by the user." }));
        });
    }

    [Test]
    public async Task UnknownOutcomeKind_IsShownAsError()
    {
        await Host(new ScriptedSession(line => line == "Exit()"
            ? Exited(line)
            : new SessionOutcome(line, (OutcomeKind)99, null, Result.Success<object>(Unit.Value))), "Odd()", "Exit()");

        Assert.That(_shell.Calls, Is.EqualTo(new[] { $"error {Error.UnexpectedCode}", "exit [Exit()]" }));
    }

    [Test]
    public async Task ShowExitThatThrows_ReportsTheError_AndStillLeaves()
    {
        // Exit() succeeded and closed the session; the shell's failure to say so is reported, nothing more is read
        _shell.ThrowOnShowExit = true;

        var shell = await Run(["Exit()", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(shell.Calls, Is.EqualTo(new[] { $"error {Error.UnexpectedCode}" }));
            Assert.That(shell.ErrorMessages, Is.EqualTo(new[] { "output closed" }));
            Assert.That(shell.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task Help_ListsBuiltInsLast_AndTheyCanBeAliased()
    {
        var shell = await Run(["h()"], app => app.Aliases["Help"] = "h");

        Assert.That(shell.Calls[0], Does.StartWith("help ").And.Contain("Note").And.EndWith(",Help,Exit"));
    }

    [Test]
    public async Task StructCommand_IsHandedToTheShell()
    {
        var shell = await Run(["Stamp(x)"]);

        Assert.That(shell.Requests, Is.EqualTo(new object[] { new StampCommand("x") }));
    }

    [Test]
    public async Task BuiltIns_MatchIgnoringCase()
    {
        var shell = await Run(["help()", "exit()", "Note(x)"]);

        Assert.Multiple(() =>
        {
            Assert.That(shell.Calls, Has.Count.EqualTo(2));
            Assert.That(shell.Calls[0], Does.StartWith("help "));
            Assert.That(shell.Calls[1], Is.EqualTo("exit [exit()]"));
            Assert.That(shell.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task StartupWork_RunsBeforeTheFirstLine()
    {
        var order = new List<string>();

        await Run(["Note(x)"], app => app.OnStart(_ =>
        {
            order.Add($"start, shell calls so far: {_shell.Requests.Count}");
            return Task.CompletedTask;
        }));

        Assert.That(order, Is.EqualTo(new[] { "start, shell calls so far: 0" }));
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
