using System.Diagnostics.CodeAnalysis;
using Commandeer.Console;
using Commandeer.Console.Core;

namespace Commandeer.Cmd;

/// <summary>
/// One thing a <c>-p</c> run (or the <c>-r</c> client) executes, in the order given: a line (<c>-p "line"</c>) or a script
/// file (<c>-p --script file</c>). A script is read whole when the arguments are checked (<see cref="TryReadScript"/>,
/// design D34), so nothing reads the file later. Read by <see cref="ProcessArguments"/> and <see cref="ClientArguments"/>,
/// run by <see cref="ProcessRunner"/> and <see cref="Attach.AttachClient"/>.
/// </summary>
internal sealed class ProcessItem
{
    private readonly IReadOnlyList<string> _lines;

    private ProcessItem(string? line, string? scriptPath, IReadOnlyList<string> lines)
    {
        Line = line;
        ScriptPath = scriptPath;
        _lines = lines;
    }

    /// <summary>The line to run; null for a script.</summary>
    public string? Line { get; }

    /// <summary>The script file the lines were read from; null for a line.</summary>
    public string? ScriptPath { get; }

    /// <summary>An item that runs one line.</summary>
    /// <param name="line">The line, as given after <c>-p</c> or <c>-r</c>.</param>
    /// <returns>The item.</returns>
    public static ProcessItem ForLine(string line) => new(line, scriptPath: null, [line]);

    /// <summary>
    /// Reads a script file whole, without blank lines and lines whose first non-blank character is <c>#</c> (design
    /// D27). A file that cannot be read (gone since it was found, locked, a folder, or not open to this user) is a misuse
    /// of the switches (design D34), not a fault.
    /// </summary>
    /// <param name="path">The script file, as given after <c>--script</c>.</param>
    /// <param name="item">The item with the script's lines; null when the file could not be read.</param>
    /// <param name="misuse">
    /// <c>Cannot read script file &lt;path&gt;: &lt;reason&gt;.</c> for exit code 64, the reason being the exception's
    /// message without its full stop; null when the file was read.
    /// </param>
    /// <returns>True when the file was read.</returns>
    public static bool TryReadScript(
        string path, [NotNullWhen(true)] out ProcessItem? item, [NotNullWhen(false)] out string? misuse)
    {
        try
        {
            var lines = File.ReadAllLines(path)
                .Where(line => line.Trim() is { Length: > 0 } text && !text.StartsWith('#'))
                .ToList();
            item = new ProcessItem(line: null, path, lines);
            misuse = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            item = null;
            misuse = $"Cannot read script file {path}: {ex.Message.TrimEnd().TrimEnd('.')}.";
            return false;
        }
    }

    /// <summary>The lines this item runs: the line itself, or the script's lines as they were read.</summary>
    /// <returns>The lines, in order; the script file is not read again.</returns>
    public IEnumerable<string> Lines() => _lines;
}

/// <summary>
/// Commandeer's switches read from the raw command line (<see cref="CommandeerApp.CreateBuilder"/>'s arguments) for a
/// <c>-p</c> run: the lines and scripts in order, <c>--continue</c> and <c>--output json</c>, or the message for exit
/// code 64 (design 6.3, D27, D29). The app's own <c>--name value</c> arguments are passed over.
/// </summary>
internal sealed class ProcessArguments
{
    /// <summary>The only value <c>--output</c> takes (design D29).</summary>
    private const string Json = "json";

    private ProcessArguments(IReadOnlyList<ProcessItem> items, bool continueOnFailure, bool outputJson, string? misuse)
    {
        Items = items;
        ContinueOnFailure = continueOnFailure;
        OutputJson = outputJson;
        Misuse = misuse;
    }

    /// <summary>The lines and scripts to run, in the order given; empty when there is no <c>-p</c> (the prompt runs).</summary>
    public IReadOnlyList<ProcessItem> Items { get; }

    /// <summary>True with <c>--continue</c>: every line runs and the run exits with the first failure's code.</summary>
    public bool ContinueOnFailure { get; }

    /// <summary>
    /// True with <c>--output json</c>: the text outputs on the console are replaced by one JSON line per line
    /// (design D29).
    /// </summary>
    public bool OutputJson { get; }

    /// <summary>Why the switches are misused, for stderr with exit code 64; null when they are fine.</summary>
    public string? Misuse { get; }

    /// <summary>True when the command line asks for a <c>-p</c> run.</summary>
    public bool IsProcess => Items.Count > 0;

    /// <summary>
    /// Reads Commandeer's switches from <paramref name="args"/>. Each <c>-p</c> takes a line (an argument that does
    /// not start with <c>-</c>) or <c>--script</c> with a file that exists, read whole here (<see cref="ProcessItem.TryReadScript"/>).
    /// Misuse: <c>-p</c> without either, a missing script, one that cannot be read, a <c>--script</c> that does not come straight after a <c>-p</c> (with or without other
    /// <c>-p</c> items), <c>--continue</c> without <c>-p</c>, <c>--output</c> not followed by exactly <c>json</c> (another
    /// value, a switch or nothing) or given without <c>-p</c>, <c>-r</c> at all, and <c>--pid</c> or <c>--timeout</c> without <c>-r</c>.
    /// An app with <c>if (await CommandeerAttach.TryRunClientAsync(args)) return;</c> first in <c>Main</c> never gets
    /// here with <c>-r</c>: the client reads those arguments first (<see cref="ClientArguments"/>) and reports their
    /// misuse, so the <c>-r</c> message here is for apps without that line. The checks below run in this order: a
    /// switch misused where it is read (<c>-p</c>, <c>--script</c> after <c>-p</c>, <c>--output</c>), then <c>-r</c>,
    /// a stray <c>--script</c>, <c>--continue</c>, <c>--output</c>, <c>--pid</c> and <c>--timeout</c> without their partner switch.
    /// </summary>
    /// <param name="args">The raw command-line arguments.</param>
    /// <returns>The run to make, or its <see cref="Misuse"/>.</returns>
    public static ProcessArguments Parse(IReadOnlyList<string> args)
    {
        var items = new List<ProcessItem>();
        var continueOnFailure = false;
        var outputJson = false;
        string? running = null;
        string? strayScript = null;
        var pid = false;
        var timeout = false;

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
                    if (!ProcessItem.TryReadScript(file, out var script, out var unreadable))
                        return Misused(unreadable);

                    items.Add(script);
                    i += 2;
                }
                else if (next is null || next.StartsWith('-'))
                    return Misused($"{argument} needs a line or a script: {argument} \"Command(...)\" or {argument} {CommandeerSwitches.Script} <file>.");
                else
                {
                    items.Add(ProcessItem.ForLine(next));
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
            else if (argument == CommandeerSwitches.Output)
            {
                if (next != Json)
                    return Misused($"{CommandeerSwitches.Output} takes one value, {Json}: -p \"Command(...)\" {CommandeerSwitches.Output} {Json}.");

                outputJson = true;
                i++;
            }
            else if (argument == CommandeerSwitches.Pid)
            {
                pid = true;
                i++;
            }
            else if (argument == CommandeerSwitches.Timeout)
            {
                timeout = true;
                i++;
            }
        }

        if (running is not null)
            return Misused(items.Count > 0
                ? $"-p and {running} cannot be used together: -p runs the lines in this new process, {running} in the running app."
                : $"{running} needs 'if (await CommandeerAttach.TryRunClientAsync(args)) return;' first in Main, before the app is built.");
        if (strayScript is not null)
            return Misused($"{CommandeerSwitches.Script} must come straight after -p: -p {CommandeerSwitches.Script} <file>, once per script.");
        if (continueOnFailure && items.Count == 0)
            return Misused($"{CommandeerSwitches.Continue} works only with -p: -p {CommandeerSwitches.Script} <file> {CommandeerSwitches.Continue}.");
        if (outputJson && items.Count == 0)
            return Misused($"{CommandeerSwitches.Output} works only with -p: -p \"Command(...)\" {CommandeerSwitches.Output} {Json}.");
        if (pid)
            return Misused($"{CommandeerSwitches.Pid} works only with -r: -r \"Command(...)\" {CommandeerSwitches.Pid} <pid>.");
        if (timeout)
            return Misused($"{CommandeerSwitches.Timeout} works only with -r: -r \"Command(...)\" {CommandeerSwitches.Timeout} <seconds>.");

        return new ProcessArguments(items, continueOnFailure, outputJson, misuse: null);
    }

    private static ProcessArguments Misused(string message) => new([], continueOnFailure: false, outputJson: false, message);
}
