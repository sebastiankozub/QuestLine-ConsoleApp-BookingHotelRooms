namespace Commandeer.App;

/// <summary>
/// The command-line switches Commandeer owns (<c>-p</c>, <c>-r</c>, <c>--script</c> and the rest, design 6.3), shared by
/// <see cref="AppBuilder"/> (<see cref="AppBuilder.Create"/> and Console's <c>CommandeerApp.CreateBuilder</c>), which
/// leaves them out of the app's arguments, and <c>Commandeer.Cmd</c>, which parses them.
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

    /// <summary>
    /// The account of the app that the <c>-r</c> client also trusts besides its own, such as <c>IIS AppPool\orders</c> on
    /// Windows or <c>orders</c> on Linux (R11, design D35).
    /// </summary>
    public const string AppAccount = "--app-account";

    /// <summary>
    /// The switches that take their value in the next argument: <c>-p</c> and <c>-r</c> (a line), <c>--script</c>,
    /// <c>--output</c>, <c>--pid</c>, <c>--timeout</c> and <c>--app-account</c>, each spelling. <see cref="Continue"/>
    /// takes none.
    /// </summary>
    private static readonly string[] WithValue = [.. Process, .. Running, Script, Output, Pid, Timeout, AppAccount];

    /// <summary>True for <c>-p</c> and <c>--process</c>.</summary>
    /// <param name="argument">One command-line argument.</param>
    /// <returns>Whether it asks for a <c>-p</c> run.</returns>
    public static bool IsProcess(string argument) => Process.Contains(argument);

    /// <summary>True for <c>-r</c> and <c>--running</c>.</summary>
    /// <param name="argument">One command-line argument.</param>
    /// <returns>Whether it asks for a run in the running instance.</returns>
    public static bool IsRunning(string argument) => Running.Contains(argument);

    /// <summary>
    /// Recognises one of Commandeer's switches written with <c>=</c> (<c>--script=f.cmdr</c>, <c>-p=A()</c>), which is
    /// not accepted: the switches take their value in the next argument (design D34). The switch before the first
    /// <c>=</c> is matched exactly, so the app's own <c>--name=value</c> arguments and other spellings are not
    /// Commandeer's. Used by <c>Commandeer.Cmd</c>'s <c>ProcessArguments</c> and <c>ClientArguments</c> to report the
    /// misuse with exit code 64, and by <see cref="RemoveFrom"/> to keep it out of the app's arguments.
    /// </summary>
    /// <param name="argument">One command-line argument.</param>
    /// <returns>
    /// <c>&lt;switch&gt; takes its value after a space: write '&lt;switch&gt; &lt;value&gt;', not
    /// '&lt;switch&gt;=&lt;value&gt;'.</c>, <c>--continue takes no value.</c> for <c>--continue=...</c>, or null when
    /// <paramref name="argument"/> is not one of Commandeer's switches written with <c>=</c>.
    /// </returns>
    public static string? EqualsMisuse(string argument)
    {
        var separator = argument.IndexOf('=');
        if (separator < 0)
            return null;

        var name = argument[..separator];
        var value = argument[(separator + 1)..];

        if (name == Continue)
            return $"{Continue} takes no value.";
        if (WithValue.Contains(name))
            return $"{name} takes its value after a space: write '{name} {value}', not '{argument}'.";

        return null;
    }

    /// <summary>
    /// The arguments without Commandeer's switches and their values, so the app's <c>--name value</c> pairs read as if
    /// the switches were not there. <c>--script</c>, <c>--output</c>, <c>--pid</c>, <c>--timeout</c> and
    /// <c>--app-account</c> always take the next argument; <c>-p</c> and <c>-r</c> take it when it is a line (does not
    /// start with <c>-</c>); <c>--continue</c> takes none. A switch written with <c>=</c> (<see cref="EqualsMisuse"/>)
    /// is left out too, so it never reaches the app's configuration (and <c>-p=A()</c> does not make the configuration
    /// throw); the run reports it as misuse.
    /// </summary>
    /// <param name="args">The process's command-line arguments.</param>
    /// <returns>The app's own arguments, in order.</returns>
    public static string[] RemoveFrom(IReadOnlyList<string> args)
    {
        var kept = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];

            if (argument is Script or Output or Pid or Timeout or AppAccount)
                i++;
            else if (IsProcess(argument) || IsRunning(argument))
            {
                if (i + 1 < args.Count && !args[i + 1].StartsWith('-'))
                    i++;
            }
            else if (argument != Continue && EqualsMisuse(argument) is null)
                kept.Add(argument);
        }

        return [.. kept];
    }
}
