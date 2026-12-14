using Commandeer.Console;
using Commandeer.Console.Core;

namespace Commandeer.Cmd;

/// <summary>
/// One thing a <c>-p</c> run executes, in the order given: a line (<c>-p "line"</c>) or a script file
/// (<c>-p --script file</c>). Read by <see cref="ProcessArguments"/>, run by <see cref="ProcessRunner"/>.
/// </summary>
/// <param name="Line">The line to run; null for a script.</param>
/// <param name="ScriptPath">The script file to run; null for a line.</param>
internal sealed record ProcessItem(string? Line, string? ScriptPath)
{
    /// <summary>
    /// The lines this item runs: the line itself, or the script's lines without blank lines and lines whose first
    /// non-blank character is <c>#</c> (design D27).
    /// </summary>
    /// <returns>The lines, in order; a script is read when enumerated.</returns>
    public IEnumerable<string> Lines() =>
        Line is not null
            ? [Line]
            : File.ReadLines(ScriptPath!).Where(line => line.Trim() is { Length: > 0 } text && !text.StartsWith('#'));
}

/// <summary>
/// Commandeer's switches read from the raw command line (<see cref="CommandeerApp.CreateBuilder"/>'s arguments) for a
/// <c>-p</c> run: the lines and scripts in order and <c>--continue</c>, or the message for exit code 64 (design 6.3,
/// D27). The app's own <c>--name value</c> arguments are passed over.
/// </summary>
internal sealed class ProcessArguments
{
    private ProcessArguments(IReadOnlyList<ProcessItem> items, bool continueOnFailure, string? misuse)
    {
        Items = items;
        ContinueOnFailure = continueOnFailure;
        Misuse = misuse;
    }

    /// <summary>The lines and scripts to run, in the order given; empty when there is no <c>-p</c> (the prompt runs).</summary>
    public IReadOnlyList<ProcessItem> Items { get; }

    /// <summary>True with <c>--continue</c>: every line runs and the run exits with the first failure's code.</summary>
    public bool ContinueOnFailure { get; }

    /// <summary>Why the switches are misused, for stderr with exit code 64; null when they are fine.</summary>
    public string? Misuse { get; }

    /// <summary>True when the command line asks for a <c>-p</c> run.</summary>
    public bool IsProcess => Items.Count > 0;

    /// <summary>
    /// Reads Commandeer's switches from <paramref name="args"/>. Each <c>-p</c> takes a line (an argument that does
    /// not start with <c>-</c>) or <c>--script</c> with a file that exists. Misuse: <c>-p</c> without either, a
    /// missing script, a <c>--script</c> that does not come straight after a <c>-p</c> (with or without other
    /// <c>-p</c> items), <c>--continue</c> without <c>-p</c>, and <c>-r</c> at all (its client runs
    /// before the builder, R2). <c>--output</c> and <c>--pid</c> are passed over with their values (A9, R2).
    /// </summary>
    /// <param name="args">The raw command-line arguments.</param>
    /// <returns>The run to make, or its <see cref="Misuse"/>.</returns>
    public static ProcessArguments Parse(IReadOnlyList<string> args)
    {
        var items = new List<ProcessItem>();
        var continueOnFailure = false;
        string? running = null;
        string? strayScript = null;

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            var next = i + 1 < args.Count ? args[i + 1] : null;

            if (CommandeerSwitches.IsProcess(argument))
            {
                if (next == CommandeerSwitches.Script)
                {
                    var file = i + 2 < args.Count ? args[i + 2] : null;
                    if (file is null || file.StartsWith('-'))
                        return Misused($"{CommandeerSwitches.Script} needs a file: {argument} {CommandeerSwitches.Script} <file>.");
                    if (!File.Exists(file))
                        return Misused($"The script file '{file}' was not found.");

                    items.Add(new ProcessItem(null, file));
                    i += 2;
                }
                else if (next is null || next.StartsWith('-'))
                    return Misused($"{argument} needs a line or a script: {argument} \"Command(...)\" or {argument} {CommandeerSwitches.Script} <file>.");
                else
                {
                    items.Add(new ProcessItem(next, null));
                    i++;
                }
            }
            else if (CommandeerSwitches.IsRunning(argument))
                running ??= argument;
            else if (argument == CommandeerSwitches.Script)
            {
                strayScript ??= argument;
                i++;
            }
            else if (argument == CommandeerSwitches.Continue)
                continueOnFailure = true;
            else if (argument is CommandeerSwitches.Output or CommandeerSwitches.Pid)
                i++;
        }

        if (running is not null)
            return Misused(items.Count > 0
                ? $"-p and {running} cannot be used together: -p runs the lines in this new process, {running} in the running app."
                : $"{running} needs 'if (await CommandeerAttach.TryRunClientAsync(args)) return;' first in Main, before the app is built.");
        if (strayScript is not null)
            return Misused($"{CommandeerSwitches.Script} must come straight after -p: -p {CommandeerSwitches.Script} <file>, once per script.");
        if (continueOnFailure && items.Count == 0)
            return Misused($"{CommandeerSwitches.Continue} works only with -p: -p {CommandeerSwitches.Script} <file> {CommandeerSwitches.Continue}.");

        return new ProcessArguments(items, continueOnFailure, misuse: null);
    }

    private static ProcessArguments Misused(string message) => new([], continueOnFailure: false, message);
}
