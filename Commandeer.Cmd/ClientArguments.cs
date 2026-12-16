using Commandeer.App;
using Commandeer.Console.Core;

namespace Commandeer.Cmd;

/// <summary>
/// Commandeer's switches read from the raw command line for the <c>-r</c> client (design D26, D27): the lines and
/// scripts of <c>-r</c> in order, or a bare <c>-r</c> for the prompt (<see cref="IsPrompt"/>, R3), <c>--continue</c>,
/// <c>--pid</c>, <c>--timeout</c> (<see cref="ReplyTimeout"/>, D34), <c>--app-account</c> (<see cref="AppAccount"/>,
/// D35) and <c>--output json</c> (accepted, the replies are JSON anyway, D29), or the message for exit code 64
/// (<see cref="Misuse"/>), the first misuse left to right. Read only when an <c>-r</c> (<c>--running</c>) is present
/// (<see cref="IsRequested"/>); otherwise <see cref="ProcessArguments"/> reads the command line when the app is built.
/// The app's own <c>--name value</c> arguments are passed over.
/// </summary>
internal sealed class ClientArguments
{
    /// <summary>The only value <c>--output</c> takes (design D29).</summary>
    private const string Json = "json";

    /// <summary>How long the client waits for each reply without <c>--timeout</c> (design D34).</summary>
    internal static readonly TimeSpan DefaultReplyTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The longest <c>--timeout</c> in seconds that a timer can wait: <see cref="Timer"/> takes at most 0xFFFFFFFE ms,
    /// about 49.7 days. A larger value means no limit, like <c>0</c> (design D34).
    /// </summary>
    private const int MaxTimeoutSeconds = (int)(0xFFFFFFFEu / 1000);

    private ClientArguments(
        IReadOnlyList<ProcessItem> items, bool isPrompt, bool continueOnFailure, int? processId, TimeSpan replyTimeout,
        string? appAccount, string? misuse)
    {
        Items = items;
        IsPrompt = isPrompt;
        ContinueOnFailure = continueOnFailure;
        ProcessId = processId;
        ReplyTimeout = replyTimeout;
        AppAccount = appAccount;
        Misuse = misuse;
    }

    /// <summary>The lines and scripts to send, in the order given.</summary>
    public IReadOnlyList<ProcessItem> Items { get; }

    /// <summary>
    /// True for <c>-r</c> alone, without a line or a script: the client opens a prompt that sends each line typed
    /// (<see cref="Attach.AttachPrompt"/>); <see cref="Items"/> is empty then.
    /// </summary>
    public bool IsPrompt { get; }

    /// <summary>
    /// True with <c>--continue</c>: every line is sent and the client exits with the first failure's code.
    /// </summary>
    public bool ContinueOnFailure { get; }

    /// <summary>The instance chosen with <c>--pid</c>; null to find the one instance of the app.</summary>
    public int? ProcessId { get; }

    /// <summary>
    /// How long the client waits for each reply, set with <c>--timeout &lt;seconds&gt;</c>:
    /// <see cref="DefaultReplyTimeout"/> without it, <see cref="Timeout.InfiniteTimeSpan"/> for <c>--timeout 0</c> and for
    /// values above what a timer can wait (about 49.7 days, design D34). The prompt's wait for input between lines is not
    /// bounded.
    /// </summary>
    public TimeSpan ReplyTimeout { get; }

    /// <summary>
    /// The app account given with <c>--app-account &lt;name&gt;</c>, which the client trusts besides its own account and
    /// which wins over <see cref="AttachOptions.AppAccount"/> (design D35); null without the switch.
    /// </summary>
    public string? AppAccount { get; }

    /// <summary>Why the switches are misused, for stderr with exit code 64; null when they are fine.</summary>
    public string? Misuse { get; }

    /// <summary>
    /// True when <paramref name="args"/> holds <c>-r</c> or <c>--running</c>: the client runs, not the app.
    /// </summary>
    /// <param name="args">The raw command-line arguments.</param>
    /// <returns>Whether the client runs.</returns>
    public static bool IsRequested(IReadOnlyList<string> args) => args.Any(CommandeerSwitches.IsRunning);

    /// <summary>
    /// Reads the client's switches from <paramref name="args"/>, left to right; the first misuse found is the one
    /// reported, at the argument where it becomes certain, so <c>-p X() -r Y() --output xml</c> names <c>-p</c> with
    /// <c>-r</c> and <c>-r -r A() --output xml</c> names the bare <c>-r</c>. Each <c>-r</c> takes a line (an argument
    /// that does not start with <c>-</c>) or <c>--script</c> with a file that exists, read whole here
    /// (<see cref="ProcessItem.TryReadScript"/>); an <c>-r</c> with neither, when it is the only <c>-r</c>, is the prompt
    /// (<see cref="IsPrompt"/>). Misuse: one of Commandeer's switches written with <c>=</c>, also right after an
    /// <c>-r</c> (<see cref="CommandeerSwitches.EqualsMisuse"/>, design D34), a bare <c>-r</c> next to another
    /// <c>-r</c> (found at the second of the two),
    /// <c>--continue</c> with the prompt (found at the later of the two), a missing script or one that cannot be read,
    /// <c>--script</c> without a file or not straight after an <c>-r</c>, <c>-p</c> anywhere, <c>--output</c> not
    /// followed by exactly <c>json</c>, <c>--pid</c> not followed by a process id, <c>--timeout</c> not followed by a
    /// whole number of seconds, 0 or more, and <c>--app-account</c> not followed by a name (an argument that is not
    /// blank and does not start with <c>-</c>).
    /// </summary>
    /// <param name="args">The raw command-line arguments, with at least one <c>-r</c>.</param>
    /// <returns>The lines to send or the prompt, or the <see cref="Misuse"/>.</returns>
    public static ClientArguments Parse(IReadOnlyList<string> args)
    {
        var running = args.FirstOrDefault(CommandeerSwitches.IsRunning) ?? CommandeerSwitches.Running[0];
        var items = new List<ProcessItem>();
        var bare = false;
        var continueOnFailure = false;
        int? processId = null;
        var replyTimeout = DefaultReplyTimeout;
        string? appAccount = null;

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            var next = i + 1 < args.Count ? args[i + 1] : null;

            if (CommandeerSwitches.EqualsMisuse(argument) is { } equals)
                return Misused(equals);

            if (CommandeerSwitches.IsRunning(argument))
            {
                // the '=' form right after -r names the real fix, not the prompt
                if (next is not null && CommandeerSwitches.EqualsMisuse(next) is { } nextEquals)
                    return Misused(nextEquals);

                var isBare = next != CommandeerSwitches.Script && (next is null || next.StartsWith('-'));

                // a bare -r is the prompt only when it is the only -r: next to lines it has no defined place
                if (bare || (isBare && items.Count > 0))
                    return Misused(BareMisuse(running));
                if (isBare && continueOnFailure)
                    return Misused(ContinueMisuse(running));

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
                    bare = true;
                else
                {
                    items.Add(ProcessItem.ForLine(next));
                    i++;
                }
            }
            else if (CommandeerSwitches.IsProcess(argument))
                return Misused($"{argument} and {running} cannot be used together: {argument} runs the lines in a new process, {running} in the running app.");
            else if (argument == CommandeerSwitches.Script)
                return Misused($"{CommandeerSwitches.Script} must come straight after {running}: {running} {CommandeerSwitches.Script} <file>, once per script.");
            else if (argument == CommandeerSwitches.Continue)
            {
                if (bare)
                    return Misused(ContinueMisuse(running));
                continueOnFailure = true;
            }
            else if (argument == CommandeerSwitches.Output)
            {
                if (next != Json)
                    return Misused($"{CommandeerSwitches.Output} takes one value, {Json}; the replies of {running} are always JSON.");
                i++;
            }
            else if (argument == CommandeerSwitches.Pid)
            {
                if (!int.TryParse(next, System.Globalization.NumberStyles.None, null, out var pid) || pid <= 0)
                    return Misused($"{CommandeerSwitches.Pid} takes a process id: {running} \"Command(...)\" {CommandeerSwitches.Pid} <pid>.");

                processId = pid;
                i++;
            }
            else if (argument == CommandeerSwitches.Timeout)
            {
                if (!int.TryParse(next, System.Globalization.NumberStyles.None, null, out var seconds))
                    return Misused($"{CommandeerSwitches.Timeout} takes a whole number of seconds, 0 for no limit: {running} \"Command(...)\" {CommandeerSwitches.Timeout} <seconds>.");

                replyTimeout = seconds is 0 or > MaxTimeoutSeconds ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(seconds);
                i++;
            }
            else if (argument == CommandeerSwitches.AppAccount)
            {
                if (string.IsNullOrWhiteSpace(next) || next.StartsWith('-'))
                    return Misused($"{CommandeerSwitches.AppAccount} takes an account name: {running} \"Command(...)\" {CommandeerSwitches.AppAccount} <name>.");

                appAccount = next;
                i++;
            }
        }

        return new ClientArguments(items, isPrompt: bare, continueOnFailure, processId, replyTimeout, appAccount, misuse: null);
    }

    /// <summary>The misuse of a bare <c>-r</c> next to another <c>-r</c>, with or without a line.</summary>
    /// <param name="running">The spelling of <c>-r</c> on the command line.</param>
    /// <returns>The message for stderr.</returns>
    private static string BareMisuse(string running) =>
        $"{running} needs a line or a script: {running} \"Command(...)\" or {running} {CommandeerSwitches.Script} <file>; " +
        $"{running} alone opens a prompt.";

    /// <summary>The misuse of <c>--continue</c> with the prompt (a bare <c>-r</c>).</summary>
    /// <param name="running">The spelling of <c>-r</c> on the command line.</param>
    /// <returns>The message for stderr.</returns>
    private static string ContinueMisuse(string running) =>
        $"{CommandeerSwitches.Continue} works only with lines or a script: {running} \"Command(...)\" {CommandeerSwitches.Continue} " +
        $"or {running} {CommandeerSwitches.Script} <file> {CommandeerSwitches.Continue}; a failure does not end the prompt of " +
        $"{running} alone.";

    /// <summary>The arguments of a misuse: no lines, and the message <see cref="CommandeerAttach"/> writes to stderr
    /// before it exits with 64.</summary>
    /// <param name="message">The message that names the misuse.</param>
    /// <returns>Arguments whose misuse is <paramref name="message"/>.</returns>
    private static ClientArguments Misused(string message) =>
        new([], isPrompt: false, continueOnFailure: false, processId: null, DefaultReplyTimeout, appAccount: null, message);
}
