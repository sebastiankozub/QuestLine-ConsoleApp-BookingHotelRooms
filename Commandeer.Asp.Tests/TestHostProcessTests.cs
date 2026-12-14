using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Commandeer.Asp.Tests;

/// <summary>
/// The test host exe <c>Commandeer.Asp.TestHost</c> as a real process (R4, design D35): its top-level
/// <c>await host.RunOrProcessAsync(args);</c> returns nothing, yet the process exits with <c>-p</c>'s code.
/// </summary>
public sealed class TestHostProcessTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>Runs the built test host from the test output folder: <c>dotnet Commandeer.Asp.TestHost.dll</c>.</summary>
    private static async Task<(int Code, string Output, string Error)> RunAsync(params string[] args)
    {
        var folder = TestContext.CurrentContext.TestDirectory;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        start.ArgumentList.Add(Path.Combine(folder, "Commandeer.Asp.TestHost.dll"));
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancel = new CancellationTokenSource(Timeout);
        try
        {
            await process.WaitForExitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new AssertionException($"The test host did not end within {Timeout}.");
        }

        return (process.ExitCode, await output, await error);
    }

    [Test]
    public async Task Top_level_program_exits_with_p_code()
    {
        var failed = await RunAsync("-p", "Fail()");
        var counted = await RunAsync("-p", "Count()");

        Assert.Multiple(() =>
        {
            Assert.That(failed.Code, Is.EqualTo(1), failed.Error);
            Assert.That(counted.Code, Is.EqualTo(0), counted.Error);
            var lines = counted.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.That(lines, Has.Length.EqualTo(1), "stdout is the JSON line");
            Assert.That(JsonDocument.Parse(lines[0]).RootElement.GetProperty("value").GetInt32(), Is.EqualTo(1));
        });
    }
}
