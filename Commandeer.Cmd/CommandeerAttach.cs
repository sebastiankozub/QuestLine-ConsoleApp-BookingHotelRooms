using Commandeer.Cmd.Attach;

namespace Commandeer.Cmd;

/// <summary>
/// The <c>-r</c> client (design D26, D27): <c>app -r "line"</c> sends lines to the app's running instance over its
/// attach pipe (<see cref="AttachExtensions.EnableAttach"/>) instead of starting a second copy. An app makes it the
/// first line of <c>Main</c>, before anything is built.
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
    /// order, on one connection) or <c>-r --script file</c>, with <c>--continue</c> to send every line and
    /// <c>--pid &lt;pid&gt;</c> to choose an instance when several run. Each reply, one line of the JSON standard, goes to
    /// <see cref="System.Console.Out"/>; the client's own messages go to <see cref="System.Console.Error"/>. On Windows a
    /// process without a console (a WinExe app run from a terminal) attaches to its parent's console first, so the reply
    /// appears there. Nothing of the app is built: no <see cref="Commandeer.Console.CommandeerApp"/>, no services.
    /// </summary>
    /// <param name="args">The process's command-line arguments, as <c>Main</c> got them.</param>
    /// <param name="configure">
    /// Changes the <see cref="AttachOptions"/>, such as <see cref="AttachOptions.AppName"/>, which must match the
    /// running app's; none when null.
    /// </param>
    /// <returns>
    /// True when the client ran (<c>Main</c> returns at once): <see cref="Environment.ExitCode"/> is set to A3's code,
    /// 0, 1, 2 or 70 from the replies, 70 when no instance accepts <c>-r</c> or the connection closes, 64 when the
    /// switches are misused or several instances run without <c>--pid</c>; a <c>Main</c> that returns an <c>int</c>
    /// returns <see cref="Environment.ExitCode"/> then. False, with nothing done, without <c>-r</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    public static async Task<bool> TryRunClientAsync(string[] args, Action<AttachOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!ClientArguments.IsRequested(args))
            return false;

        var (output, error) = ParentConsole.Writers();
        var code = await RunClientAsync(args, configure, output, error);
        Environment.ExitCode = code!.Value;
        return true;
    }

    /// <summary>
    /// <see cref="TryRunClientAsync"/> with the writers given and the exit code returned, so tests can read them. The
    /// order of checks: misused switches first (64, nothing connected), then the instance, then the lines.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="configure">Changes the <see cref="AttachOptions"/>; none when null.</param>
    /// <param name="output">Where each reply line goes.</param>
    /// <param name="error">Where the client's messages go.</param>
    /// <param name="cancellationToken">Cancels the connection and the wait for a reply.</param>
    /// <returns>The exit code; null without <c>-r</c>, when nothing was done.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/>, <paramref name="output"/> or <paramref name="error"/> is null.</exception>
    internal static async Task<int?> RunClientAsync(
        IReadOnlyList<string> args, Action<AttachOptions>? configure, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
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

        return await AttachClient.RunAsync(arguments, options.AppName, output, error, cancellationToken);
    }
}
