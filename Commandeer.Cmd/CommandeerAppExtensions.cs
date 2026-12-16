using System.Reflection;
using Commandeer.App;
using Commandeer.Console;
using Commandeer.Console.Core;

namespace Commandeer.Cmd;

/// <summary>
/// Runs a <see cref="CommandeerApp"/> from the command line: <c>-p</c> runs and scripts in this process, or the
/// prompt (design 6.3, D26). An app ends <c>Main</c> with <c>return await app.RunOrProcessAsync();</c>.
/// </summary>
public static class CommandeerAppExtensions
{
    /// <summary>
    /// Runs the lines given with <c>-p</c> (<c>--process</c>), repeated and in order, or <c>-p --script file</c>, then
    /// returns the exit code; without <c>-p</c>, runs the prompt as <see cref="CommandeerApp.RunAsync"/> does and returns
    /// 0. Lines stop at the first failure unless <c>--continue</c> is given; the code is the first failure's: 1 for a
    /// failed result, 2 for a parse error, 70 for an unexpected one. In a script, blank lines and lines starting with
    /// <c>#</c> are skipped and <c>Exit()</c> ends it. A <c>-p</c> run registers <see cref="RunMode.Process"/>, writes
    /// no prompt, reads nothing from <see cref="CommandeerApp.Input"/>, and closes the session at the end so the
    /// outputs get the exit outcome; with no output attached, each outcome is one JSON line on
    /// <see cref="ConsoleHostOptions.Output"/> and the exit outcome is left out. With <c>--output json</c>, the text
    /// outputs on the console (a <see cref="TextSink"/> on <see cref="ConsoleHostOptions.Output"/> or
    /// <see cref="System.Console.Out"/>, the app's own JSON output there included) are replaced by that same JSON line
    /// per line; the other outputs keep running and the exit codes do not change (design D29).
    /// </summary>
    /// <param name="app">The app, configured and not yet built.</param>
    /// <param name="assemblies">
    /// Where requests, handlers and validators are, as for <see cref="CommandeerApp.RunAsync"/>. Defaults to the entry assembly.
    /// </param>
    /// <returns>
    /// The exit code: 0, 1, 2 or 70 from the lines, 130 when Ctrl+C stopped a <c>-p</c> run (its line is cancelled and no
    /// further line runs, even with <c>--continue</c>), or 64 when Commandeer's switches are misused (a message is
    /// written to <see cref="System.Console.Error"/> and nothing is built, <see cref="CommandeerApp.OnStart"/> included)
    /// or when starting the app throws a <see cref="StartupException"/> (its message is written to
    /// <see cref="System.Console.Error"/> and no line runs, at the prompt or with <c>-p</c>; design D50).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is null.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="CommandeerApp.RunAsync"/>: the app cannot be built.</exception>
    public static Task<int> RunOrProcessAsync(this CommandeerApp app, params Assembly[] assemblies) =>
        RunOrProcessAsync(app, System.Console.Error, assemblies);

    /// <summary>
    /// <see cref="RunOrProcessAsync(CommandeerApp, Assembly[])"/> with the writer for the exit-64 message, so tests
    /// can read it.
    /// </summary>
    /// <param name="app">The app, configured and not yet built.</param>
    /// <param name="error">Where the message for misused switches or a <see cref="StartupException"/> goes.</param>
    /// <param name="assemblies">Where requests, handlers and validators are.</param>
    /// <returns>The exit code.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> or <paramref name="error"/> is null.</exception>
    internal static async Task<int> RunOrProcessAsync(CommandeerApp app, TextWriter error, Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(error);

        // a handler may take the caller: here always the process's own user (D32)
        Attach.Caller.Register(app.Services);

        var arguments = ProcessArguments.Parse(app.CommandLine);

        if (arguments.Misuse is not null)
            return await UsageAsync(error, arguments.Misuse);

        if (!arguments.IsProcess)
        {
            try
            {
                await app.RunAsync(assemblies);
            }
            catch (StartupException ex)
            {
                // the session catches what a line throws, so this came from startup, before the first prompt (D50)
                return await UsageAsync(error, ex.Message);
            }

            return ExitCodes.Success;
        }

        var outputs = ProcessOutputs(app.Console.Output, app.Outputs, arguments.OutputJson);

        ICommandSession built;
        try
        {
            built = await app.BuildHostSessionAsync(RunMode.Process, outputs, assemblies);
        }
        catch (StartupException ex)
        {
            return await UsageAsync(error, ex.Message);
        }

        await using var session = built;
        var lines = arguments.Items.SelectMany(item => item.Lines());

        // Ctrl+C cancels the running line and stops the run with 130 (D37)
        using var interrupt = new InterruptToken(app.Interrupts);
        return await ProcessRunner.RunAsync(session, lines, arguments.ContinueOnFailure, interrupt.Token);
    }

    /// <summary>Writes the message for a misused command line to <paramref name="error"/>, for exit code 64.</summary>
    /// <param name="error">The error writer, stderr in an app.</param>
    /// <param name="message">The message: misused switches, or a <see cref="StartupException"/>'s.</param>
    /// <returns><see cref="ExitCodes.Usage"/>.</returns>
    private static async Task<int> UsageAsync(TextWriter error, string message)
    {
        await error.WriteLineAsync(message);
        await error.FlushAsync();
        return ExitCodes.Usage;
    }

    /// <summary>
    /// The outputs of a <c>-p</c> run: the app's own, or the JSON default on <paramref name="console"/> when it attached
    /// none. With <paramref name="outputJson"/>, every <see cref="TextSink"/> whose <see cref="TextSink.Writer"/> is
    /// <paramref name="console"/> or <see cref="System.Console.Out"/> (by reference, as they are now) is left out, and
    /// the JSON default takes the place of the first one, or comes first when there was none; the other outputs keep
    /// their order (design D29). Serves <see cref="CommandeerApp"/> here and a generic host's <c>-p</c> run in
    /// <c>Commandeer.Asp</c>, whose outputs come from its container.
    /// </summary>
    /// <param name="console">The console's output: <see cref="ConsoleHostOptions.Output"/>, or stdout for a host.</param>
    /// <param name="attached">The app's own outputs, in the order they were attached or registered.</param>
    /// <param name="outputJson">True with <c>--output json</c>.</param>
    /// <returns>The outputs, in the order they get each outcome.</returns>
    internal static List<IOutputSink> ProcessOutputs(TextWriter console, IReadOnlyList<IOutputSink> attached, bool outputJson)
    {
        // as at the prompt, but one line in gives one JSON line out (D29)
        var json = new ExitOutcomeFilter(new TextSink(console, new JsonFormatter()));

        if (!outputJson)
            return attached.Count > 0 ? [.. attached] : [json];

        var outputs = new List<IOutputSink>();
        var replaced = false;

        foreach (var output in attached)
        {
            if (output is TextSink text && (text.Writer == console || text.Writer == System.Console.Out))
            {
                if (!replaced)
                    outputs.Add(json);
                replaced = true;
            }
            else
                outputs.Add(output);
        }

        if (!replaced)
            outputs.Insert(0, json);

        return outputs;
    }
}
