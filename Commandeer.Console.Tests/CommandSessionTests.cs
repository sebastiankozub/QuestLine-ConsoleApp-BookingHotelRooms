using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Console.Core;
using Commandeer.Cqrs;

namespace Commandeer.Console.Tests;

/// <summary>The session on its own: lines in, outcomes out, no console.</summary>
public class CommandSessionTests
{
    // private: CommandeerAppTests scans this assembly as an app (docs/lessons.md)
    private sealed record NoteCommand(string Text) : ICommand<string>;

    private sealed record FailQuery : IQuery<int>;

    private sealed record BoomCommand : ICommand;

    private sealed record WaitQuery : IQuery<Unit>;

    private sealed record SlowQuery : IQuery<Unit>;

    // waits until the test opens the recorder's gate
    private sealed record GateQuery : IQuery<Unit>;

    // leaves the caller's context inside the handler
    private sealed record AwayQuery : IQuery<Unit>;

    // binds and runs, but one of its properties can't be read, so JSON can't write it
    private sealed record TrapCommand(string Text) : ICommand
    {
        public string Trap => throw new InvalidOperationException("nope");
    }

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
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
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

    // stops when the caller cancels; otherwise times out on its own, as an HttpClient call can
    private sealed class SlowHandler : IQueryHandler<SlowQuery, Unit>
    {
        public Task<Result<Unit>> HandleAsync(SlowQuery request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new TaskCanceledException("The request timed out.");
        }
    }

    private sealed class GateHandler(Recorder recorder) : IQueryHandler<GateQuery, Unit>
    {
        public async Task<Result<Unit>> HandleAsync(GateQuery request, CancellationToken cancellationToken)
        {
            recorder.Handled.Add(request);
            await recorder.Gate.Task;
            return Result.Success(Unit.Value);
        }
    }

    private sealed class AwayHandler : IQueryHandler<AwayQuery, Unit>
    {
        public async Task<Result<Unit>> HandleAsync(AwayQuery request, CancellationToken cancellationToken)
        {
            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            return Result.Success(Unit.Value);
        }
    }

    // the thread each call came in on; yields, as an async write does
    private sealed class ThreadSink(List<int> threads) : IOutputSink
    {
        public async ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            threads.Add(Environment.CurrentManagedThreadId);
            await Task.Delay(1, cancellationToken);
        }
    }

    // a UI thread in miniature: one thread runs everything posted to it
    private sealed class SingleThreadContext : SynchronizationContext, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly Thread _thread;

        public SingleThreadContext()
        {
            _thread = new Thread(() =>
            {
                SetSynchronizationContext(this);
                foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                    callback(state);
            }) { IsBackground = true };
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

        // runs work on the context's thread and waits for it there
        public Task RunAsync(Func<Task> work)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(async _ =>
            {
                try { await work(); done.SetResult(); }
                catch (Exception ex) { done.SetException(ex); }
            }, null);
            return done.Task;
        }

        public void Dispose() => _queue.CompleteAdding();
    }

    private sealed class ThrowingDispatcher(Exception exception) : IDispatcher
    {
        public Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            throw exception;

        public Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default) =>
            throw exception;
    }

    // the C3 dispatcher in miniature: waits on the caller's token and returns its cancellation as Error.Cancelled with
    // the request type's name, as ExceptionBehavior does; the handler can also return its own Cancelled failure
    private sealed class CancellingDispatcher(Error? own = null) : IDispatcher
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default)
        {
            Started.SetResult();
            if (own is not null)
                return Result.Failure<object>(own);

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Result.Failure<object>(Error.Cancelled($"{request.GetType().Name} was cancelled."));
            }

            return Result.Success<object>(Unit.Value);
        }
    }

    /// <summary>
    /// An <see cref="IDispatcher"/> without the exception behaviour: waits on the caller's token and lets its
    /// cancellation through.
    /// </summary>
    private sealed class LettingThroughDispatcher : IDispatcher
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default)
        {
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Result.Success<object>(Unit.Value);
        }
    }

    private sealed class TrapHandler : ICommandHandler<TrapCommand>
    {
        public Task<Result<Unit>> HandleAsync(TrapCommand request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(Unit.Value));
    }

    private sealed class PositiveHandler(Recorder recorder) : IQueryHandler<PositiveQuery, int>
    {
        public Task<Result<int>> HandleAsync(PositiveQuery request, CancellationToken cancellationToken)
        {
            recorder.Handled.Add(request);
            return Task.FromResult(Result.Success(request.Value));
        }
    }

    // every outcome it gets, by name; throws for the first `failures` calls
    private sealed class RecordingSink(string name, List<(string Sink, SessionOutcome Outcome)> log, int failures = 0) : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);
            log.Add((name, outcome));

            if (failures-- > 0)
                throw new IOException("disk full");

            return ValueTask.CompletedTask;
        }
    }

    // the caller cancels while this sink writes: it cancels the caller's source and throws, as a cancelled write does
    private sealed class CancellingSink(CancellationTokenSource caller) : IOutputSink
    {
        public List<SessionOutcome> Outcomes { get; } = [];

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add(outcome);

            if (Outcomes.Count > 1)
                return ValueTask.CompletedTask;

            caller.Cancel();
            throw new OperationCanceledException(caller.Token);
        }
    }

    private Recorder _recorder = null!;
    private ServiceProvider _services = null!;
    private CommandSession _session = null!;
    private List<(string Sink, SessionOutcome Outcome)> _log = null!;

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
            .AddTransient<IRequestHandler<SlowQuery, Unit>, SlowHandler>()
            .AddTransient<IRequestHandler<TrapCommand, Unit>, TrapHandler>()
            .AddTransient<IRequestHandler<GateQuery, Unit>, GateHandler>()
            .AddTransient<IRequestHandler<AwayQuery, Unit>, AwayHandler>()
            .BuildServiceProvider();

        _session = new CommandSession(Commands(), _services.GetRequiredService<IDispatcher>());
        _log = [];
    }

    private CommandSession WithSinks(params IOutputSink[] sinks) =>
        new(Commands(), _services.GetRequiredService<IDispatcher>(), sinks);

    // the commands above plus the ones the threading tests need
    private CommandSession Threaded(params IOutputSink[] sinks) =>
        new(new ConsoleCommands([typeof(NoteCommand), typeof(GateQuery), typeof(AwayQuery), typeof(HelpCommand), typeof(ExitCommand)]),
            _services.GetRequiredService<IDispatcher>(), sinks);

    private static ConsoleCommands Commands() => new(
        [typeof(NoteCommand), typeof(FailQuery), typeof(BoomCommand), typeof(WaitQuery), typeof(PositiveQuery), typeof(SlowQuery),
         typeof(HelpCommand), typeof(ExitCommand)],
        new Dictionary<string, string> { ["Help"] = "h" });

    [TearDown]
    public async Task TearDown()
    {
        await _session.DisposeAsync();
        await _services.DisposeAsync();
    }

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

    [TestCase("Fail()")]
    [TestCase("Note(a)")]
    public async Task SameLineTwice_GivesEqualOutcomes(string line)
    {
        var first = await _session.ExecuteAsync(line);
        var second = await _session.ExecuteAsync(line);

        Assert.That(second, Is.EqualTo(first));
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
            Is.EqualTo(new[] { "Boom", "Fail", "Note", "Positive", "Slow", "Wait", "Help", "Exit" }));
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
    public void CallerCancellation_PassesThrough()
    {
        // the caller asked to stop: not a failure of the command, so no outcome
        Assert.ThrowsAsync<OperationCanceledException>(
            () => _session.ExecuteAsync("Slow()", new CancellationToken(canceled: true)));
        Assert.That(_session.IsClosed, Is.False);
    }

    [Test]
    public async Task HandlerTimeout_IsUnexpected_NotACancellation()
    {
        // nobody cancelled: a TaskCanceledException from the handler's own timeout is a fault like any other
        var outcome = await _session.ExecuteAsync("Slow()");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(outcome.Result.Error.Message, Is.EqualTo("The request timed out."));
        });
    }

    [Test]
    public async Task DispatcherThatThrows_IsUnexpected_WithTheOuterMessage()
    {
        // the session's own guard, behind the dispatcher's: same message rule (the outer exception's)
        var session = new CommandSession(Commands(),
            new ThrowingDispatcher(new InvalidOperationException("wrapper", new FormatException("cause"))));

        var outcome = await session.ExecuteAsync("Note(x)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.UnexpectedCode));
            Assert.That(outcome.Result.Error.Message, Is.EqualTo("wrapper"));
        });
    }

    [Test]
    public void NullLine_IsRejected()
    {
        // end of input is the host's business: it must not pass null on as a blank line
        Assert.ThrowsAsync<ArgumentNullException>(() => _session.ExecuteAsync(null!));
    }

    [Test]
    public async Task Sinks_GetEveryOutcome_InTheOrderAttached()
    {
        var a = new RecordingSink("A", _log);
        var b = new RecordingSink("B", _log);
        var session = WithSinks(a, b);

        var returned = new[]
        {
            await session.ExecuteAsync("Note(x)"),
            await session.ExecuteAsync("Nope()"),
            await session.ExecuteAsync("Fail()"),
        };

        Assert.Multiple(() =>
        {
            Assert.That(returned.Select(o => o.Kind),
                Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.ParseError, OutcomeKind.Result }));
            Assert.That(a.Outcomes, Is.EqualTo(returned));
            Assert.That(b.Outcomes, Is.EqualTo(returned));
            Assert.That(_log.Select(e => e.Sink), Is.EqualTo(new[] { "A", "B", "A", "B", "A", "B" }));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task BlankLine_GoesToNoSink(string line)
    {
        var sink = new RecordingSink("A", _log);

        var outcome = await WithSinks(sink).ExecuteAsync(line);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Blank));
            Assert.That(sink.Outcomes, Is.Empty);
        });
    }

    [TestCase("Help()")]
    [TestCase("h()")]
    public async Task Help_ValueIsTheCommandList(string line)
    {
        var sink = new RecordingSink("A", _log);
        var session = WithSinks(sink);

        var outcome = await session.ExecuteAsync(line);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Help));
            Assert.That(outcome.Result.Value, Is.SameAs(session.Commands));
            Assert.That(sink.Outcomes, Is.EqualTo(new[] { outcome }));
        });
    }

    [Test]
    public async Task CloseAsync_SendsOneExitOutcome()
    {
        var sink = new RecordingSink("A", _log);
        var session = WithSinks(sink);

        await session.CloseAsync();
        await session.CloseAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sink.Outcomes,
                Is.EqualTo(new[] { new SessionOutcome("", OutcomeKind.Exit, null, Result.Success<object>(Unit.Value)) }));
            Assert.That(session.IsClosed, Is.True);
        });
        Assert.ThrowsAsync<InvalidOperationException>(() => session.ExecuteAsync("Note(x)"));
    }

    [Test]
    public async Task CloseAsync_AfterExit_SendsNothing()
    {
        var sink = new RecordingSink("A", _log);
        var session = WithSinks(sink);

        await session.ExecuteAsync("Exit()");
        await session.CloseAsync();

        Assert.That(sink.Outcomes.Select(o => (o.Line, o.Kind)), Is.EqualTo(new[] { ("Exit()", OutcomeKind.Exit) }));
    }

    [Test]
    public async Task ThrowingSink_GetsUnexpectedWithoutRequest_OthersGoOn()
    {
        var a = new RecordingSink("A", _log, failures: 1);
        var b = new RecordingSink("B", _log);
        var session = WithSinks(a, b);

        var first = await session.ExecuteAsync("Note(x)");
        var second = await session.ExecuteAsync("Note(y)");

        // the retry carries no request: the request may be what the sink failed on
        var unexpected = first with { Request = null, Result = Result.Failure<object>(Error.Unexpected("disk full")) };
        Assert.Multiple(() =>
        {
            Assert.That(first.Result.Value, Is.EqualTo("noted x"));
            Assert.That(a.Outcomes, Is.EqualTo(new[] { first, unexpected, second }));
            Assert.That(b.Outcomes, Is.EqualTo(new[] { first, second }));
        });
    }

    [Test]
    public async Task JsonOutput_RequestItCannotWrite_StillWritesTheLine()
    {
        var json = new StringWriter();

        var session = new CommandSession(
            new ConsoleCommands([typeof(TrapCommand)], new Dictionary<string, string>()),
            _services.GetRequiredService<IDispatcher>(),
            [new TextSink(json, new JsonFormatter())]);

        var outcome = await session.ExecuteAsync("Trap(x)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Result.IsSuccess, Is.True);
            Assert.That(json.ToString(), Is.EqualTo(
                """{"line":"Trap(x)","kind":"result","request":null,"error":{"code":"Unexpected","message":"nope","details":[]}}"""
                + Environment.NewLine));
        });
    }

    [Test]
    public async Task SinkThatAlwaysThrows_DoesNotStopTheSession()
    {
        var a = new RecordingSink("A", _log, failures: int.MaxValue);
        var b = new RecordingSink("B", _log);

        var outcome = await WithSinks(a, b).ExecuteAsync("Note(x)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Result.Value, Is.EqualTo("noted x"));
            Assert.That(a.Outcomes, Has.Count.EqualTo(2));
            Assert.That(b.Outcomes, Is.EqualTo(new[] { outcome }));
        });
    }

    [Test]
    public async Task CancellationWhileDelivering_StillReachesEverySink()
    {
        // the command has run: its outcome is a fact, so every sink and the caller get it
        using var caller = new CancellationTokenSource();
        var a = new CancellingSink(caller);
        var b = new RecordingSink("B", _log);

        var outcome = await WithSinks(a, b).ExecuteAsync("Note(x)", caller.Token);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Result.Value, Is.EqualTo("noted x"));
            Assert.That(b.Outcomes, Is.EqualTo(new[] { outcome }));
            Assert.That(_recorder.Handled, Is.EqualTo(new object[] { new NoteCommand("x") }));
        });
    }

    [Test]
    public void Commands_CannotBeChangedByCallers()
    {
        Assert.Throws<NotSupportedException>(() => ((ICollection<CommandInfo>)_session.Commands).Clear());
    }

    [Test]
    public async Task Sinks_RunOnTheCallersContext()
    {
        var threads = new List<int>();
        await using var session = Threaded(new ThreadSink(threads), new ThreadSink(threads));
        using var context = new SingleThreadContext();

        await context.RunAsync(async () =>
        {
            await session.ExecuteAsync("Away()");
            await session.CloseAsync();
        });

        Assert.Multiple(() =>
        {
            Assert.That(threads, Has.Count.EqualTo(4), "two sinks, a line and the exit");
            Assert.That(threads, Is.All.EqualTo(context.ThreadId));
        });
    }

    [Test]
    public async Task OverlappingLines_RunOneAtATime_InOrder()
    {
        await using var session = Threaded(new RecordingSink("A", _log));

        var first = session.ExecuteAsync("Gate()");
        var second = session.ExecuteAsync("Note(x)");
        var secondStartedEarly = _recorder.Handled.Count > 1;

        _recorder.Gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Multiple(() =>
        {
            Assert.That(secondStartedEarly, Is.False, "the second line waits for the first");
            Assert.That(_recorder.Handled, Is.EqualTo(new object[] { new GateQuery(), new NoteCommand("x") }));
            Assert.That(_log.Select(entry => entry.Outcome.Line), Is.EqualTo(new[] { "Gate()", "Note(x)" }));
        });
    }

    [Test]
    public async Task WaitingLines_CancelOrClosed()
    {
        await using var session = Threaded(new RecordingSink("A", _log));
        using var cancelled = new CancellationTokenSource();

        var running = session.ExecuteAsync("Gate()");
        var waitingCancelled = session.ExecuteAsync("Note(a)", cancelled.Token);
        cancelled.Cancel();
        var exit = session.ExecuteAsync("Exit()");
        var afterExit = session.ExecuteAsync("Note(b)");
        var close = session.CloseAsync();
        var closeWaited = !close.IsCompleted;

        _recorder.Gate.SetResult();
        await running;
        await exit;

        Assert.Multiple(() =>
        {
            Assert.That(closeWaited, Is.True, "CloseAsync waits for the running line");
            Assert.That(async () => await waitingCancelled, Throws.InstanceOf<OperationCanceledException>());
            Assert.That(async () => await afterExit, Throws.InvalidOperationException);
            Assert.That(async () => await close, Throws.Nothing);
            Assert.That(_recorder.Handled, Is.EqualTo(new object[] { new GateQuery() }));
            Assert.That(_log.Select(entry => entry.Outcome.Line), Is.EqualTo(new[] { "Gate()", "Exit()" }));
        });
    }

    [Test]
    public async Task BlankLine_WithCancelledToken_IsStillBlank()
    {
        // a blank line sends nothing, so there is nothing to cancel
        var outcome = await _session.ExecuteAsync("  ", new CancellationToken(canceled: true));

        Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Blank));
    }

    [Test]
    public async Task CancelledWhileRunning_ShowsTheCommandName()
    {
        // the command is Note, its request type NoteCommand: the user sees the name they typed (D37)
        var dispatcher = new CancellingDispatcher();
        var a = new RecordingSink("a", _log);
        var b = new RecordingSink("b", _log);
        await using var session = new CommandSession(Commands(), dispatcher, [a, b]);
        using var caller = new CancellationTokenSource();

        var running = session.ExecuteAsync("Note(x)", caller.Token);
        await dispatcher.Started.Task;
        await caller.CancelAsync();
        var outcome = await running;

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Request, Is.EqualTo(new NoteCommand("x")));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.CancelledCode));
            Assert.That(outcome.Result.Error.Message, Is.EqualTo("Note was cancelled."));
            Assert.That(_log.Select(entry => (entry.Sink, entry.Outcome)), Is.EqualTo(new[] { ("a", outcome), ("b", outcome) }));
        });
    }

    [Test]
    public async Task HandlersOwnCancelled_KeepsItsMessage()
    {
        // only the caller's cancellation is re-worded: a handler's own Cancelled failure says what it means
        var dispatcher = new CancellingDispatcher(Error.Cancelled("Charge was declined."));
        var a = new RecordingSink("a", _log);
        await using var session = new CommandSession(Commands(), dispatcher, [a]);

        var outcome = await session.ExecuteAsync("Note(x)");

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.CancelledCode));
            Assert.That(outcome.Result.Error.Message, Is.EqualTo("Charge was declined."));
            Assert.That(a.Outcomes, Is.EqualTo(new[] { outcome }));
        });
    }

    [Test]
    public async Task DispatcherLettingTheCallersCancellationThrough_GivesCancelled()
    {
        // the line was running when the caller cancelled: an outcome like any other, not an exception
        var dispatcher = new LettingThroughDispatcher();
        var a = new RecordingSink("a", _log);
        var b = new RecordingSink("b", _log);
        await using var session = new CommandSession(Commands(), dispatcher, [a, b]);
        using var caller = new CancellationTokenSource();

        var running = session.ExecuteAsync("Note(x)", caller.Token);
        await dispatcher.Started.Task;
        await caller.CancelAsync();
        var outcome = await running;

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(OutcomeKind.Result));
            Assert.That(outcome.Request, Is.EqualTo(new NoteCommand("x")));
            Assert.That(outcome.Result.Error.Code, Is.EqualTo(Error.CancelledCode));
            Assert.That(outcome.Result.Error.Message, Is.EqualTo("Note was cancelled."));
            Assert.That(_log.Select(entry => (entry.Sink, entry.Outcome)), Is.EqualTo(new[] { ("a", outcome), ("b", outcome) }));
        });
    }
}
