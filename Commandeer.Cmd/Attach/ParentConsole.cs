using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The input and writers of the <c>-r</c> client (<see cref="CommandeerAttach.TryRunClientAsync"/>):
/// <see cref="System.Console.In"/>, <see cref="System.Console.Out"/> and <see cref="System.Console.Error"/>, except in a
/// Windows process that has no console and is missing a standard handle of its own, such as a WinExe app run from a
/// terminal. That process attaches to its parent's console (<c>AttachConsole(ATTACH_PARENT_PROCESS)</c>) and writes there,
/// so the reply appears in the terminal that ran it, and the prompt of <c>-r</c> alone reads its lines there
/// (<c>CONIN$</c>). A handle that is set (redirected, or piped as with <c>| Out-Host</c>) is kept.
/// </summary>
internal static class ParentConsole
{
    private const int StdInputHandle = -10;
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;
    private const uint AttachParentProcess = unchecked((uint)-1);

    /// <summary>The client's stdin, stdout and stderr, on the parent's console where the process has none.</summary>
    /// <returns>The reader and writers; the console's own when nothing needs attaching or attaching fails.</returns>
    public static (TextReader Input, TextWriter Output, TextWriter Error) Streams()
    {
        if (!OperatingSystem.IsWindows())
            return (System.Console.In, System.Console.Out, System.Console.Error);

        return WindowsStreams();
    }

    [SupportedOSPlatform("windows")]
    private static (TextReader Input, TextWriter Output, TextWriter Error) WindowsStreams()
    {
        var inputMissing = !HasHandle(StdInputHandle);
        var outputMissing = !HasHandle(StdOutputHandle);
        var errorMissing = !HasHandle(StdErrorHandle);

        if (GetConsoleWindow() != IntPtr.Zero || (!inputMissing && !outputMissing && !errorMissing)
            || !AttachConsole(AttachParentProcess))
            return (System.Console.In, System.Console.Out, System.Console.Error);

        var console = outputMissing || errorMissing ? OpenConsoleOutput() : null;
        var consoleInput = inputMissing ? OpenConsoleInput() : null;
        return (
            consoleInput ?? System.Console.In,
            outputMissing && console is not null ? console : System.Console.Out,
            errorMissing && console is not null ? console : System.Console.Error);
    }

    private static bool HasHandle(int which)
    {
        var handle = GetStdHandle(which);
        return handle != IntPtr.Zero && handle != new IntPtr(-1);
    }

    // the output of the console this process attached to; null when it cannot be opened
    private static TextWriter? OpenConsoleOutput()
    {
        try
        {
            var stream = new FileStream("CONOUT$", FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            return new StreamWriter(stream) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // the input of the console this process attached to; null when it cannot be opened
    private static TextReader? OpenConsoleInput()
    {
        try
        {
            var stream = new FileStream("CONIN$", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new StreamReader(stream, System.Console.InputEncoding);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int which);
}
