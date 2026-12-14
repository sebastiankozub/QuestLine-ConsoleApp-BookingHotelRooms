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
internal sealed record HostedSession(
    ICommandSession Session,
    IServiceProvider Services,
    SynchronizationContext? Context,
    ConsoleCommands Commands,
    RunMode Mode,
    Func<Func<Task<SessionOutcome>>, CancellationToken, Task<SessionOutcome>> RunElsewhere);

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
    void Check(ConsoleCommands commands);

    /// <summary>
    /// Starts what the hook runs next to <paramref name="hosted"/>'s session. What it returns is disposed when the
    /// session closes (<c>Exit()</c>, <see cref="ICommandSession.CloseAsync"/>) or is disposed.
    /// </summary>
    /// <param name="hosted">The session and what a server in front of it needs.</param>
    /// <returns>What to stop with the session, or null when the hook started nothing.</returns>
    Task<IAsyncDisposable?> StartAsync(HostedSession hosted);
}
