using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Commandeer.Cmd;
using Commandeer.Cmd.Attach;

namespace Commandeer.Asp.Tests;

/// <summary>
/// The test host exe <c>Commandeer.Asp.TestHost</c> as a real process (R4, design D35): its top-level
/// <c>await host.RunOrProcessAsync(args);</c> returns nothing, yet the process exits with <c>-p</c>'s code. On Linux it
/// also runs under the WSL account <c>commandeer-app</c>, which <c>-r --app-account</c> reaches (R11, design D35).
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

    /// <summary>The account the app runs under in R11's test, and the operators group its pipe admits (design
    /// D35).</summary>
    private const string AppAccount = "commandeer-app";

    private const string OperatorsGroup = "commandeer-ops";

    /// <summary>The app name the built test host listens under: its entry assembly's name.</summary>
    private const string TestHostName = "Commandeer.Asp.TestHost";

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public async Task App_account_reaches_an_app_under_another_account()
    {
        Assume.That(SudoWorks(), "needs the commandeer-app account and sudo rule (design D35)");

        var uid = UnixAccounts.UserId(AppAccount)!.Value;
        var folder = $"/tmp/commandeer-{uid}";
        var before = Sockets(folder);

        // the host as commandeer-app; sudo's PATH has no dotnet, so the muxer goes by its full path
        var testFolder = TestContext.CurrentContext.TestDirectory;
        using var app = Sudo("env", $"COMMANDEER_TEST_OPERATORS_GROUP={OperatorsGroup}", DotnetHost(),
            Path.Combine(testFolder, "Commandeer.Asp.TestHost.dll"));
        var pid = 0;
        try
        {
            var deadline = DateTime.UtcNow + Timeout;
            while (pid == 0)
            {
                if (app.HasExited)
                    throw new AssertionException($"The test host ended with {app.ExitCode} before it listened.");
                if (DateTime.UtcNow > deadline)
                    throw new AssertionException($"The test host did not listen in {folder} within {Timeout}.");

                pid = Sockets(folder).Except(before).FirstOrDefault();
                if (pid == 0)
                    await Task.Delay(100);
            }

            var alone = await ClientAsync("-r", "Count()", "--pid", pid.ToString());
            var named = await ClientAsync("-r", "Count()", "--pid", pid.ToString(), "--app-account", AppAccount);

            Assert.Multiple(() =>
            {
                Assert.That(alone.Code, Is.EqualTo(70), alone.Error);
                Assert.That(alone.Output, Is.Empty, "nothing was sent");
                Assert.That(alone.Error.Trim(), Is.EqualTo($"No {TestHostName} with pid {pid} accepts -r."));
                Assert.That(named.Code, Is.EqualTo(0), named.Error);
                Assert.That(named.Error, Is.Empty);
                Assert.That(JsonDocument.Parse(named.Output.Trim()).RootElement.GetProperty("value").GetInt32(), Is.EqualTo(1),
                    "the first Count() the app ran: the line without --app-account never reached it");
            });
        }
        finally
        {
            // SIGKILL on sudo would not reach the host: the host's account stops it
            if (pid != 0)
                Sudo("kill", pid.ToString()).WaitForExit(Timeout);
            if (!app.WaitForExit(Timeout))
                app.Kill(entireProcessTree: true);
        }
    }

    /// <summary>The <c>-r</c> client in this process, as <c>TryRunClientAsync</c> runs it, against the test host.</summary>
    private static async Task<(int? Code, string Output, string Error)> ClientAsync(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await CommandeerAttach.RunClientAsync(args, o => o.AppName = TestHostName, TextReader.Null, output, error)
            .WaitAsync(Timeout);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>The pids of the test host's sockets in a folder; empty when it does not exist yet.</summary>
    private static int[] Sockets(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, TestHostName + ".*.sock")
                .Select(path => Path.GetFileName(path)[(TestHostName.Length + 1)..^".sock".Length])
                .Select(digits => int.TryParse(digits, out var pid) ? pid : 0)
                .Where(pid => pid > 0)
                .ToArray()
            : [];

    /// <summary>Starts a command as <see cref="AppAccount"/> through <c>sudo -n</c>, its output read and dropped.</summary>
    private static Process Sudo(params string[] command)
    {
        var start = new ProcessStartInfo("sudo")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[] { "-n", "-u", AppAccount }.Concat(command))
            start.ArgumentList.Add(arg);

        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    /// <summary>Whether <c>sudo -n -u commandeer-app true</c> exits with 0: the account and its sudo rule are set
    /// up.</summary>
    private static bool SudoWorks()
    {
        try
        {
            using var probe = Sudo("true");
            return probe.WaitForExit(Timeout) && probe.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // no sudo on this machine
            return false;
        }
    }

    /// <summary>The full path of the <c>dotnet</c> muxer this test runs on.</summary>
    private static string DotnetHost() =>
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host
            ? host
            : Path.GetFullPath(Path.Combine(
                System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet"));
}
