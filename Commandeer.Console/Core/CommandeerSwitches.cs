namespace Commandeer.Console.Core;

/// <summary>
/// The command-line switches Commandeer owns (<c>-p</c>, <c>-r</c>, <c>--script</c> and the rest, design 6.3), shared by
/// <see cref="CommandeerApp.CreateBuilder"/>, which leaves them out of the app's arguments, and <c>Commandeer.Cmd</c>,
/// which parses them.
/// </summary>
internal static class CommandeerSwitches
{
    /// <summary>Runs lines in this new process: <c>-p "line"</c> or <c>-p --script file</c>.</summary>
    public static readonly string[] Process = ["-p", "--process"];

    /// <summary>Runs lines in the running instance, over the attach pipe (R2).</summary>
    public static readonly string[] Running = ["-r", "--running"];

    /// <summary>Reads the lines from a file; follows <c>-p</c> (or <c>-r</c>).</summary>
    public const string Script = "--script";

    /// <summary>Runs every line instead of stopping at the first failure.</summary>
    public const string Continue = "--continue";

    /// <summary>The output format of a run (A9).</summary>
    public const string Output = "--output";

    /// <summary>Picks one running instance (R2).</summary>
    public const string Pid = "--pid";

    /// <summary>How long the <c>-r</c> client waits for each reply, in seconds; <c>0</c> for no limit (design D34).</summary>
    public const string Timeout = "--timeout";

    /// <summary>True for <c>-p</c> and <c>--process</c>.</summary>
    /// <param name="argument">One command-line argument.</param>
    /// <returns>Whether it asks for a <c>-p</c> run.</returns>
    public static bool IsProcess(string argument) => Process.Contains(argument);

    /// <summary>True for <c>-r</c> and <c>--running</c>.</summary>
    /// <param name="argument">One command-line argument.</param>
    /// <returns>Whether it asks for a run in the running instance.</returns>
    public static bool IsRunning(string argument) => Running.Contains(argument);

    /// <summary>
    /// The arguments without Commandeer's switches and their values, so the app's <c>--name value</c> pairs read as if
    /// the switches were not there. <c>--script</c>, <c>--output</c>, <c>--pid</c> and <c>--timeout</c> always take the next
    /// argument; <c>-p</c> and <c>-r</c> take it when it is a line (does not start with <c>-</c>); <c>--continue</c> takes
    /// none.
    /// </summary>
    /// <param name="args">The process's command-line arguments.</param>
    /// <returns>The app's own arguments, in order.</returns>
    public static string[] RemoveFrom(IReadOnlyList<string> args)
    {
        var kept = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];

            if (argument is Script or Output or Pid or Timeout)
                i++;
            else if (IsProcess(argument) || IsRunning(argument))
            {
                if (i + 1 < args.Count && !args[i + 1].StartsWith('-'))
                    i++;
            }
            else if (argument != Continue)
                kept.Add(argument);
        }

        return [.. kept];
    }
}
