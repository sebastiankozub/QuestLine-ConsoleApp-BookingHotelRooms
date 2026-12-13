using Microsoft.Extensions.DependencyInjection;
using QuickConsole;
using QuickConsole.Abstractions;
using QuickConsole.Core;
using QuickConsole.Cqrs;

namespace UserInterfaceTest;

/// <summary>The session on its own: lines in, outcomes out, no console.</summary>
public class CommandSessionTests
{
    // private: QuickConsoleAppTests scans this assembly as an app (docs/lessons.md)
    private sealed record NoteCommand(string Text) : ICommand<string>;

    private sealed record FailQuery : IQuery<int>;

    private sealed record BoomCommand : ICommand;

    private sealed record WaitQuery : IQuery<Unit>;

    private sealed record CancelledQuery : IQuery<Unit>;

    private sealed record PositiveQuery : IQuery<int>
    {
        public PositiveQuery(int value)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            Value = value;
        }

        public int Value { get; }
    }

    private sealed class Recorder
    {
        public List<object> Handled { get; } = [];
        public CancellationToken Token { get; set; }
    }

    private sealed class NoteHandler(Recorder recorder) : ICommandHandler<NoteCommand, string>
    {
        public Task<Result<string>> HandleAsync(NoteCommand request, CancellationToken cancellationToken)
        {
            recorder.Handled.Add(request);
            return Task.FromResult(Result.Success("noted " + request.Text));
        }
    }

    private sealed class FailHandler : IQueryHandler<FailQuery, int>
    {
        public Task<Result<int>> HandleAsync(FailQuery request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<int>(Error.NotFound("nothing here")));
    }

    private sealed class BoomHandler : ICommandHandler<BoomCommand>
    {
        public Task<Result<Unit>> HandleAsync(BoomCommand request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class WaitHandler(Recorder recorder) : IQueryHandler<WaitQuery, Unit>
    {
        public Task<Result<Unit>> HandleAsync(WaitQuery request, CancellationToken cancellationToken)
        {
            recorder.Token = cancellationToken;
            return Task.FromResult(Result.Success(Unit.Value));
        }
    }

    private sealed class CancelledHandler : IQueryHandler<CancelledQuery, Unit>
    {
        public Task<Result<Unit>> HandleAsync(CancelledQuery request, CancellationToken cancellationToken) =>
            throw new OperationCanceledException();
    }

    private sealed class PositiveHandler(Recorder recorder) : IQueryHandler<PositiveQuery, int>
    {
        public Task<Result<int>> HandleAsync(PositiveQuery request, CancellationToken cancellationToken)
        {
            recorder.Handled.Add(request);
            return Task.FromResult(Result.Success(request.Value));
        }
    }

    private Recorder _recorder = null!;
    private ServiceProvider _services = null!;
    private CommandSession _session = null!;

    [SetUp]
    public void SetUp()
    {
        _recorder = new Recorder();
        _services = new ServiceCollection()
            .AddSingleton(_recorder)
            .AddSingleton<IDispatcher, Dispatcher>()
            .AddTransient<IRequestHandler<NoteCommand, string>, NoteHandler>()
            .AddTransient<IRequestHandler<FailQuery, int>, FailHandler>()
            .AddTransient<IRequestHandler<BoomCommand, Unit>, BoomHandler>()
            .AddTransient<IRequestHandler<WaitQuery, Unit>, WaitHandler>()
            .AddTransient<IRequestHandler<PositiveQuery, int>, PositiveHandler>()
            .AddTransient<IRequestHandler<CancelledQuery, Unit>, CancelledHandler>()
            .BuildServiceProvider();

        var commands = new ConsoleCommands(
            [typeof(NoteCommand), typeof(FailQuery), typeof(BoomCommand), typeof(WaitQuery), typeof(PositiveQuery), typeof(CancelledQuery),
             typeof(HelpCommand), typeof(ExitCommand)],
            new Dictionary<string, string> { ["Help"] = "h" });

        _session = new CommandSession(commands, _services.GetRequiredService<IDispatcher>());
    }

    [TearDown]
    public void TearDown() => _services.Dispose();

    [Test]
    public async Task BlankLine_IsBlank()
    {
        var outcome = await _session.ExecuteAsync("   ");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Blank));
            Assert.That(outcome.Request, Is.Null);
            Assert.That(outcome.Result.IsSuccess, Is.True);
            Assert.That(_session.IsClosed, Is.False);
        });
    }

    [Test]
    public async Task Command_IsSentAndItsResultReturned()
    {
        var outcome = await _session.ExecuteAsync("Note(x)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Line, Is.EqualTo("Note(x)"));
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Request, Is.EqualTo(new NoteCommand("x")));
            Assert.That(outcome.Result.Value, Is.EqualTo("noted x"));
        });
    }

    [Test]
    public async Task HandlerFailure_IsAFailedResult()
    {
        var outcome = await _session.ExecuteAsync("Fail()");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.NotFoundCode));
        });
    }

    [Test]
    public async Task HandlerThatThrows_IsUnexpected_AndSessionGoesOn()
    {
        var outcome = await _session.ExecuteAsync("Boom()");
        var next = await _session.ExecuteAsync("Note(y)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Request, Is.EqualTo(new BoomCommand()));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(outcome.Result.Error.Message, Does.Contain("boom"));
            Assert.That(_session.IsClosed, Is.False);
            Assert.That(next.Result.Value, Is.EqualTo("noted y"));
        });
    }

    [Test]
    public async Task UnknownCommand_IsAParseError()
    {
        var outcome = await _session.ExecuteAsync("Nope()");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.ParseError));
            Assert.That(outcome.Request, Is.Null);
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(ConsoleCommands.UnknownCommandCode));
        });
    }

    [Test]
    public async Task MalformedLine_IsAParseError()
    {
        var outcome = await _session.ExecuteAsync("Note x");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.ParseError));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(ConsoleCommands.InvalidFormatCode));
        });
    }

    [Test]
    public async Task RejectedArgument_IsAParseError_WithValidationCode()
    {
        var outcome = await _session.ExecuteAsync("Positive(0)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.ParseError));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.ValidationCode));
            Assert.That(_recorder.Handled, Is.Empty);
        });
    }

    [TestCase("Help()")]
    [TestCase("help()")]
    [TestCase("h()")]
    public async Task Help_IsAnswered_NotDispatched(string line)
    {
        var outcome = await _session.ExecuteAsync(line);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Help));
            Assert.That(outcome.Request, Is.InstanceOf<HelpCommand>());
            Assert.That(outcome.Result.IsSuccess, Is.True);
            Assert.That(_session.IsClosed, Is.False);
        });
    }

    [Test]
    public void Commands_ListAppCommandsThenBuiltIns()
    {
        Assert.That(_session.Commands.Select(c => c.Name),
            Is.EqualTo(new[] { "Boom", "Cancelled", "Fail", "Note", "Positive", "Wait", "Help", "Exit" }));
    }

    [Test]
    public async Task Exit_ClosesTheSession()
    {
        var outcome = await _session.ExecuteAsync("Exit()");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Exit));
            Assert.That(outcome.Result.IsSuccess, Is.True);
            Assert.That(_session.IsClosed, Is.True);
        });
    }

    [Test]
    public async Task ClosedSession_RefusesLines()
    {
        await _session.ExecuteAsync("Exit()");

        Assert.ThrowsAsync<InvalidOperationException>(() => _session.ExecuteAsync("Note(x)"));
        Assert.That(_recorder.Handled, Is.Empty);
    }

    [Test]
    public async Task Token_ReachesTheHandler()
    {
        using var source = new CancellationTokenSource();

        await _session.ExecuteAsync("Wait()", source.Token);

        Assert.That(_recorder.Token, Is.EqualTo(source.Token));
    }

    [Test]
    public void CancelledCommand_IsNotReportedAsUnexpected()
    {
        // the dispatcher lets cancellation through; the session must not turn it into an error
        Assert.ThrowsAsync<OperationCanceledException>(() => _session.ExecuteAsync("Cancelled()"));
        Assert.That(_session.IsClosed, Is.False);
    }
}
