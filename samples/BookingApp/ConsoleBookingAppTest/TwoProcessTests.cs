using System.Text.Json;

namespace ConsoleBookingAppTest;

/// <summary>
/// The built booking console as real processes: the <c>-r</c> client line before anything is built, a second process
/// driving a running console over its attach pipe (by lines and by the <c>-r</c> prompt on stdin, with two consoles
/// running, and after the console closed), and the smoke script with <c>--output json</c> (design D26, D27, D29, D33,
/// D34). The same tests run on Windows and Linux; <c>--pid</c> is always given so a console left open on the machine
/// is never picked, except where its absence is the point.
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

    /// <summary>
    /// The <c>-r</c> prompt driven through stdin (S6 and R3's manual check, design D34): each line goes to the running
    /// console once the prompt shows, a failing line does not end it, and <c>Exit()</c> ends only the prompt.
    /// </summary>
    [Test]
    public async Task Prompt_drives_the_running_console_through_stdin()
    {
        using var app = AppProcess.Start(Data);
        await app.WaitForOutputAsync("booking> ");

        using var prompt = AppProcess.Start(["-r", "--pid", app.Id.ToString()]);
        var promptText = $"ConsoleBookingApp[{app.Id}]> ";
        string[] lines = ["Help()", "Search(H1, 30, SGL)", "NoSuchCommand()", "Exit()"];
        for (var i = 0; i < lines.Length; i++)
        {
            await prompt.WaitForOutputAsync(promptText, times: i + 1);
            await prompt.WriteLineAsync(lines[i]);
        }

        var code = await prompt.WaitForExitAsync();

        var replies = Lines(prompt.Output.Replace(promptText, "\n"));
        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(0), prompt.Error);
            Assert.That(replies, Has.Count.EqualTo(3));
            Assert.That(replies.Select(reply => Property(reply, "line")), Is.EqualTo(lines[..3]));
            Assert.That(replies.Select(reply => Property(reply, "kind")), Is.EqualTo(new[] { "help", "result", "parseError" }));
            Assert.That(app.Output, Does.Match(@"\(\d{8} - \d{8},\d+\)"), "the console shows the Search outcome in booking text");
            Assert.That(app.HasExited, Is.False, "the running console keeps running after the prompt exits");
        });

        var names = replies[0].RootElement.GetProperty("value").EnumerateArray()
            .Select(command => command.GetProperty("name").GetString())
            .ToList();
        Assert.That(names, Is.SupersetOf(new[] { "Search", "Hotels" }));

        await app.WriteLineAsync("Exit()");
        Assert.That(await app.WaitForExitAsync(), Is.EqualTo(0), app.Error);
    }

    /// <summary>
    /// With two consoles running, <c>-r</c> without <c>--pid</c> names both and gives 64; <c>--pid</c> picks one
    /// (S6's manual check, design D34). Another console on the machine only adds a pid to the message.
    /// </summary>
    [Test]
    public async Task Pid_chooses_between_two_running_consoles()
    {
        using var first = AppProcess.Start(Data);
        using var second = AppProcess.Start(Data);
        await first.WaitForOutputAsync("booking> ");
        await second.WaitForOutputAsync("booking> ");

        using var unchosen = AppProcess.Start(["-r", "Hotels()"]);
        var unchosenCode = await unchosen.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(unchosenCode, Is.EqualTo(64), unchosen.Error);
            Assert.That(unchosen.Error, Does.Contain(first.Id.ToString()).And.Contain(second.Id.ToString()));
            Assert.That(unchosen.Error, Does.Contain("--pid"));
        });

        using var chosen = AppProcess.Start(["-r", "Hotels()", "--pid", second.Id.ToString()]);
        var chosenCode = await chosen.WaitForExitAsync();
        await second.WaitForOutputAsync("HotelCalifornia");

        Assert.Multiple(() =>
        {
            Assert.That(chosenCode, Is.EqualTo(0), chosen.Error);
            Assert.That(Lines(chosen.Output), Has.Count.EqualTo(1));
            Assert.That(first.Output, Does.Not.Contain("HotelCalifornia"));
        });

        await first.WriteLineAsync("Exit()");
        await second.WriteLineAsync("Exit()");
        Assert.That(await first.WaitForExitAsync(), Is.EqualTo(0), first.Error);
        Assert.That(await second.WaitForExitAsync(), Is.EqualTo(0), second.Error);
    }

    /// <summary>
    /// The console ends while a prompt waits for input: the prompt's next line gives "The running app closed the
    /// connection." and 70 (R3's manual check, design D34).
    /// </summary>
    [Test]
    public async Task Prompt_gives_70_after_the_app_closed()
    {
        using var app = AppProcess.Start(Data);
        await app.WaitForOutputAsync("booking> ");

        using var prompt = AppProcess.Start(["-r", "--pid", app.Id.ToString()]);
        await prompt.WaitForOutputAsync($"ConsoleBookingApp[{app.Id}]> ");

        await app.WriteLineAsync("Exit()");
        Assert.That(await app.WaitForExitAsync(), Is.EqualTo(0), app.Error);

        await prompt.WriteLineAsync("Hotels()");
        var code = await prompt.WaitForExitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(code, Is.EqualTo(70), prompt.Error);
            Assert.That(prompt.Error, Does.Contain("The running app closed the connection."));
        });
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
