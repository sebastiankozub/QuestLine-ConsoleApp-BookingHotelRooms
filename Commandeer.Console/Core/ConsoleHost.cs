using System.Threading.Channels;

namespace Commandeer.Console.Core;

/// <summary>
/// The console host: writes the prompt, reads lines and hands them to the session, which passes each outcome to
/// the app's sinks, until <c>Exit()</c>, the end of the input or two Ctrl+C presses at an idle prompt.
/// </summary>
/// <remarks>
/// Ctrl+C (design D37), from <see cref="IInterruptSource"/>: while a typed line waits or runs, the first press cancels
/// that line's token (the session shows "Note was cancelled.") and later presses are ignored until it ends; at an idle
/// prompt the first press writes "Press Ctrl+C again to exit." and the prompt again, and a second one within
/// <see cref="ExitWindow"/> closes the session. A typed line starts the two presses over.
/// </remarks>
/// <param name="input">Where lines are read from; see <see cref="CommandeerApp.Input"/>.</param>
/// <param name="session">Turns each line into a <see cref="SessionOutcome"/> and sends it to the sinks.</param>
/// <param name="options">The prompt and where it is written.</param>
/// <param name="interrupts">Where Ctrl+C comes from; listened to while <see cref="RunAsync"/> runs.</param>
/// <param name="clock">Times the two presses at an idle prompt.</param>
internal sealed class ConsoleHost(
    TextReader input, ICommandSession session, ConsoleHostOptions options, IInterruptSource interrupts, TimeProvider clock)
{
    /// <summary>What the first Ctrl+C at an idle prompt writes, on a line of its own.</summary>
    internal const string PressAgainMessage = "Press Ctrl+C again to exit.";

    /// <summary>How soon after the first Ctrl+C at an idle prompt a second one leaves.</summary>
    internal static readonly TimeSpan ExitWindow = TimeSpan.FromSeconds(2);

    /// <summary>How long a null read from the Windows console waits for the Ctrl+C that may have caused it.</summary>
    private static readonly TimeSpan InterruptedReadGrace = TimeSpan.FromMilliseconds(100);

    // held by the loop from running a typed line until its next prompt is written, and by a line from elsewhere while
    // it runs, so their outputs and prompts never interleave; taken before the session's own gate, never after it
    private readonly SemaphoreSlim _writing = new(1, 1);

    // true while the loop waits for the user's line, the only time a prompt written again belongs on the screen
    private volatile bool _waiting;

    /// <summary>
    /// Guards the typed line, the first idle press and the press count against the interrupt source's thread.
    /// </summary>
    private readonly object _interrupt = new();

    /// <summary>
    /// The typed line's cancellation, from the moment it was read until it ended; null at an idle prompt.
    /// </summary>
    private CancellationTokenSource? _line;

    /// <summary>
    /// When the first press at an idle prompt came; null when there was none since the last typed line.
    /// </summary>
    private DateTimeOffset? _firstPress;

    /// <summary>Every press so far, so a read that gave up can tell it was a Ctrl+C.</summary>
    private int _presses;

    /// <summary>The idle presses for the loop: true for the one that leaves.</summary>
    private readonly Channel<bool> _idlePresses = Channel.CreateUnbounded<bool>();

    /// <summary>
    /// The wait for the next idle press, shared by the reads until a press completes it: a read that wins leaves no
    /// waiter of its own on the channel.
    /// </summary>
    private Task<bool>? _pressWaiter;

    /// <summary>
    /// Windows ends a console read with null when Ctrl+C is pressed: right after a press it is not the end of input.
    /// </summary>
    private readonly bool _windowsConsole = OperatingSystem.IsWindows() && ReferenceEquals(input, System.Console.In);

    /// <summary>
    /// True from the moment a typed line was read until it ended, while Ctrl+C cancels it rather than counting as a press
    /// at an idle prompt. For tests that press while the line waits for its turn.
    /// </summary>
    internal bool HasTypedLine
    {
        get
        {
            lock (_interrupt)
                return _line is not null;
        }
    }

    /// <summary>
    /// For tests: called after <see cref="TextReader.ReadLine"/> gave a line and before it becomes the typed line, so a
    /// test can press Ctrl+C in between, as a press that lands with Enter does. Null outside tests.
    /// </summary>
    internal Action? LineRead { get; set; }

    /// <summary>
    /// For tests: how many waits on the idle presses were started. The reads share one until a press completes it, so
    /// typed lines leave no waiters behind on the channel.
    /// </summary>
    internal int PressWaitersStarted { get; private set; }

    /// <summary>
    /// For tests: makes the next prompt's wait on the idle presses one the test completes, with no press on the channel.
    /// This is what happens when the channel completes a wait late, on the pool, after a typed line already took its
    /// press (<see cref="WaitForLineAsync"/> must not answer it). Call before <see cref="RunAsync"/>.
    /// </summary>
    /// <returns>The source that completes the wait.</returns>
    internal TaskCompletionSource<bool> UseLatePressWait()
    {
        var late = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pressWaiter = late.Task;
        return late;
    }

    /// <summary>
    /// Runs the prompt loop. The session turns parse, handler and sink faults into outcomes, so anything it throws
    /// is a fault of the framework and ends the loop.
    /// </summary>
    /// <returns>
    /// A task that completes after <c>Exit()</c>, the end of input or the second Ctrl+C at an idle prompt.
    /// </returns>
    public async Task RunAsync()
    {
        interrupts.Interrupted += OnInterrupted;
        try
        {
            await LoopAsync();
        }
        finally
        {
            interrupts.Interrupted -= OnInterrupted;
        }
    }

    /// <summary>
    /// Runs a line that came from elsewhere, such as the attach pipe (design D30), while the loop waits for the user's
    /// line, so its outcome never lands between a typed line's outcome and its prompt; then writes the prompt again
    /// unless the outcome is blank, so the user sees where to type.
    /// </summary>
    /// <param name="run">Runs the line through the session and returns its outcome.</param>
    /// <param name="cancellationToken">Cancels the wait for the loop's turn, for example when the server stops.</param>
    /// <returns>The line's outcome.</returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled while waiting.
    /// </exception>
    public async Task<SessionOutcome> RunElsewhereAsync(Func<Task<SessionOutcome>> run, CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken);
        try
        {
            var outcome = await run();

            if (outcome.Kind != OutcomeKind.Blank && _waiting && !session.IsClosed)
                await WritePromptAsync();

            return outcome;
        }
        finally
        {
            _writing.Release();
        }
    }

    private async Task LoopAsync()
    {
        await _writing.WaitAsync();
        try
        {
            while (!session.IsClosed)
            {
                await WritePromptAsync();

                // released only while the user types: a line from elsewhere runs then, and nowhere else
                var (line, leave) = await WaitForLineAsync();

                // the second press at an idle prompt leaves, on a line of its own
                if (leave)
                {
                    await options.Output.WriteLineAsync();
                    await options.Output.FlushAsync();
                    await session.CloseAsync();
                    return;
                }

                // the end of the input leaves too; it is the host's concern, not a line for the session
                if (line is null)
                {
                    await session.CloseAsync();
                    return;
                }

                await ExecuteTypedAsync(line);
            }
        }
        finally
        {
            _writing.Release();
        }
    }

    // Waits for the user's line with the console released, writing the message for each idle press, and returns with
    // the console held again: the line (null at the end of input), or leave for the second press within the window.
    private async Task<(string? Line, bool Leave)> WaitForLineAsync()
    {
        _waiting = true;
        _writing.Release();
        var held = false;
        try
        {
            while (true)
            {
                int pressesBefore;
                lock (_interrupt)
                    pressesBefore = _presses;

                var read = ReadInBackground();
                while (!read.IsCompleted)
                {
                    if (await Task.WhenAny(read, PressWaiter()) == read)
                        break;

                    // a press at the idle prompt; a line from elsewhere finishes before the message is written
                    await _writing.WaitAsync();
                    held = true;

                    var pressed = false;
                    var leave = false;
                    while (_idlePresses.Reader.TryRead(out var exit))
                    {
                        pressed = true;
                        leave |= exit;
                    }

                    // the channel completes its waiters later, on the pool: a wait can complete after a line already
                    // took its press, and then there is nothing left to answer
                    if (!pressed)
                    {
                        _writing.Release();
                        held = false;
                        continue;
                    }

                    if (leave)
                    {
                        _waiting = false;
                        return (null, true);
                    }

                    await options.Output.WriteAsync(Environment.NewLine + PressAgainMessage + Environment.NewLine);
                    await WritePromptAsync();
                    _writing.Release();
                    held = false;
                }

                var line = await read;

                // a Windows console read cancelled by Ctrl+C gives null; that press may reach the source just after it
                if (line is null && _windowsConsole)
                {
                    await Task.Delay(InterruptedReadGrace);
                    lock (_interrupt)
                    {
                        if (_presses != pressesBefore)
                            continue;
                    }
                }

                if (line is not null)
                {
                    LineRead?.Invoke();

                    // from now on Ctrl+C cancels this line, also while it waits for its turn, and the presses start over;
                    // a press still unanswered came with the line, after ReadLine gave it, so it cancels the line
                    lock (_interrupt)
                    {
                        _line = new CancellationTokenSource();
                        _firstPress = null;
                        var pressed = false;
                        while (_idlePresses.Reader.TryRead(out _))
                            pressed = true;

                        if (pressed)
                            _line.Cancel();
                    }
                }

                _waiting = false;
                await _writing.WaitAsync();
                held = true;
                return (line, false);
            }
        }
        finally
        {
            if (!held)
            {
                _waiting = false;
                await _writing.WaitAsync();
            }
        }
    }

    // The shared wait for an idle press; one that completed was for a press already drained (or still queued, and then
    // the new wait completes at once), so only then a new one starts.
    private Task<bool> PressWaiter()
    {
        if (_pressWaiter is null || _pressWaiter.IsCompleted)
        {
            _pressWaiter = _idlePresses.Reader.WaitToReadAsync().AsTask();
            PressWaitersStarted++;
        }

        return _pressWaiter;
    }

    // ReadLine blocks, so it runs on a thread of its own and the loop can still answer Ctrl+C; a read left pending when
    // the host leaves ends with the process
    private Task<string?> ReadInBackground() =>
        Task.Factory.StartNew(input.ReadLine, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // Runs a typed line with its own token. A line cancelled before its turn came (also by a press that came with it)
    // neither runs nor reaches a sink; the prompt is written again.
    private async Task ExecuteTypedAsync(string line)
    {
        CancellationTokenSource typed;
        lock (_interrupt)
            typed = _line!;

        try
        {
            if (!typed.IsCancellationRequested)
                await session.ExecuteAsync(line, typed.Token);
        }
        catch (OperationCanceledException) when (typed.IsCancellationRequested)
        {
            // cancelled while it waited for the session: the session refused it without an outcome
        }
        finally
        {
            lock (_interrupt)
                _line = null;
            typed.Dispose();
        }
    }

    /// <summary>
    /// Called on the interrupt source's thread: decides what the press means and leaves the writing to the loop.
    /// </summary>
    private void OnInterrupted(object? sender, EventArgs e)
    {
        CancellationTokenSource? cancel = null;
        lock (_interrupt)
        {
            _presses++;

            if (_line is not null)
            {
                // the first press cancels the typed line; later ones are ignored until it ends, so the app is never
                // left by accident while a handler that ignores its token finishes
                if (!_line.IsCancellationRequested)
                    cancel = _line;
            }
            else
            {
                var now = clock.GetUtcNow();
                var leave = _firstPress is { } first && now - first < ExitWindow;
                _firstPress = leave ? null : now;
                _idlePresses.Writer.TryWrite(leave);
            }
        }

        try
        {
            cancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // the line ended in between
        }
    }

    private async Task WritePromptAsync()
    {
        await options.Output.WriteAsync(options.Prompt);
        await options.Output.FlushAsync();
    }
}
