using System.Diagnostics;
using System.Text.Json;
using Commandeer.Cmd;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace WeatherWebTest;

/// <summary>
/// The weather web app's real <c>Program</c> on a <see cref="TestServer"/>, its hosted services started, so the attach
/// pipe listens in this test process. Settings are given as <c>UseSetting</c>; <see cref="Services"/> are the
/// registrations <c>Program</c> made, captured after them in <c>ConfigureTestServices</c>.
/// </summary>
/// <param name="settings">Configuration keys and values, such as <c>Weather:OpsRole</c>; none for the defaults.</param>
/// <param name="testServices">Adds test-only services after the app's own; none when null.</param>
internal sealed class WeatherWebApp(
    IReadOnlyDictionary<string, string>? settings = null, Action<IServiceCollection>? testServices = null)
    : WebApplicationFactory<Program>
{
    /// <summary>The app's service registrations as <c>Program</c> left them; empty until the host is built.</summary>
    public IReadOnlyList<ServiceDescriptor> Registrations { get; private set; } = [];

    /// <summary>Gives the settings, captures the registrations and adds the test's services.</summary>
    /// <param name="builder">The app's web host builder.</param>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            Registrations = [.. services];
            testServices?.Invoke(services);
        });
    }
}

/// <summary>
/// The <c>-r</c> client, as the app's own <c>TryRunClientAsync</c> runs it, against the pipe of this process
/// (<c>--pid</c>, lesson "Pipe names are machine-wide"), with the console redirected to read the reply.
/// </summary>
internal static class Remote
{
    /// <summary>How long a test waits for a reply.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>Sends <paramref name="line"/> with <c>-r</c> and returns the exit code and what was written.</summary>
    /// <param name="line">The line to run in the app.</param>
    /// <returns>The exit code, stdout and stderr.</returns>
    /// <exception cref="TimeoutException">The client did not finish within <see cref="Patience"/>; the message names the
    /// line and holds what the client wrote so far.</exception>
    public static async Task<(int Code, string Out, string Error)> RunAsync(string line)
    {
        var (savedOut, savedError) = (Console.Out, Console.Error);
        // not disposed: after a timeout the client may still write to them, and a StringWriter holds no resource
        var output = new StringWriter();
        var error = new StringWriter();
        Console.SetOut(output);
        Console.SetError(error);
        try
        {
            var ran = await CommandeerAttach
                .TryRunClientAsync(["-r", line, "--pid", Environment.ProcessId.ToString()])
                .WaitAsync(Patience);
            Assert.That(ran, Is.True, "the client ran");
        }
        catch (TimeoutException timeout)
        {
            throw new TimeoutException(
                $"-r \"{line}\" gave no reply within {Patience.TotalSeconds} s. Stdout: {output}; stderr: {error}", timeout);
        }
        finally
        {
            Console.SetOut(savedOut);
            Console.SetError(savedError);
        }

        return (Environment.ExitCode, output.ToString(), error.ToString());
    }

    /// <summary>The JSON reply line written to stdout.</summary>
    /// <param name="output">What the client wrote to stdout.</param>
    /// <returns>The reply's root element.</returns>
    public static JsonElement Reply(string output) => JsonDocument.Parse(output).RootElement;

    /// <summary>
    /// A group the account running the tests has, which its <c>-r</c> caller passes as a role: <c>BUILTIN\Users</c> on
    /// Windows, the primary group (<c>id -gn</c>) on Linux (design D35).
    /// </summary>
    /// <returns>The group's name.</returns>
    public static string GroupOfTheTestAccount()
    {
        if (OperatingSystem.IsWindows())
            return @"BUILTIN\Users";

        using var id = Process.Start(new ProcessStartInfo("id", "-gn") { RedirectStandardOutput = true })!;
        var name = id.StandardOutput.ReadToEnd().Trim();
        id.WaitForExit();
        return name;
    }
}
