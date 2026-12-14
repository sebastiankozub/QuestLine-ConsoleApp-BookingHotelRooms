using System.Diagnostics;
using System.Text;

namespace WeatherDesktopTest;

/// <summary>
/// The built weather desktop app run as a real process (<c>dotnet WeatherDesktop.dll ...</c>) from the test output
/// folder, its stdout and stderr redirected and read as they come. The tests only run it as the <c>-r</c> client, so it
/// never opens a window; disposing kills it if it still runs, so a failed test never leaves it behind (a running sample
/// locks the build).
/// </summary>
internal sealed class ClientProcess : IDisposable
{
    /// <summary>How long a test waits for the process to end.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _error = new();
    private Task _outputRead = Task.CompletedTask;
    private Task _errorRead = Task.CompletedTask;

    private ClientProcess(Process process) => _process = process;

    /// <summary>Everything the process wrote to stdout so far, line endings as <c>\n</c>.</summary>
    public string Output { get { lock (_output) return _output.ToString(); } }

    /// <summary>Everything the process wrote to stderr so far, line endings as <c>\n</c>.</summary>
    public string Error { get { lock (_error) return _error.ToString(); } }

    /// <summary>
    /// Starts <c>WeatherDesktop.dll</c> from the test output folder with <paramref name="args"/>, its working folder
    /// that folder and its stdin closed at once (the client of <c>-r "line"</c> never reads it).
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The running process.</returns>
    public static ClientProcess Start(IEnumerable<string> args)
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
        start.ArgumentList.Add(Path.Combine(folder, "WeatherDesktop.dll"));
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        var process = new Process { StartInfo = start };
        var client = new ClientProcess(process);
        process.Start();
        process.StandardInput.Close();
        client._outputRead = ReadAsync(process.StandardOutput, client._output);
        client._errorRead = ReadAsync(process.StandardError, client._error);
        return client;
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
    /// a pair split across two reads is still one line ending; a <c>\r</c> on its own is kept, also the last one. The
    /// same copy as the booking tests' <c>AppProcess</c>: the test projects do not reference each other.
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
