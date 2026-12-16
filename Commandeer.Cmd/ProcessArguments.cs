using Commandeer.App;
using Commandeer.Console;
using Commandeer.Console.Core;

namespace Commandeer.Cmd;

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
    /// Reads Commandeer's switches from <paramref name="args"/>. Each <c>-p</c> takes a line (an argument that does not
    /// start with <c>-</c>) or <c>--script</c> with a file that exists, read whole here
    /// (<see cref="ProcessItem.TryReadScript"/>). Misuse: one of Commandeer's switches written with <c>=</c>
    /// (<see cref="CommandeerSwitches.EqualsMisuse"/>, design D34), <c>-p</c> without either, a missing script, one
    /// that cannot be read, a <c>--script</c> that does not come straight after a <c>-p</c> (with or without other
    /// <c>-p</c> items), <c>--continue</c> without <c>-p</c>, <c>--output</c> not followed by exactly <c>json</c>
    /// (another value, a switch or nothing) or given without <c>-p</c>, <c>-r</c> at all, and <c>--pid</c>,
    /// <c>--timeout</c> or <c>--app-account</c> without <c>-r</c>. An app with <c>if (await
    /// CommandeerAttach.TryRunClientAsync(args)) return;</c> first in <c>Main</c> never gets here with <c>-r</c>: the
    /// client reads those arguments first (<see cref="ClientArguments"/>) and reports their misuse, so the <c>-r</c>
    /// message here is for apps without that line. The checks below run in this order: a switch misused where it is
    /// read (a switch written with <c>=</c>, also right after <c>-p</c>; <c>-p</c>, <c>--script</c> after <c>-p</c>,
    /// <c>--output</c>), then <c>-r</c>, a stray <c>--script</c>, <c>--continue</c>, <c>--output</c>, <c>--pid</c>,
    /// <c>--timeout</c> and <c>--app-account</c> without their partner switch. The values read for a switch (the line
    /// after <c>-p</c>, the file after <c>--script</c>) are not checked as switches.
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
        var appAccount = false;

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            var next = i + 1 < args.Count ? args[i + 1] : null;

            if (CommandeerSwitches.EqualsMisuse(argument) is { } equals)
                return Misused(equals);

            if (CommandeerSwitches.IsProcess(argument))
            {
                // the '=' form right after -p names the real fix, not the missing line
                if (next is not null && CommandeerSwitches.EqualsMisuse(next) is { } nextEquals)
                    return Misused(nextEquals);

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
            else if (argument == CommandeerSwitches.AppAccount)
            {
                appAccount = true;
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
        if (appAccount)
            return Misused($"{CommandeerSwitches.AppAccount} works only with -r: -r \"Command(...)\" {CommandeerSwitches.AppAccount} <name>.");

        return new ProcessArguments(items, continueOnFailure, outputJson, misuse: null);
    }

    private static ProcessArguments Misused(string message) => new([], continueOnFailure: false, outputJson: false, message);
}
