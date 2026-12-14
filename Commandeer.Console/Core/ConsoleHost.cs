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
    // the prompt is written by the loop and again after a line from elsewhere: one at a time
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
        while (!session.IsClosed)
        {
            await _writing.WaitAsync();
            try
            {
                await WritePromptAsync();
                _waiting = true;
            }
            finally
            {
                _writing.Release();
            }

            var line = input.ReadLine();
            _waiting = false;

            // the end of the input leaves too; it is the host's concern, not a line for the session
            if (line is null)
            {
                await session.CloseAsync();
                return;
            }

            await session.ExecuteAsync(line);
        }
    }

    /// <summary>
    /// Writes the prompt again after a line that came from elsewhere, such as the attach pipe (design D30), has reached
    /// the outputs, so the user sees where to type. Does nothing unless the loop is waiting for the user's line.
    /// </summary>
    /// <returns>A task that completes when the prompt is written.</returns>
    public async Task WritePromptAgainAsync()
    {
        await _writing.WaitAsync();
        try
        {
            if (_waiting && !session.IsClosed)
                await WritePromptAsync();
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
