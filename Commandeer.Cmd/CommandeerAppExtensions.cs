using System.Reflection;
using Commandeer.Console;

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
    /// <see cref="ConsoleHostOptions.Output"/> and the exit outcome is left out.
    /// </summary>
    /// <param name="app">The app, configured and not yet built.</param>
    /// <param name="assemblies">
    /// Where requests, handlers and validators are, as for <see cref="CommandeerApp.RunAsync"/>. Defaults to the entry assembly.
    /// </param>
    /// <returns>
    /// The exit code: 0, 1, 2 or 70 from the lines, or 64 when Commandeer's switches are misused (a message is
    /// written to <see cref="System.Console.Error"/> and nothing is built, <see cref="CommandeerApp.OnStart"/> included).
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
    /// <param name="error">Where the message for misused switches goes.</param>
    /// <param name="assemblies">Where requests, handlers and validators are.</param>
    /// <returns>The exit code.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> or <paramref name="error"/> is null.</exception>
    internal static async Task<int> RunOrProcessAsync(CommandeerApp app, TextWriter error, Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(error);

        var arguments = ProcessArguments.Parse(app.Arguments);

        if (arguments.Misuse is not null)
        {
            await error.WriteLineAsync(arguments.Misuse);
            await error.FlushAsync();
            return ExitCodes.Usage;
        }

        if (!arguments.IsProcess)
        {
            await app.RunAsync(assemblies);
            return ExitCodes.Success;
        }

        // the JSON default, as at the prompt, but one line in gives one JSON line out (D29)
        IReadOnlyList<IOutputSink> outputs = app.Outputs.Count > 0
            ? app.Outputs.ToList()
            : [new ExitOutcomeFilter(new TextSink(app.Console.Output, new JsonFormatter()))];

        await using var session = await app.BuildHostSessionAsync(RunMode.Process, outputs, assemblies);
        var lines = arguments.Items.SelectMany(item => item.Lines());

        return await ProcessRunner.RunAsync(session, lines, arguments.ContinueOnFailure);
    }
}
