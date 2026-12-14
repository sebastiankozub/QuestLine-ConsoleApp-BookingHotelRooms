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
    /// <summary>
    /// Runs the prompt loop. The session turns parse, handler and sink faults into outcomes, so anything it throws
    /// is a fault of the framework and ends the loop.
    /// </summary>
    /// <returns>A task that completes after <c>Exit()</c> or the end of input.</returns>
    public async Task RunAsync()
    {
        while (!session.IsClosed)
        {
            await options.Output.WriteAsync(options.Prompt);
            await options.Output.FlushAsync();

            var line = input.ReadLine();

            // the end of the input leaves too; it is the host's concern, not a line for the session
            if (line is null)
            {
                await session.CloseAsync();
                return;
            }

            await session.ExecuteAsync(line);
        }
    }
}
