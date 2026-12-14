namespace Commandeer.Console;

/// <summary>
/// How the app was started, registered as a singleton in the app's services before the <see cref="CommandeerApp.OnStart"/>
/// actions run. An app reads it to keep text meant for a person at the prompt, such as a banner, out of other runs.
/// </summary>
/// <remarks>
/// <see cref="CommandeerApp.RunAsync"/> registers <see cref="Prompt"/>, <see cref="CommandeerApp.BuildSessionAsync"/>
/// registers <see cref="Embedded"/>, and <c>RunOrProcessAsync</c> from <c>Commandeer.Cmd</c> registers
/// <see cref="Process"/> for a <c>-p</c> run and <see cref="Prompt"/> otherwise.
/// </remarks>
public enum RunMode
{
    /// <summary>The interactive prompt: lines are read from <see cref="CommandeerApp.Input"/> until the user leaves.</summary>
    Prompt,

    /// <summary>A <c>-p</c> run: the lines given on the command line (or in a script) run in this process, then it exits.</summary>
    Process,

    /// <summary>The app hosts the session itself, such as a form, through <see cref="CommandeerApp.BuildSessionAsync"/>.</summary>
    Embedded,
}
