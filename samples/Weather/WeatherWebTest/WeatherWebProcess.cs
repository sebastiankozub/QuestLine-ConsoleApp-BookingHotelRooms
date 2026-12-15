using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WeatherWebTest;

/// <summary>
/// The built weather web app run as a real process: its apphost from the test output folder, listening on
/// <c>http://127.0.0.1:&lt;free port&gt;</c> with <c>Weather__OpsRole</c> set, ready once <c>GET /health</c> answers
/// 200 (slice W3, design D35). Its stdout and stderr are read as they come; disposing kills it with its tree, so a failed
/// test never leaves it holding the build output (lesson "A running sample locks the build"). <see cref="Cli"/> runs the
/// same apphost as the <c>-r</c> and <c>-p</c> processes.
/// </summary>
internal sealed class WeatherWebProcess : IAsyncDisposable
{
    /// <summary>How long the app gets to answer <c>GET /health</c> with 200 (design D35).</summary>
    public static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How long disposing waits for the killed process to end.</summary>
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _error = new();
    private Task _outputRead = Task.CompletedTask;
    private Task _errorRead = Task.CompletedTask;

    private WeatherWebProcess(Process process, int port)
    {
        _process = process;
        Port = port;
        Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
    }

    /// <summary>The process id, which every <c>-r</c> passes as <c>--pid</c>.</summary>
    public int Id => _process.Id;

    /// <summary>The loopback port the app listens on.</summary>
    public int Port { get; }

    /// <summary>A client whose base address is the app's <c>http://127.0.0.1:&lt;port&gt;</c>.</summary>
    public HttpClient Http { get; }

    /// <summary>Everything the app wrote to stdout so far, line endings as <c>\n</c>.</summary>
    public string Output { get { lock (_output) return _output.ToString(); } }

    /// <summary>Everything the app wrote to stderr so far, line endings as <c>\n</c>.</summary>
    public string Error { get { lock (_error) return _error.ToString(); } }

    /// <summary>
    /// A loopback port nobody listens on at this moment: a <see cref="TcpListener"/> on port 0 is given one by the
    /// system, which is read and released (design D35).
    /// </summary>
    /// <returns>The port.</returns>
    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Starts the apphost on a <see cref="FreePort"/> and waits until <c>GET /health</c> answers 200, polling every
    /// 100 ms.
    /// </summary>
    /// <param name="opsRole">The app's <c>Weather:OpsRole</c>; null for <see cref="Remote.GroupOfTheTestAccount"/>.</param>
    /// <returns>The running, ready app.</returns>
    /// <exception cref="TimeoutException">
    /// The app ended, or did not answer 200 within <see cref="ReadyTimeout"/>; the message holds what it wrote.
    /// </exception>
    public static async Task<WeatherWebProcess> StartAsync(string? opsRole = null)
    {
        var port = FreePort();
        var start = StartInfo("--urls", $"http://127.0.0.1:{port}");
        start.Environment["Weather__OpsRole"] = opsRole ?? Remote.GroupOfTheTestAccount();

        var process = new Process { StartInfo = start };
        process.Start();
        var app = new WeatherWebProcess(process, port);
        process.StandardInput.Close();
        app._outputRead = ReadAsync(process.StandardOutput, app._output);
        app._errorRead = ReadAsync(process.StandardError, app._error);
        try
        {
            await app.WaitUntilHealthyAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return app;
    }

    /// <summary>
    /// The start of the built apphost (<c>WeatherWeb.exe</c> on Windows, <c>WeatherWeb</c> elsewhere) from the test
    /// output folder with <paramref name="args"/>: working folder that folder, so it reads the copied
    /// <c>appsettings.json</c>; stdin, stdout and stderr redirected as UTF-8. When the environment names no
    /// <c>DOTNET_ROOT</c>, it is set to the runtime running the tests, which is how an apphost finds a user-local
    /// install (as WSL's).
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The start information, not yet started.</returns>
    internal static ProcessStartInfo StartInfo(params string[] args)
    {
        var folder = TestContext.CurrentContext.TestDirectory;
        var start = new ProcessStartInfo(Path.Combine(folder, OperatingSystem.IsWindows() ? "WeatherWeb.exe" : "WeatherWeb"))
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
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_ROOT")))
            start.Environment["DOTNET_ROOT"] = DotnetRoot();

        return start;
    }

    /// <summary>Kills the app with its tree if it still runs and waits until it has ended.</summary>
    /// <returns>A task that ends once the process has.</returns>
    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // it ended meanwhile
        }

        using (var cancel = new CancellationTokenSource(ExitTimeout))
        {
            try
            {
                await _process.WaitForExitAsync(cancel.Token);
                await Task.WhenAll(_outputRead, _errorRead).WaitAsync(cancel.Token);
            }
            catch (OperationCanceledException)
            {
                // reported by the test that started it, if it matters there
            }
        }

        _process.Dispose();
    }

    /// <summary>
    /// The folder of the dotnet install running the tests: <c>System.Private.CoreLib.dll</c> lies in
    /// <c>&lt;root&gt;/shared/Microsoft.NETCore.App/&lt;version&gt;</c>.
    /// </summary>
    /// <returns>The install's root folder.</returns>
    private static string DotnetRoot() =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", ".."));

    /// <summary>Polls <c>GET /health</c> every 100 ms until it answers 200.</summary>
    /// <exception cref="TimeoutException">The app ended first, or <see cref="ReadyTimeout"/> passed.</exception>
    private async Task WaitUntilHealthyAsync()
    {
        var deadline = DateTime.UtcNow + ReadyTimeout;
        while (true)
        {
            if (_process.HasExited)
                throw new TimeoutException(
                    $"WeatherWeb ended with {_process.ExitCode} before it was healthy. Stdout: {Output} Stderr: {Error}");

            try
            {
                using var attempt = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var response = await Http.GetAsync("/health", attempt.Token);
                if (response.StatusCode == HttpStatusCode.OK)
                    return;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                // not listening yet
            }

            if (DateTime.UtcNow > deadline)
                throw new TimeoutException(
                    $"WeatherWeb did not answer GET /health with 200 within {ReadyTimeout}. Stdout: {Output} Stderr: {Error}");

            await Task.Delay(100);
        }
    }

    /// <summary>
    /// Copies what a process writes into <paramref name="text"/> as it comes, until the stream ends, with each
    /// <c>\r\n</c> turned into <c>\n</c> once, as it is read. A <c>\r</c> at the end of a read waits for the next one, so
    /// a pair split across two reads is still one line ending; a <c>\r</c> on its own is kept, also the last one. The
    /// same copy as the desktop tests' <c>ClientProcess</c>: the test projects do not reference each other.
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
