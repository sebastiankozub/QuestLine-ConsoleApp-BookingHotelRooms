using System.Reflection;

namespace Commandeer.Cmd;

/// <summary>
/// Settings of the attach pipe that <see cref="AttachExtensions.EnableAttach"/> turns on: the app's name, which names
/// the pipe <c>commandeer.&lt;app&gt;.&lt;pid&gt;</c> (a socket <c>&lt;app&gt;.&lt;pid&gt;.sock</c> on Linux), the
/// operators group it also admits, and its limits (design 6.10, 6.13, D30, D31). Set only in code, through
/// <c>app.EnableAttach(o =&gt; ...)</c>: configuration never changes them. Checked when the app is built.
/// </summary>
public sealed class AttachOptions
{
    /// <summary>
    /// The name a client finds the running app by. Defaults to the entry assembly's name, such as
    /// <c>ConsoleBookingApp</c>; it may not be empty or hold a path separator.
    /// </summary>
    public string AppName { get; set; } = Assembly.GetEntryAssembly()?.GetName().Name ?? "app";

    /// <summary>
    /// A group admitted to the pipe besides the app's own account, such as <c>CONTOSO\ops</c> on Windows or <c>ops</c> on
    /// Linux: on Windows an allow rule in the pipe's ACL, on Linux the group of the socket folder (0750) and the socket
    /// (0660). Its members are still identified and checked (<see cref="AttachRequestBuilder.Require"/>). Null, the
    /// default, admits only the app's account. A name the system does not know stops the app when it is built. The
    /// group gets the right to open the pipe, not a client: the <c>-r</c> client talks only to a pipe its own account
    /// owns, so members connect with a client of their own; on Linux the socket must be in a folder the group can
    /// traverse (not a 0700 <c>XDG_RUNTIME_DIR</c>).
    /// </summary>
    public string? OperatorsGroup { get; set; }

    /// <summary>
    /// The longest request the pipe reads, in UTF-8 bytes without its newline; 64 KiB by default, from 1 byte to 16 MiB
    /// (anything else stops the app with an <see cref="ArgumentOutOfRangeException"/> when it is built). A longer one is
    /// refused (<c>parseError</c>, code <c>Validation</c>) and its connection closed; the server never buffers more, and
    /// a connection's buffer grows only as bytes arrive.
    /// </summary>
    public int MaxLineLength { get; set; } = 64 * 1024;

    /// <summary>
    /// How long a request may take from its first byte until its line starts running, 10 seconds by default: a client
    /// that stops in the middle of a request, or a line that waits too long for its turn (behind a slow typed command, a
    /// blocked UI thread, a line still running in an embedded session), is dropped and its connection closed. A line that
    /// runs is never cut off. A request sent behind another without waiting for its reply is timed from when the server
    /// reads on for it.
    /// </summary>
    public TimeSpan LineTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a connection may wait for its next request, 10 minutes by default; then the server closes it quietly
    /// (the <c>-r</c> prompt reconnects when the next line is typed).
    /// </summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(10);
}
