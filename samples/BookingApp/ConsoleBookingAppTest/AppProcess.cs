using System.Diagnostics;
using System.Text;

namespace ConsoleBookingAppTest;

/// <summary>
/// The built booking console run as a real process (<c>dotnet ConsoleBookingApp.dll ...</c>) from the test output
/// folder, its stdin, stdout and stderr redirected and read as they come (by characters, so a prompt without a newline
/// shows). Disposing kills it if it still runs, so a
/// failed test never leaves the console open (a running sample locks the build).
/// </summary>
internal sealed class AppProcess : IDisposable
{
    /// <summary>How long a test waits for a process or its output.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _error = new();
    private Task _outputRead = Task.CompletedTask;
    private Task _errorRead = Task.CompletedTask;

    private AppProcess(Process process) => _process = process;

    /// <summary>The process id, for <c>--pid</c>.</summary>
    public int Id => _process.Id;

    /// <summary>True once the process has ended.</summary>
    public bool HasExited => _process.HasExited;

    /// <summary>Everything the process wrote to stdout so far.</summary>
    public string Output { get { lock (_output) return _output.ToString(); } }

    /// <summary>Everything the process wrote to stderr so far.</summary>
    public string Error { get { lock (_error) return _error.ToString(); } }

    /// <summary>
    /// Starts <c>ConsoleBookingApp.dll</c> from the test output folder with <paramref name="args"/>, working folder that
    /// folder.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="environment">The value of <c>DOTNET_ENVIRONMENT</c>; not set when null.</param>
    /// <returns>The running process.</returns>
    public static AppProcess Start(IEnumerable<string> args, string? environment = "Development")
    {
        var folder = TestContext.CurrentContext.TestDirectory;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        start.ArgumentList.Add(Path.Combine(folder, "ConsoleBookingApp.dll"));
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        start.Environment.Remove("DOTNET_ENVIRONMENT");
        if (environment is not null)
            start.Environment["DOTNET_ENVIRONMENT"] = environment;

        var process = new Process { StartInfo = start };
        var app = new AppProcess(process);
        process.Start();
        app._outputRead = ReadAsync(process.StandardOutput, app._output);
        app._errorRead = ReadAsync(process.StandardError, app._error);
        return app;
    }

    /// <summary>Writes <paramref name="line"/> to the process's stdin.</summary>
    /// <param name="line">The line, without its newline.</param>
    public async Task WriteLineAsync(string line)
    {
        await _process.StandardInput.WriteLineAsync(line);
        await _process.StandardInput.FlushAsync();
    }

    /// <summary>Waits until stdout holds <paramref name="text"/>, at least <paramref name="times"/> times.</summary>
    /// <param name="text">The text to wait for.</param>
    /// <param name="times">How often it must be there, for a prompt written again after each line.</param>
    /// <exception cref="TimeoutException">It did not come within <see cref="Timeout"/>, or the process ended first.</exception>
    public async Task WaitForOutputAsync(string text, int times = 1)
    {
        var until = DateTime.UtcNow + Timeout;
        while (Count(Output, text) < times)
        {
            if (DateTime.UtcNow > until || _outputRead.IsCompleted)
                throw new TimeoutException($"No '{text}' ({times} times) on stdout. Stdout: {Output} Stderr: {Error}");
            await Task.Delay(50);
        }
    }

    // how often text occurs in output, not overlapping
    private static int Count(string output, string text)
    {
        var count = 0;
        for (var at = output.IndexOf(text, StringComparison.Ordinal); at >= 0;
             at = output.IndexOf(text, at + text.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>Waits until the process ends and its output is read.</summary>
    /// <returns>The exit code.</returns>
    /// <exception cref="TimeoutException">It did not end within <see cref="Timeout"/>.</exception>
    public async Task<int> WaitForExitAsync()
    {
        using var cancel = new CancellationTokenSource(Timeout);
        try
        {
            await _process.WaitForExitAsync(cancel.Token);
            await Task.WhenAll(_outputRead, _errorRead).WaitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"The process did not end. Stdout: {Output} Stderr: {Error}");
        }

        return _process.ExitCode;
    }

    /// <summary>Kills the process (and its children) if it still runs.</summary>
    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // it ended meanwhile
        }

        _process.Dispose();
    }

    /// <summary>
    /// Copies what a process writes into <paramref name="text"/> as it comes, until the stream ends, with each
    /// <c>\r\n</c> turned into <c>\n</c> once, as it is read. A <c>\r</c> at the end of a read waits for the next one, so
    /// a pair split across two reads is still one line ending; a <c>\r</c> on its own is kept, also the last one.
    /// </summary>
    /// <param name="reader">The process's stdout or stderr.</param>
    /// <param name="text">The text read so far; locked while a chunk is appended.</param>
    /// <returns>A task that ends with the stream.</returns>
    internal static async Task ReadAsync(TextReader reader, StringBuilder text)
    {
        var buffer = new char[4096];
        var pending = false;                                            // a \r ended the previous read
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0)
        {
            var chunk = new string(buffer, 0, read);
            if (pending)
                chunk = "\r" + chunk;

            pending = chunk.EndsWith('\r');
            if (pending)
                chunk = chunk[..^1];

            lock (text)
                text.Append(chunk.Replace("\r\n", "\n"));
        }

        if (pending)
            lock (text)
                text.Append('\r');
    }
}
