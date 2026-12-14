using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Commandeer.Cmd.Attach;

/// <summary>
/// The input and writers of the <c>-r</c> client (<see cref="CommandeerAttach.TryRunClientAsync"/>):
/// <see cref="System.Console.In"/>, <see cref="System.Console.Out"/> and <see cref="System.Console.Error"/>, except in a
/// Windows process that has no console and is missing a standard handle it needs, such as a WinExe app run from a
/// terminal. That process attaches to its parent's console (<c>AttachConsole(ATTACH_PARENT_PROCESS)</c>) and writes
/// there, so the reply appears in the terminal that ran it; the prompt of <c>-r</c> alone also reads its lines there
/// (<c>CONIN$</c>), while lines and scripts read no input and never attach for it (F13). A handle that is set
/// (redirected, or piped as with <c>| Out-Host</c>) is kept. <see cref="Choose"/> makes the choice, so it can be tested
/// on every OS.
/// </summary>
internal static class ParentConsole
{
    private const int StdInputHandle = -10;
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;
    private const uint AttachParentProcess = unchecked((uint)-1);

    /// <summary>
    /// What <see cref="Streams"/> does with the parent's console: whether it attaches, and which of the input, the output
    /// and the error it takes from that console instead of the process's own.
    /// </summary>
    /// <param name="Attach">Whether the process attaches to its parent's console.</param>
    /// <param name="Input">Whether the input is the console's (<c>CONIN$</c>).</param>
    /// <param name="Output">Whether the output is the console's (<c>CONOUT$</c>).</param>
    /// <param name="Error">Whether the error writer is the console's (<c>CONOUT$</c>).</param>
    internal readonly record struct Choice(bool Attach, bool Input, bool Output, bool Error);

    /// <summary>
    /// The client's stdin, stdout and stderr, on the parent's console where the process has none and needs them
    /// (<see cref="Choose"/>).
    /// </summary>
    /// <param name="forPrompt">
    /// True for the prompt of <c>-r</c> alone (<see cref="ClientArguments.IsPrompt"/>), the only client that reads input.
    /// </param>
    /// <returns>The reader and writers; the console's own when nothing needs attaching or attaching fails.</returns>
    public static (TextReader Input, TextWriter Output, TextWriter Error) Streams(bool forPrompt)
    {
        if (!OperatingSystem.IsWindows())
            return (System.Console.In, System.Console.Out, System.Console.Error);

        return WindowsStreams(forPrompt);
    }

    /// <summary>
    /// Chooses what to take from the parent's console: nothing in a process with a console window; otherwise each writer
    /// whose handle is missing, and the input only for the prompt when stdin is missing. It attaches when it takes
    /// anything, so lines and scripts (<paramref name="forPrompt"/> false) with stdout and stderr set attach nothing, as
    /// before R3.
    /// </summary>
    /// <param name="forPrompt">True for the prompt of <c>-r</c> alone, which reads input.</param>
    /// <param name="hasConsoleWindow">Whether the process has a console window of its own.</param>
    /// <param name="inputMissing">Whether the process has no stdin handle.</param>
    /// <param name="outputMissing">Whether the process has no stdout handle.</param>
    /// <param name="errorMissing">Whether the process has no stderr handle.</param>
    /// <returns>The <see cref="Choice"/>.</returns>
    internal static Choice Choose(
        bool forPrompt, bool hasConsoleWindow, bool inputMissing, bool outputMissing, bool errorMissing)
    {
        if (hasConsoleWindow)
            return default;

        var input = forPrompt && inputMissing;
        return new Choice(input || outputMissing || errorMissing, input, outputMissing, errorMissing);
    }

    /// <summary>Follows <see cref="Choose"/> with the process's own console window and standard handles.</summary>
    /// <param name="forPrompt">True for the prompt of <c>-r</c> alone.</param>
    /// <returns>The reader and writers.</returns>
    [SupportedOSPlatform("windows")]
    private static (TextReader Input, TextWriter Output, TextWriter Error) WindowsStreams(bool forPrompt)
    {
        var choice = Choose(
            forPrompt, GetConsoleWindow() != IntPtr.Zero, !HasHandle(StdInputHandle), !HasHandle(StdOutputHandle),
            !HasHandle(StdErrorHandle));

        if (!choice.Attach || !AttachConsole(AttachParentProcess))
            return (System.Console.In, System.Console.Out, System.Console.Error);

        var console = choice.Output || choice.Error ? OpenConsoleOutput() : null;
        var consoleInput = choice.Input ? OpenConsoleInput() : null;
        return (
            consoleInput ?? System.Console.In,
            choice.Output && console is not null ? console : System.Console.Out,
            choice.Error && console is not null ? console : System.Console.Error);
    }

    /// <summary>Whether the process has a standard handle set (redirected, piped or a console's).</summary>
    /// <param name="which">The <c>STD_*_HANDLE</c> number.</param>
    /// <returns>False when the handle is null or invalid.</returns>
    private static bool HasHandle(int which)
    {
        var handle = GetStdHandle(which);
        return handle != IntPtr.Zero && handle != new IntPtr(-1);
    }

    /// <summary>The output of the console this process attached to.</summary>
    /// <returns>A writer that flushes each write; null when the console's output cannot be opened.</returns>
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

    /// <summary>The input of the console this process attached to, for the prompt.</summary>
    /// <returns>A reader in the console's input encoding; null when the console's input cannot be opened.</returns>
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
