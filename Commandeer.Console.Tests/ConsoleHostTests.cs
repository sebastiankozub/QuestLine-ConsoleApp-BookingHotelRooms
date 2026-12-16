using System.Collections.Concurrent;
using Commandeer.Console;
using Commandeer.Console.Core;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Tests;

/// <summary>The console host on its own: the prompt loop over a session, with no app around it.</summary>
public class ConsoleHostTests
{
    // a session with a fault of its own: every line throws
    private sealed class ThrowingSession : ICommandSession
    {
        public List<string> Lines { get; } = [];
        public int Closes { get; private set; }

        public IReadOnlyList<CommandInfo> Commands => [];

        public bool IsClosed => false;

        public Task<SessionOutcome> ExecuteAsync(string line, CancellationToken cancellationToken = default)
        {
            Lines.Add(line);
            throw new InvalidOperationException("boom");
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            Closes++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // counts the lines the host read
    private sealed class CountingReader(params string[] lines) : TextReader
    {
        private int _next;

        public int Reads { get; private set; }

        public override string? ReadLine()
        {
            Reads++;
            return _next < lines.Length ? lines[_next++] : null;
        }
    }

    private ThrowingSession _session = null!;
    private CountingReader _input = null!;
    private StringWriter _output = null!;

    [SetUp]
    public void SetUp()
    {
        _session = new ThrowingSession();
        _input = new CountingReader("A()", "B()");
        _output = new StringWriter();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _session.DisposeAsync();
        _input.Dispose();
        _output.Dispose();
    }

    [Test]
    public void SessionFault_EndsRunAsync()
    {
        var host = new ConsoleHost(
            _input, _session, new ConsoleHostOptions { Output = _output, Prompt = "> " }, new FakeInterrupts(), TimeProvider.System);

        var thrown = Assert.ThrowsAsync<InvalidOperationException>(host.RunAsync);

        Assert.Multiple(() =>
        {
            Assert.That(thrown!.Message, Is.EqualTo("boom"));
            Assert.That(_session.Lines, Is.EqualTo(new[] { "A()" }));
            Assert.That(_input.Reads, Is.EqualTo(1));
            Assert.That(_session.Closes, Is.Zero);
            Assert.That(_output.ToString(), Is.EqualTo("> "));
        });
    }

    // Ctrl+C (A2, design D37): a fake interrupt source, a fake clock and a console input that blocks like a real one

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly string NewLine = Environment.NewLine;

    /// <summary>What an idle press writes: a new line, the message and the prompt.</summary>
    private static readonly string PressAgain = NewLine + "Press Ctrl+C again to exit." + NewLine + "> ";

    /// <summary>Private: CommandeerAppTests scans this assembly as an app (docs/lessons.md).</summary>
    private sealed record NoteCommand(string Text) : ICommand<string>;

    // Note(wait) waits on its token, Note(ignore) waits for the test and ignores its token, any other text succeeds at once;
    // the caller's cancellation comes back as the C3 dispatcher returns it, with the request type's name
    private sealed class ScriptedDispatcher : IDispatcher
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<object> Sent { get; } = new();

        public ConcurrentQueue<CancellationToken> Tokens { get; } = new();

        public Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<Result<object>> SendAsync(object request, CancellationToken cancellationToken = default)
        {
            var note = (NoteCommand)request;
            Sent.Enqueue(request);
            Tokens.Enqueue(cancellationToken);
            Started.TrySetResult();

            if (note.Text == "wait")
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return Result.Failure<object>(Error.Cancelled("NoteCommand was cancelled."));
                }
            }
            else if (note.Text == "ignore")
            {
                await Release.Task;
            }

            return Result.Success<object>("noted " + note.Text);
        }
    }

    /// <summary>A console's input: ReadLine blocks until the test types a line or ends the input.</summary>
    private sealed class TypingReader : TextReader
    {
        private readonly BlockingCollection<string?> _lines = new();

        public void Type(string line) => _lines.Add(line);

        public void End() => _lines.Add(null);

        public override string? ReadLine()
        {
            try
            {
                return _lines.Take();
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>Lets a read the host left pending go.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _lines.CompleteAdding();
            base.Dispose(disposing);
        }
    }

    private sealed class FakeInterrupts : IInterruptSource
    {
        public event EventHandler? Interrupted;

        public int Listeners => Interrupted?.GetInvocationList().Length ?? 0;

        public void Press() => Interrupted?.Invoke(this, EventArgs.Empty);

        public void Dispose()
        {
        }
    }

    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 16, 22, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class RecordingSink : IOutputSink
    {
        private readonly List<SessionOutcome> _outcomes = [];

        public IReadOnlyList<SessionOutcome> Outcomes
        {
            get
            {
                lock (_outcomes)
                    return [.. _outcomes];
            }
        }

        public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
        {
            lock (_outcomes)
                _outcomes.Add(outcome);
            return ValueTask.CompletedTask;
        }
    }

    private TypingReader _typing = null!;
    private FakeInterrupts _interrupts = null!;
    private FakeClock _clock = null!;
    private ScriptedDispatcher _dispatcher = null!;
    private RecordingSink _sink = null!;
    private StringWriter _text = null!;
    private TextWriter _screen = null!;
    private CommandSession _notes = null!;

    [SetUp]
    public void SetUpInterrupts()
    {
        _typing = new TypingReader();
        _interrupts = new FakeInterrupts();
        _clock = new FakeClock();
        _dispatcher = new ScriptedDispatcher();
        _sink = new RecordingSink();
        _text = new StringWriter();
        _screen = TextWriter.Synchronized(_text);
        _notes = new CommandSession(
            new ConsoleCommands([typeof(NoteCommand), typeof(HelpCommand), typeof(ExitCommand)]), _dispatcher, [_sink]);
    }

    [TearDown]
    public async Task TearDownInterrupts()
    {
        _typing.Dispose();
        _interrupts.Dispose();
        await _notes.DisposeAsync();
        _screen.Dispose();
        _text.Dispose();
    }

    private ConsoleHost NoteHost() =>
        new(_typing, _notes, new ConsoleHostOptions { Output = _screen, Prompt = "> " }, _interrupts, _clock);

    /// <summary>What the host wrote; the synchronized writer locks on itself.</summary>
    private string Screen
    {
        get
        {
            lock (_screen)
                return _text.ToString();
        }
    }

    private int Prompts => Screen.Split("> ").Length - 1;

    private static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Waited {Patience} for {what}.");
            await Task.Delay(5);
        }
    }

    [Test]
    public async Task InterruptWhileRunning_CancelsTheLineAndReturnsToThePrompt()
    {
        var run = NoteHost().RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        _typing.Type("Note(wait)");
        await _dispatcher.Started.Task.WaitAsync(Patience);
        _interrupts.Press();
        await Until(() => Prompts == 2, "the prompt after the cancelled line");

        _typing.Type("Note(next)");
        await Until(() => _sink.Outcomes.Count == 2, "the next line");
        _typing.End();
        await run.WaitAsync(Patience);

        var outcomes = _sink.Outcomes;
        var tokens = _dispatcher.Tokens.ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(tokens[0].IsCancellationRequested, Is.True, "the running line's token");
            Assert.That(outcomes[0].Result.Error, Is.EqualTo(Error.Cancelled("Note was cancelled.")));
            Assert.That(outcomes[1].Result.Value, Is.EqualTo("noted next"));
            Assert.That(tokens[1].IsCancellationRequested, Is.False, "the next line has a token of its own");
            Assert.That(outcomes[2].Kind, Is.EqualTo(OutcomeKind.Exit));
            Assert.That(Screen, Is.EqualTo("> > > "));
        });
    }

    [Test]
    public async Task TwoInterruptsWithin2s_AtAnIdlePrompt_Exit()
    {
        var run = NoteHost().RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        _interrupts.Press();
        await Until(() => Screen == "> " + PressAgain, "the message");
        _clock.Advance(TimeSpan.FromSeconds(1));
        _interrupts.Press();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(Screen, Is.EqualTo("> " + PressAgain + NewLine), "a new line before leaving");
            Assert.That(_sink.Outcomes.Select(o => (o.Kind, o.Line)), Is.EqualTo(new[] { (OutcomeKind.Exit, "") }));
            Assert.That(_notes.IsClosed, Is.True);
            Assert.That(_interrupts.Listeners, Is.Zero, "the host stopped listening");
        });
    }

    [Test]
    public async Task SinglePressThen2s_DoesNotExit()
    {
        var run = NoteHost().RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        _interrupts.Press();
        await Until(() => Screen == "> " + PressAgain, "the message");
        _clock.Advance(TimeSpan.FromSeconds(2));
        _interrupts.Press();
        await Until(() => Screen == "> " + PressAgain + PressAgain, "the message again");
        var stayed = !run.IsCompleted;

        _clock.Advance(TimeSpan.FromSeconds(1.5));
        _interrupts.Press();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(stayed, Is.True, "2 s after the first press, a press starts over");
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Exit }));
        });
    }

    [Test]
    public async Task LineBetweenPresses_DoesNotExit()
    {
        var run = NoteHost().RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        _interrupts.Press();
        await Until(() => Screen == "> " + PressAgain, "the message");
        _typing.Type("Note(x)");
        await Until(() => Prompts == 3, "the prompt after the line");
        _interrupts.Press();
        await Until(() => Screen == "> " + PressAgain + "> " + PressAgain, "the message after the line");
        var stayed = !run.IsCompleted;

        _interrupts.Press();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(stayed, Is.True, "a typed line starts the two presses over");
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Result, OutcomeKind.Exit }));
        });
    }

    [Test]
    public async Task InterruptsWhileACancelledLineRuns_AreIgnored()
    {
        var run = NoteHost().RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        _typing.Type("Note(ignore)");
        await _dispatcher.Started.Task.WaitAsync(Patience);
        _interrupts.Press();
        _interrupts.Press();
        _clock.Advance(TimeSpan.FromSeconds(1));
        _interrupts.Press();
        var whileRunning = Screen;
        var stayed = !run.IsCompleted;

        _dispatcher.Release.SetResult();
        await Until(() => Prompts == 2, "the prompt after the line");
        _typing.End();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Tokens.Single().IsCancellationRequested, Is.True, "the first press cancelled it");
            Assert.That(whileRunning, Is.EqualTo("> "), "no message while the line runs");
            Assert.That(stayed, Is.True);
            Assert.That(_sink.Outcomes[0].Result.Value, Is.EqualTo("noted ignore"), "its outcome is shown");
            Assert.That(Screen, Is.EqualTo("> > "));
        });
    }

    [Test]
    public async Task InterruptWhileATypedLineWaits_DropsIt()
    {
        var host = NoteHost();
        var run = host.RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        // a line from the attach pipe holds the console while the user types theirs
        var invoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var remote = new TaskCompletionSource<SessionOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var elsewhere = host.RunElsewhereAsync(() =>
        {
            invoked.SetResult();
            return remote.Task;
        }, CancellationToken.None);
        await invoked.Task.WaitAsync(Patience);

        _typing.Type("Note(typed)");
        await Until(() => host.HasTypedLine, "the typed line waiting for its turn");
        _interrupts.Press();
        remote.SetResult(new SessionOutcome("Note(remote)", OutcomeKind.Result, null, Result.Success<object>(Unit.Value)));
        await elsewhere.WaitAsync(Patience);
        await Until(() => Prompts == 2, "the prompt again");
        _typing.End();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Sent, Is.Empty, "the typed line did not run");
            Assert.That(_sink.Outcomes.Select(o => o.Kind), Is.EqualTo(new[] { OutcomeKind.Exit }), "it reached no sink");
            Assert.That(Screen, Is.EqualTo("> > "));
        });
    }

    [Test]
    public async Task InterruptJustAfterTheLineIsRead_CancelsIt()
    {
        var host = NoteHost();
        var pressed = 0;
        host.LineRead = () =>
        {
            // Ctrl+C lands once, as Enter is pressed: after ReadLine gave the line, before it became the typed line
            if (Interlocked.Increment(ref pressed) == 1)
                _interrupts.Press();
        };
        var run = host.RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        _typing.Type("Note(x)");
        await Until(() => Prompts == 2, "the prompt again");
        _typing.Type("Note(next)");
        await Until(() => _sink.Outcomes.Count == 1, "the next line");
        _typing.End();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Sent, Is.EqualTo(new object[] { new NoteCommand("next") }), "the line did not run");
            Assert.That(_sink.Outcomes[0].Result.Value, Is.EqualTo("noted next"), "it reached no sink");
            Assert.That(_dispatcher.Tokens.Single().IsCancellationRequested, Is.False, "the next line runs normally");
            Assert.That(Screen, Is.EqualTo("> > > "), "no message for that press");
        });
    }

    [Test]
    public async Task AnsweredIdlePress_DoesNotCancelTheNextLine()
    {
        var run = NoteHost().RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        _interrupts.Press();
        await Until(() => Screen == "> " + PressAgain, "the message");
        _typing.Type("Note(x)");
        await Until(() => _sink.Outcomes.Count == 1, "the line's outcome");
        _typing.End();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Outcomes[0].Result.Value, Is.EqualTo("noted x"));
            Assert.That(_dispatcher.Tokens.Single().IsCancellationRequested, Is.False);
        });
    }

    [Test]
    public async Task TypedLines_ShareOnePressWaiter()
    {
        var host = NoteHost();
        var run = host.RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        for (var i = 0; i < 50; i++)
        {
            _typing.Type($"Note({i})");
            await Until(() => Prompts == i + 2, "the prompt after the line");
        }

        var started = host.PressWaitersStarted;
        _interrupts.Press();
        await Until(() => Screen.EndsWith(PressAgain, StringComparison.Ordinal), "the message");
        _typing.End();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(started, Is.EqualTo(1), "one waiter for all the reads");
            Assert.That(_sink.Outcomes.Count(o => o.Kind == OutcomeKind.Result), Is.EqualTo(50));
        });
    }

    [Test]
    public async Task PressWaitCompletingLate_WithNoPressLeft_IsNotAnswered()
    {
        var host = NoteHost();
        var late = host.UseLatePressWait();
        var run = host.RunAsync();
        await Until(() => Prompts == 1, "the first prompt");

        // the wait completes after a line took its press: the loop wakes and finds the channel empty
        late.SetResult(true);
        await Until(() => host.PressWaitersStarted == 1, "a new wait for the next press");
        var screenAfterLateWait = Screen;

        _interrupts.Press();
        await Until(() => Screen.EndsWith(PressAgain, StringComparison.Ordinal), "the message for a real press");
        _typing.End();
        await run.WaitAsync(Patience);

        Assert.Multiple(() =>
        {
            Assert.That(screenAfterLateWait, Is.EqualTo("> "), "no message and no prompt for a press already used");
            Assert.That(Screen, Is.EqualTo("> " + PressAgain), "a real press afterwards is still answered");
        });
    }
}
