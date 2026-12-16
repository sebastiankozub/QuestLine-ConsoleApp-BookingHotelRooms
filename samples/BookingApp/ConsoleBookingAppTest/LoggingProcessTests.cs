using System.Text.Json;

namespace ConsoleBookingAppTest;

/// <summary>
/// The booking console's log lines as a real process (A5, design D37): the console logger it adds to
/// <c>app.Logging</c> writes to stderr, config.json's <c>Logging:LogLevel:Default</c> of Warning filters the success
/// lines, and a <c>-p --output json</c> run's stdout stays JSON only.
/// </summary>
public sealed class LoggingProcessTests
{
    [Test]
    public async Task P_run_logs_to_stderr_and_keeps_stdout_json()
    {
        using var run = AppProcess.Start(
            ["--hotels", "hotels.json", "--bookings", "bookings.json",
             "-p", "Hotels()", "-p", "Search(ZZ, 5, SGL)", "--continue", "--output", "json"]);

        var code = await run.WaitForExitAsync();

        var lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(1), run.Error);
            Assert.That(lines, Has.Length.EqualTo(2), run.Output);
            foreach (var line in lines)
                Assert.That(() => JsonDocument.Parse(line).Dispose(), Throws.Nothing, line);
            Assert.That(run.Error, Does.Contain("SearchQuery ended with NotFound"));
            Assert.That(run.Error, Does.Not.Contain("HotelsQuery ended with Succeeded"));
        });
    }
}
