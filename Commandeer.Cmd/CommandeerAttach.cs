using Commandeer.App;
using Commandeer.Cmd.Attach;
using Commandeer.Console.Core;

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
    /// order, on one connection) or <c>-r --script file</c>, with <c>--continue</c> to send every line, or <c>-r</c>
    /// alone for a prompt <c>&lt;app&gt;[&lt;pid&gt;]&gt; </c> that sends each line typed until <c>Exit()</c> or the
    /// end of input; <c>--pid &lt;pid&gt;</c> chooses an instance when several run, <c>--timeout &lt;seconds&gt;</c>
    /// bounds the wait for each reply (60 s by default, <c>0</c> for no limit), and <c>--app-account &lt;name&gt;</c>
    /// (or <see cref="AttachOptions.AppAccount"/>, which the switch overrides) names the account of an app that runs
    /// under another account, whose pipe the client then trusts too. A script is read whole before anything is sent.
    /// Each reply, one line of the JSON standard, goes to <see cref="System.Console.Out"/>; the client's own messages
    /// go to <see cref="System.Console.Error"/>; the prompt reads <see cref="System.Console.In"/>. On Windows a process
    /// without a console (a WinExe app run from a terminal) attaches to its parent's console first for what it is
    /// missing, so the reply appears there and the prompt (only the prompt) reads its input there. Nothing of the app
    /// is built: no <see cref="Commandeer.Console.CommandeerApp"/>, no services.
    /// </summary>
    /// <param name="args">The process's command-line arguments, as <c>Main</c> got them.</param>
    /// <param name="configure">
    /// Changes the <see cref="AttachOptions"/>, such as <see cref="AttachOptions.AppName"/>, which must match the
    /// running app's, or <see cref="AttachOptions.AppAccount"/>; none when null.
    /// </param>
    /// <returns>
    /// True when the client ran (<c>Main</c> returns at once): <see cref="Environment.ExitCode"/> is set to A3's code,
    /// 0, 1, 2 or 70 from the replies (0 when the prompt ends, whatever its lines did), 70 when no instance accepts
    /// <c>-r</c>, the instance is busy (it did not accept within 5 s), a reply does not come within <c>--timeout</c> or
    /// the connection closes (with <c>--continue</c> after a failed line, that line's code), 130 when Ctrl+C stopped the
    /// client (lines and prompt alike; a line already sent runs on in the app), 64 when the switches are
    /// misused (a script that cannot be read included), the app account names no account the system knows or one that
    /// is not a user or service account (a group), or several instances run without <c>--pid</c>; a <c>Main</c> that
    /// returns an <c>int</c> returns <see cref="Environment.ExitCode"/> then. False, with nothing done, without <c>-r</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    public static async Task<bool> TryRunClientAsync(string[] args, Action<AttachOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!ClientArguments.IsRequested(args))
            return false;

        // only the prompt reads input, so only the prompt may attach for it (a misuse is never the prompt)
        var arguments = ClientArguments.Parse(args);
        var (input, output, error) = ParentConsole.Streams(arguments.IsPrompt);

        // Ctrl+C stops waiting and exits 130; a line already sent runs on in the app (D37)
        using var interrupts = new ConsoleInterruptSource();
        using var interrupt = new InterruptToken(interrupts);
        Environment.ExitCode = await RunClientAsync(arguments, configure, input, output, error, interrupt.Token);
        return true;
    }

    /// <summary>
    /// The arguments without Commandeer's own switches (<c>-p</c>/<c>--process</c>, <c>-r</c>/<c>--running</c>,
    /// <c>--script</c>, <c>--continue</c>, <c>--output</c>, <c>--pid</c>, <c>--timeout</c>, <c>--app-account</c>), their
    /// values and their forms written with <c>=</c>, for an app that hands <c>args</c> to another builder, such as a
    /// generic host's or ASP.NET's <c>CreateBuilder</c>. That builder's command-line configuration would otherwise read
    /// <c>--pid 42</c> as a stray key, let <c>--continue</c> swallow the next argument and throw a
    /// <see cref="FormatException"/> for <c>-p=A()</c> (R0); <see cref="Commandeer.Console.CommandeerApp"/> leaves out
    /// the same switches, and the app's own arguments are kept.
    /// </summary>
    /// <param name="args">The process's command-line arguments, as <c>Main</c> got them; not changed.</param>
    /// <returns>A new array with the app's own arguments, in order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
    /// <example>
    /// <code>
    /// var builder = WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args));
    /// </code>
    /// </example>
    public static string[] WithoutOwnArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        return CommandeerSwitches.RemoveFrom(args);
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
    /// <param name="cancellationToken">
    /// Cancels the connection, the read of input and the wait for a reply, as Ctrl+C does: the exit code is then 130.
    /// </param>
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

        return await RunClientAsync(ClientArguments.Parse(args), configure, input, output, error, cancellationToken);
    }

    /// <summary>
    /// Runs the client with switches <see cref="ClientArguments.Parse"/> has read, so <see cref="TryRunClientAsync"/>
    /// reads them once and chooses the console streams (<see cref="ParentConsole.Streams"/>) by
    /// <see cref="ClientArguments.IsPrompt"/> first. Misused switches give 64 before anything is connected, and so does
    /// an app account (<c>--app-account</c>, else <see cref="AttachOptions.AppAccount"/> when it is not blank) the
    /// system does not know or that is not a user or service account (design D35, F21).
    /// </summary>
    /// <param name="arguments">The client's switches, possibly with their <see cref="ClientArguments.Misuse"/>.</param>
    /// <param name="configure">Changes the <see cref="AttachOptions"/>; none when null.</param>
    /// <param name="input">Where the prompt reads its lines; not read for <c>-r "line"</c> or <c>-r --script</c>.</param>
    /// <param name="output">Where each reply line goes.</param>
    /// <param name="error">Where the client's messages go.</param>
    /// <param name="cancellationToken">
    /// Cancels the connection, the read of input and the wait for a reply, as Ctrl+C does: the exit code is then
    /// <see cref="ExitCodes.Interrupted"/>.
    /// </param>
    /// <returns>The exit code.</returns>
    private static async Task<int> RunClientAsync(
        ClientArguments arguments, Action<AttachOptions>? configure, TextReader input, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        if (arguments.Misuse is not null)
        {
            await error.WriteLineAsync(arguments.Misuse);
            await error.FlushAsync();
            return ExitCodes.Usage;
        }

        var options = new AttachOptions();
        configure?.Invoke(options);

        // the switch wins over the option, and a blank option (bound from empty configuration) is none; a name the
        // system does not know, or a group, is a usage error, before anything is listed (D35, F21)
        AttachAccount? appAccount = null;
        var optionAccount = string.IsNullOrWhiteSpace(options.AppAccount) ? null : options.AppAccount;
        if ((arguments.AppAccount ?? optionAccount) is { } accountName)
        {
            appAccount = AttachEndpoint.ResolveAccount(accountName, out var notAnAccount);
            if (appAccount is null)
            {
                var givenTo = arguments.AppAccount is not null ? CommandeerSwitches.AppAccount : "AttachOptions.AppAccount";
                var message = notAnAccount
                    ? $"'{accountName}' given to {givenTo} is not a user or service account."
                    : $"Unknown account '{accountName}' given to {givenTo}.";
                return await AttachClient.FailAsync(error, message, ExitCodes.Usage);
            }
        }

        try
        {
            return arguments.IsPrompt
                ? await AttachPrompt.RunAsync(arguments, options.AppName, appAccount, input, output, error, cancellationToken)
                : await AttachClient.RunAsync(arguments, options.AppName, appAccount, output, error, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C: the client stops waiting with nothing more on stdout; a line it sent runs on in the app (D37)
            return ExitCodes.Interrupted;
        }
    }
}
