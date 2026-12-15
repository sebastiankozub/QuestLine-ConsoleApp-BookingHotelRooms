using System.Diagnostics;
using System.Text;

namespace WeatherWebTest;

/// <summary>
/// The built weather web app run as a second process for one command line, as a developer runs <c>-r</c> or <c>-p</c>
/// in another window (slice W3): the apphost <see cref="WeatherWebProcess.StartInfo"/> gives, stdin closed. A
/// <c>-r</c> call site always passes <c>--pid</c> (lesson "Pipe names are machine-wide", design D35).
/// </summary>
internal static class Cli
{
    /// <summary>How long a line may take before the process is killed.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>Runs the apphost with <paramref name="args"/> and waits until it has ended.</summary>
    /// <param name="args">The command-line arguments, such as <c>-r "Cities()" --pid 1234</c>.</param>
    /// <returns>The exit code, stdout and stderr, line endings as <c>\n</c>.</returns>
    /// <exception cref="TimeoutException">It did not end within 60 s; it was killed.</exception>
    public static async Task<(int Code, string Out, string Error)> RunAsync(params string[] args)
    {
        using var process = new Process { StartInfo = WeatherWebProcess.StartInfo(args) };
        var output = new StringBuilder();
        var error = new StringBuilder();
        process.Start();
        process.StandardInput.Close();
        var outputRead = WeatherWebProcess.ReadAsync(process.StandardOutput, output);
        var errorRead = WeatherWebProcess.ReadAsync(process.StandardError, error);

        using var cancel = new CancellationTokenSource(Timeout);
        try
        {
            await process.WaitForExitAsync(cancel.Token);
            await Task.WhenAll(outputRead, errorRead).WaitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It ended between the timeout and the kill; the timeout below still reports its output.
            }

            throw new TimeoutException($"WeatherWeb {string.Join(' ', args)} did not end within {Timeout}. "
                + $"Stdout: {output} Stderr: {error}");
        }

        return (process.ExitCode, output.ToString(), error.ToString());
    }
}
