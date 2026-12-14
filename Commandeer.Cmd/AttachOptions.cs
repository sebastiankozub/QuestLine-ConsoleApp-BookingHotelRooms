using System.Reflection;

namespace Commandeer.Cmd;

/// <summary>
/// Settings of the attach pipe that <see cref="AttachExtensions.EnableAttach"/> turns on: for now the app's name,
/// which names the pipe <c>commandeer.&lt;app&gt;.&lt;pid&gt;</c> (a socket <c>&lt;app&gt;.&lt;pid&gt;.sock</c> on Linux)
/// (design 6.10, D30). Set only in code, through <c>app.EnableAttach(o =&gt; ...)</c>.
/// </summary>
public sealed class AttachOptions
{
    /// <summary>
    /// The name a client finds the running app by. Defaults to the entry assembly's name, such as
    /// <c>ConsoleBookingApp</c>; it may not be empty or hold a path separator.
    /// </summary>
    public string AppName { get; set; } = Assembly.GetEntryAssembly()?.GetName().Name ?? "app";
}
