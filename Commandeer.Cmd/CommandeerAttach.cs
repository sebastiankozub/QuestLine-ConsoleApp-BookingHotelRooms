using Commandeer.Cmd.Attach;

namespace Commandeer.Cmd;

/// <summary>
/// The <c>-r</c> client (design D26, D27): <c>app -r "line"</c> sends lines to the app's running instance over its
/// attach pipe (<see cref="AttachExtensions.EnableAttach"/>) instead of starting a second copy, and <c>app -r</c> alone
/// opens a prompt in this window that drives it. An app makes it the first line of <c>Main</c>, before anything is
/// built.
/// </summary>
/// <example>
/// <code>
/// if (await CommandeerAttach.TryRunClientAsync(args)) return;
/// var app = CommandeerApp.CreateBuilder(args);
/// </code>
/// </example>
public static class CommandeerAttach
{
    /// <summary>
    /// Runs the client when <paramref name="args"/> holds <c>-r</c> (<c>--running</c>): <c>-r "line"</c> (repeated, in
    /// order, on one connection) or <c>-r --script file</c>, with <c>--continue</c> to send every line, or <c>-r</c> alone
    /// for a prompt <c>&lt;app&gt;[&lt;pid&gt;]&gt; </c> that sends each line typed until <c>Exit()</c> or the end of input;
    /// <c>--pid &lt;pid&gt;</c> chooses an instance when several run, and <c>--timeout &lt;seconds&gt;</c> bounds the wait for
    /// each reply (60 s by default, <c>0</c> for no limit). A script is read whole before anything is sent. Each reply, one line of the JSON standard, goes to
    /// <see cref="System.Console.Out"/>; the client's own messages go to <see cref="System.Console.Error"/>; the prompt
    /// reads <see cref="System.Console.In"/>. On Windows a process without a console (a WinExe app run from a terminal)
    /// attaches to its parent's console first, so the reply appears there and the prompt reads its input there. Nothing of
    /// the app is built: no <see cref="Commandeer.Console.CommandeerApp"/>, no services.
    /// </summary>
    /// <param name="args">The process's command-line arguments, as <c>Main</c> got them.</param>
    /// <param name="configure">
    /// Changes the <see cref="AttachOptions"/>, such as <see cref="AttachOptions.AppName"/>, which must match the
    /// running app's; none when null.
    /// </param>
    /// <returns>
    /// True when the client ran (<c>Main</c> returns at once): <see cref="Environment.ExitCode"/> is set to A3's code,
    /// 0, 1, 2 or 70 from the replies (0 when the prompt ends, whatever its lines did), 70 when no instance accepts
    /// <c>-r</c>, the instance is busy (it did not accept within 5 s), a reply does not come within <c>--timeout</c> or
    /// the connection closes (with <c>--continue</c> after a failed line, that line's code), 64 when the switches are
    /// misused (a script that cannot be read included) or several instances run without <c>--pid</c>; a <c>Main</c> that
    /// returns an <c>int</c> returns <see cref="Environment.ExitCode"/> then. False, with nothing done, without <c>-r</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    public static async Task<bool> TryRunClientAsync(string[] args, Action<AttachOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!ClientArguments.IsRequested(args))
            return false;

        var (input, output, error) = ParentConsole.Streams();
        var code = await RunClientAsync(args, configure, input, output, error);
        Environment.ExitCode = code!.Value;
        return true;
    }

    /// <summary>
    /// <see cref="TryRunClientAsync"/> with the input and writers given and the exit code returned, so tests can pass and
    /// read them. The order of checks: misused switches first (64, nothing connected), then the instance, then the lines
    /// or the prompt (<see cref="ClientArguments.IsPrompt"/>).
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="configure">Changes the <see cref="AttachOptions"/>; none when null.</param>
    /// <param name="input">Where the prompt reads its lines; not read for <c>-r "line"</c> or <c>-r --script</c>.</param>
    /// <param name="output">Where each reply line goes.</param>
    /// <param name="error">Where the client's messages go.</param>
    /// <param name="cancellationToken">Cancels the connection, the read of input and the wait for a reply.</param>
    /// <returns>The exit code; null without <c>-r</c>, when nothing was done.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="args"/>, <paramref name="input"/>, <paramref name="output"/> or <paramref name="error"/> is null.
    /// </exception>
    internal static async Task<int?> RunClientAsync(
        IReadOnlyList<string> args, Action<AttachOptions>? configure, TextReader input, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (!ClientArguments.IsRequested(args))
            return null;

        var arguments = ClientArguments.Parse(args);
        if (arguments.Misuse is not null)
        {
            await error.WriteLineAsync(arguments.Misuse);
            await error.FlushAsync();
            return ExitCodes.Usage;
        }

        var options = new AttachOptions();
        configure?.Invoke(options);

        return arguments.IsPrompt
            ? await AttachPrompt.RunAsync(arguments, options.AppName, input, output, error, cancellationToken)
            : await AttachClient.RunAsync(arguments, options.AppName, output, error, cancellationToken);
    }
}
