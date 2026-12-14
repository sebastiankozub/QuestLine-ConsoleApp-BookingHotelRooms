namespace Commandeer.Console.Core;

/// <summary>
/// What a session hook gets when <see cref="CommandeerApp"/> has built a session for the prompt or an embedded host:
/// the session and what a server in front of it needs, such as <c>Commandeer.Cmd</c>'s attach pipe (design D26, D30).
/// Never built for a <c>-p</c> run.
/// </summary>
/// <param name="Session">The host's own session; lines from a hook's server run through it.</param>
/// <param name="Services">The app's root services, for example its <c>ILoggerFactory</c>.</param>
/// <param name="Context">
/// The <see cref="SynchronizationContext"/> current when the session was built (a form's UI thread), or null when
/// there was none (the console prompt).
/// </param>
/// <param name="Commands">The app's commands with their aliases, the built-in ones included.</param>
/// <param name="Mode">How the app was started: <see cref="RunMode.Prompt"/> or <see cref="RunMode.Embedded"/>.</param>
/// <param name="RunElsewhere">
/// Runs a line that did not come from the host's own input, given as the function that runs it, and returns its
/// outcome. The console host runs it between its own lines: never between a typed line's outcome and the prompt after
/// it, and writes its prompt again after it (design D30); the token cancels the wait for that turn. An embedded host
/// just runs it.
/// </param>
/// <param name="ExecuteInTurn">
/// Runs a line through <paramref name="Session"/> when its turn comes, as
/// <see cref="CommandSession.ExecuteAsync(string, Func{bool}, CancellationToken, CancellationToken)"/>: the line, the
/// start check called once the turn is the line's (false drops it, as cancelled), the token that bounds only the wait for
/// the line already running (a form's async handler, an embedded host's own line), and the line's token (design D34).
/// </param>
internal sealed record HostedSession(
    ICommandSession Session,
    IServiceProvider Services,
    SynchronizationContext? Context,
    ConsoleCommands Commands,
    RunMode Mode,
    Func<Func<Task<SessionOutcome>>, CancellationToken, Task<SessionOutcome>> RunElsewhere,
    Func<string, Func<bool>, CancellationToken, CancellationToken, Task<SessionOutcome>> ExecuteInTurn);

/// <summary>
/// A seam for a package above Console (<see cref="CommandeerApp.AddSessionHook"/>): checked when the app is built,
/// before any <see cref="CommandeerApp.OnStart"/> action, and started with each session built for the prompt or an
/// embedded host. <c>Commandeer.Cmd</c> starts the attach pipe through it (design D26, D30).
/// </summary>
internal interface ISessionHook
{
    /// <summary>Checks the hook's declarations against the app's commands, so bad ones stop the app before it starts.</summary>
    /// <param name="commands">The app's commands, the built-in ones included.</param>
    /// <exception cref="InvalidOperationException">A declaration does not fit the app's commands.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A declared limit is out of its range.</exception>
    void Check(ConsoleCommands commands);

    /// <summary>
    /// Starts what the hook runs next to <paramref name="hosted"/>'s session. What it returns is disposed when the
    /// session closes (<c>Exit()</c>, <see cref="ICommandSession.CloseAsync"/>) or is disposed.
    /// </summary>
    /// <param name="hosted">The session and what a server in front of it needs.</param>
    /// <returns>What to stop with the session, or null when the hook started nothing.</returns>
    Task<IAsyncDisposable?> StartAsync(HostedSession hosted);
}
