using System.Text.Json;

namespace ConsoleBookingAppTest;

/// <summary>
/// The built booking console as real processes: the <c>-r</c> client line before anything is built, a second process
/// driving a running console over its attach pipe, and the smoke script with <c>--output json</c> (design D26, D27,
/// D29, D33). The same tests run on Windows and Linux; <c>--pid</c> is always given so a console left open on the
/// machine is never picked.
/// </summary>
public class TwoProcessTests
{
    private static readonly string[] Data = ["--hotels", "hotels.json", "--bookings", "bookings.json"];

    [Test]
    public async Task Client_line_runs_before_the_app_is_built()
    {
        using var client = AppProcess.Start(["-r", "--continue"], environment: null);

        var code = await client.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(64));
            Assert.That(client.Error, Does.Contain("--continue"));
            Assert.That(client.Error, Does.Not.Contain("hotels").And.Not.Contain("config"));
        });
    }

    [Test]
    public async Task Second_process_drives_the_running_console()
    {
        using var app = AppProcess.Start(Data);
        await app.WaitForOutputAsync("booking> ");

        using var hotels = AppProcess.Start(["-r", "Hotels()", "--pid", app.Id.ToString()]);
        var hotelsCode = await hotels.WaitForExitAsync();
        await app.WaitForOutputAsync("HotelCalifornia");

        var hotelsReply = Lines(hotels.Output);
        Assert.Multiple(() =>
        {
            Assert.That(hotelsCode, Is.EqualTo(0), hotels.Error);
            Assert.That(hotelsReply, Has.Count.EqualTo(1));
            Assert.That(Property(hotelsReply[0], "kind"), Is.EqualTo("result"));
            Assert.That(Property(hotelsReply[0], "line"), Is.EqualTo("Hotels()"));
            Assert.That(hotelsReply[0].RootElement.GetProperty("value").GetRawText(), Does.Contain("H1"));
        });

        using var search = AppProcess.Start(["-r", "Search(ZZ, 5, SGL)", "--pid", app.Id.ToString()]);
        var searchCode = await search.WaitForExitAsync();

        var searchReply = Lines(search.Output);
        Assert.Multiple(() =>
        {
            Assert.That(searchCode, Is.EqualTo(1), search.Error);
            Assert.That(searchReply, Has.Count.EqualTo(1));
            Assert.That(searchReply[0].RootElement.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("NotFound"));
            Assert.That(app.HasExited, Is.False, "the running console keeps running after the client exits");
        });

        await app.WriteLineAsync("Exit()");
        Assert.That(await app.WaitForExitAsync(), Is.EqualTo(0), app.Error);
    }

    [Test]
    public async Task Smoke_script_runs_in_a_process_with_json_output()
    {
        var script = Path.Combine(TestContext.CurrentContext.TestDirectory, "scripts", "smoke.cmdr");
        using var run = AppProcess.Start([.. Data, "-p", "--script", script, "--continue", "--output", "json"]);

        var code = await run.WaitForExitAsync();

        var expectedLines = File.ReadAllLines(script)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#') && line != "Exit()")
            .ToList();
        var lines = Lines(run.Output);
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(2), run.Error);
            Assert.That(expectedLines, Has.Count.EqualTo(9));
            Assert.That(lines.Select(line => Property(line, "line")), Is.EqualTo(expectedLines));
            Assert.That(run.Output, Does.Not.Contain("CONSOLE BOOKING APP"));
        });
    }

    /// <summary>Each non-empty stdout line read as JSON; fails the test on a line that is not.</summary>
    private static List<JsonDocument> Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => JsonDocument.Parse(line))
            .ToList();

    private static string? Property(JsonDocument line, string name) => line.RootElement.GetProperty(name).GetString();
}
