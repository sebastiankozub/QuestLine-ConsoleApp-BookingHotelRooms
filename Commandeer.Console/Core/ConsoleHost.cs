namespace Commandeer.Console.Core;

/// <summary>
/// The console host: writes the prompt, reads lines and hands them to the session, which passes each outcome to
/// the app's sinks, until <c>Exit()</c> or the end of the input.
/// </summary>
/// <param name="input">Where lines are read from; see <see cref="CommandeerApp.Input"/>.</param>
/// <param name="session">Turns each line into a <see cref="SessionOutcome"/> and sends it to the sinks.</param>
/// <param name="options">The prompt and where it is written.</param>
internal sealed class ConsoleHost(TextReader input, ICommandSession session, ConsoleHostOptions options)
{
    // held by the loop from running a typed line until its next prompt is written, and by a line from elsewhere while
    // it runs, so their outputs and prompts never interleave; taken before the session's own gate, never after it
    private readonly SemaphoreSlim _writing = new(1, 1);

    // true while the loop waits for the user's line, the only time a prompt written again belongs on the screen
    private volatile bool _waiting;

    /// <summary>
    /// Runs the prompt loop. The session turns parse, handler and sink faults into outcomes, so anything it throws
    /// is a fault of the framework and ends the loop.
    /// </summary>
    /// <returns>A task that completes after <c>Exit()</c> or the end of input.</returns>
    public async Task RunAsync()
    {
        await _writing.WaitAsync();
        try
        {
            while (!session.IsClosed)
            {
                await WritePromptAsync();

                // released only while the user types: a line from elsewhere runs then, and nowhere else
                string? line;
                _waiting = true;
                _writing.Release();
                try
                {
                    line = input.ReadLine();
                }
                finally
                {
                    _waiting = false;
                    await _writing.WaitAsync();
                }

                // the end of the input leaves too; it is the host's concern, not a line for the session
                if (line is null)
                {
                    await session.CloseAsync();
                    return;
                }

                await session.ExecuteAsync(line);
            }
        }
        finally
        {
            _writing.Release();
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
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled while waiting.</exception>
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

    private async Task WritePromptAsync()
    {
        await options.Output.WriteAsync(options.Prompt);
        await options.Output.FlushAsync();
    }
}
