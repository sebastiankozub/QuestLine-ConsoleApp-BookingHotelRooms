namespace Commandeer.Console.Core;

/// <summary>
/// Where Ctrl+C reaches a host (design D37): the console host (<see cref="ConsoleHost"/>), a <c>-p</c> run and the
/// <c>-r</c> client listen to <see cref="Interrupted"/>. The default is <see cref="ConsoleInterruptSource"/>; tests raise
/// the event themselves, so the seam runs on every CI job.
/// </summary>
internal interface IInterruptSource : IDisposable
{
    /// <summary>
    /// Raised for each Ctrl+C, on a thread of the source's own, while the process's default handling (ending it) is
    /// held back. A handler must be quick and must not block.
    /// </summary>
    event EventHandler? Interrupted;
}
