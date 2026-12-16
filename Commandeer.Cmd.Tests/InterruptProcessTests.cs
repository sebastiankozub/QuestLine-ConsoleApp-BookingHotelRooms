using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// A real SIGINT to the built test app <c>Commandeer.Cmd.TestApp</c> (A2, design D37): a <c>-p</c> run's line is
/// cancelled and the process exits 130; two presses at its idle prompt exit 0. Linux only: Windows' real Ctrl+C is the
/// owner's manual check.
/// </summary>
[Platform("Linux")]
[UnsupportedOSPlatform("windows")]
public sealed class InterruptProcessTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Starts the built test app from the test output folder (<c>dotnet Commandeer.Cmd.TestApp.dll</c>) with its streams
    /// redirected; what it writes is gathered as it comes.
    /// </summary>
    private static Process Start(StringBuilder output, StringBuilder error, params string[] args)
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
        start.ArgumentList.Add(Path.Combine(folder, "Commandeer.Cmd.TestApp.dll"));
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => Append(output, e.Data);
        process.ErrorDataReceived += (_, e) => Append(error, e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static void Append(StringBuilder text, string? line)
    {
        if (line is null)
            return;
        lock (text)
            text.AppendLine(line);
    }

    private static string Read(StringBuilder text)
    {
        lock (text)
            return text.ToString();
    }

    /// <summary>
    /// The prompt has no newline, so it shows only once a line follows: the app is ready when its output has started.
    /// </summary>
    private static async Task UntilAsync(Func<bool> condition, Process process, string what)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            if (process.HasExited)
                throw new AssertionException($"The test app ended with {process.ExitCode} before {what}.");
            if (DateTime.UtcNow > deadline)
                throw new AssertionException($"Waited {Patience} for {what}.");
            await Task.Delay(20);
        }
    }

    private static async Task SigintAsync(Process process)
    {
        using var kill = Process.Start("kill", ["-INT", process.Id.ToString()]);
        await kill.WaitForExitAsync();
        Assert.That(kill.ExitCode, Is.Zero, "kill -INT");
    }

    private static async Task<int> ExitAsync(Process process)
    {
        using var cancel = new CancellationTokenSource(Patience);
        try
        {
            await process.WaitForExitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new AssertionException($"The test app did not end within {Patience}.");
        }

        return process.ExitCode;
    }

    [Test]
    public async Task Sigint_PRun_Exits130()
    {
        var output = new StringBuilder();
        var error = new StringBuilder();
        using var app = Start(output, error, "-p", "Sleep(30000)", "-p", "Count()", "--continue");

        await UntilAsync(() => Read(error).Contains("Sleep started."), app, "the line started");
        await SigintAsync(app);
        var code = await ExitAsync(app);

        var lines = Read(output).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(130), Read(error));
            Assert.That(lines, Has.Length.EqualTo(1), "Sleep's line; Count() did not run");
            Assert.That(lines[0], Does.Contain("Sleep was cancelled."));
        });
    }

    [Test]
    public async Task TwoSigints_Prompt_Exit0()
    {
        var output = new StringBuilder();
        var error = new StringBuilder();
        using var app = Start(output, error);

        // the prompt is listening once Count() has answered
        await app.StandardInput.WriteLineAsync("Count()");
        await app.StandardInput.FlushAsync();
        await UntilAsync(() => Read(output).Contains("\"value\":1"), app, "Count()'s answer");

        await SigintAsync(app);
        await UntilAsync(() => Read(output).Contains("Press Ctrl+C again to exit."), app, "the message");
        await Task.Delay(TimeSpan.FromSeconds(0.5));
        await SigintAsync(app);
        var code = await ExitAsync(app);

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.Zero, Read(error));
            Assert.That(Read(output), Does.Contain("Press Ctrl+C again to exit."));
        });
    }
}
