namespace Commandeer.Cmd.Attach;

/// <summary>
/// A running instance of an app as the <c>-r</c> client found it (<see cref="AttachEndpoint.Find"/>): its process id
/// and the endpoint it was found at, which the client connects to and checks again
/// (<see cref="AttachEndpoint.Exists(AttachInstance)"/>), so a stale socket of the same pid in another folder never
/// stands in for it (F21).
/// </summary>
/// <param name="AppName">The app's name (<see cref="AttachOptions.AppName"/>).</param>
/// <param name="ProcessId">The instance's process id.</param>
/// <param name="Endpoint">
/// The pipe name on Windows (<see cref="AttachEndpoint.PipeName"/>); on Linux the socket path, in the user's own folder
/// or in the app account's (<see cref="AttachAccount.SocketFolder"/>).
/// </param>
internal sealed record AttachInstance(string AppName, int ProcessId, string Endpoint)
{
    /// <summary>
    /// The instance of an app at its endpoint for this user (<see cref="AttachEndpoint.Describe"/>), for callers that
    /// name the pid without listing the instances.
    /// </summary>
    /// <param name="appName">The app's name.</param>
    /// <param name="processId">The process id of the running app.</param>
    /// <returns>The instance at the pipe name, or at the socket path in the user's own folder.</returns>
    public static AttachInstance Of(string appName, int processId) =>
        new(appName, processId, AttachEndpoint.Describe(appName, processId));
}
