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

    /// <summary>
    /// The built-in logging behaviour (C5) logs each request through the host's default logging; the test host sends
    /// its console logs to stderr, as hosting.md tells an app whose stdout a script parses.
    /// </summary>
    [Test]
    public async Task P_run_logs_each_request_to_stderr()
    {
        var counted = await RunAsync("-p", "Count()");

        Assert.Multiple(() =>
        {
            Assert.That(counted.Code, Is.EqualTo(0), counted.Error);
            var lines = counted.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.That(lines, Has.Length.EqualTo(1), "stdout is the JSON line");
            Assert.That(JsonDocument.Parse(lines[0]).RootElement.GetProperty("value").GetInt32(), Is.EqualTo(1));
            Assert.That(counted.Error, Does.Contain("CountQuery ended with Succeeded"));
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
        var before = ListedSockets(folder);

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

                pid = ListedSockets(folder).Except(before).FirstOrDefault();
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
            // SIGKILL on sudo would not reach the host: the host's account stops it, also when it never listened and
            // its pid is only known as one of sudo's descendants
            foreach (var host in pid != 0 ? [pid] : Descendants(app.Id))
                Sudo("kill", host.ToString()).WaitForExit(Timeout);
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

    /// <summary>
    /// The pids of the test host's sockets in <see cref="AppAccount"/>'s folder (<see cref="Sockets"/>); the test is
    /// inconclusive when that folder cannot be listed, as one left 0700 by an earlier run without the operators group.
    /// </summary>
    private static int[] ListedSockets(string folder)
    {
        try
        {
            return Sockets(folder);
        }
        catch (UnauthorizedAccessException)
        {
            Assert.Inconclusive($"{folder} cannot be listed by this user: an earlier run left it 0700, without the "
                + $"operators group {OperatorsGroup}. Remove it with: sudo -n -u {AppAccount} rm -r {folder}");
            return [];
        }
    }

    /// <summary>
    /// The pids of a process's descendants, from the parent pid in each <c>/proc/&lt;pid&gt;/stat</c>; a process that
    /// ends while they are read is left out.
    /// </summary>
    private static List<int> Descendants(int root)
    {
        var parents = new Dictionary<int, int>();
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(folder), out var pid))
                continue;
            try
            {
                // "pid (comm) state ppid ...": comm may hold spaces and parentheses, so the fields start after the last ')'
                var stat = File.ReadAllText(Path.Combine(folder, "stat"));
                var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                parents[pid] = int.Parse(fields[1]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the process ended in the meantime
            }
        }

        var found = new List<int>();
        var pending = new Queue<int>([root]);
        while (pending.TryDequeue(out var parent))
        {
            foreach (var (child, ppid) in parents)
            {
                if (ppid != parent)
                    continue;
                found.Add(child);
                pending.Enqueue(child);
            }
        }

        return found;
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
