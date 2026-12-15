using Microsoft.Extensions.Configuration;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// R0's point 1 (<c>docs/commandeer-aspnet.md</c> section 4): what the command-line configuration provider, the one
/// <c>WebApplication.CreateBuilder(args)</c> and <c>Host.CreateApplicationBuilder(args)</c> add without switch mappings,
/// makes of Commandeer's <c>-r</c>/<c>-p</c> items, and how <see cref="CommandeerAttach.WithoutOwnArguments"/> keeps
/// them out of it.
/// </summary>
public sealed class CommandLineConfigurationTests
{
    [Test]
    public void Switch_and_plain_line_add_no_key()
    {
        var running = Configuration(["-r", "Cities()"]);
        var process = Configuration(["-p", "Cities()"]);

        Assert.Multiple(() =>
        {
            Assert.That(Keys(running), Is.Empty);
            Assert.That(Keys(process), Is.Empty);
        });
    }

    [Test]
    public void Line_with_equals_becomes_a_stray_key()
    {
        var configuration = Configuration(["-p", "AddReading(city=Oslo)"]);

        Assert.That(Pairs(configuration), Is.EqualTo(new Dictionary<string, string?> { ["AddReading(city"] = "Oslo)" }));
    }

    [Test]
    public void Own_double_dash_switches_become_stray_keys()
    {
        var running = Configuration(["-r", "A()", "--pid", "42", "--timeout", "5"]);
        var process = Configuration(["-p", "--script", "f.cmdr", "--output", "json"]);

        Assert.Multiple(() =>
        {
            Assert.That(Pairs(running), Is.EqualTo(new Dictionary<string, string?> { ["pid"] = "42", ["timeout"] = "5" }));
            Assert.That(
                Pairs(process), Is.EqualTo(new Dictionary<string, string?> { ["script"] = "f.cmdr", ["output"] = "json" }));
        });
    }

    [Test]
    public void Continue_swallows_the_next_argument_and_short_equals_throws()
    {
        var configuration = Configuration(["-p", "A()", "--continue", "--city", "Oslo"]);

        Assert.Multiple(() =>
        {
            Assert.That(Pairs(configuration), Is.EqualTo(new Dictionary<string, string?> { ["continue"] = "--city" }));
            Assert.That(() => Configuration(["-p=A()"]), Throws.TypeOf<FormatException>());
        });
    }

    [Test]
    public void Without_own_arguments_keeps_only_the_apps()
    {
        string[] args =
            ["--city", "Oslo", "-p", "AddReading(city=Oslo)", "--continue", "-p", "--script", "f.cmdr", "--output", "json"];

        var kept = CommandeerAttach.WithoutOwnArguments(args);

        Assert.Multiple(() =>
        {
            Assert.That(kept, Is.EqualTo(new[] { "--city", "Oslo" }));
            Assert.That(Pairs(Configuration(kept)), Is.EqualTo(new Dictionary<string, string?> { ["city"] = "Oslo" }));
        });
    }

    [Test]
    public void Without_own_arguments_strips_running_switches()
    {
        var lines = CommandeerAttach.WithoutOwnArguments(
            ["-r", "A()", "--pid", "42", "--timeout", "5", "--app-account", "alice", "--urls", "http://127.0.0.1:5280"]);
        var prompt = CommandeerAttach.WithoutOwnArguments(["-r", "--app-account", "alice", "--urls", "http://127.0.0.1:5280"]);

        var expected = new Dictionary<string, string?> { ["urls"] = "http://127.0.0.1:5280" };
        Assert.Multiple(() =>
        {
            Assert.That(lines, Is.EqualTo(new[] { "--urls", "http://127.0.0.1:5280" }));
            Assert.That(prompt, Is.EqualTo(new[] { "--urls", "http://127.0.0.1:5280" }));
            Assert.That(Pairs(Configuration(lines)), Is.EqualTo(expected));
            Assert.That(Pairs(Configuration(prompt)), Is.EqualTo(expected));
        });
    }

    [Test]
    public void Without_own_arguments_drops_equals_forms_of_own_switches_only()
    {
        var kept = CommandeerAttach.WithoutOwnArguments(
            ["-p=A()", "--pid=3", "--continue=yes", "--app-account=alice", "--city=Oslo", "/region", "North"]);

        Assert.Multiple(() =>
        {
            Assert.That(kept, Is.EqualTo(new[] { "--city=Oslo", "/region", "North" }));
            Assert.That(
                Pairs(Configuration(kept)),
                Is.EqualTo(new Dictionary<string, string?> { ["city"] = "Oslo", ["region"] = "North" }));
        });
    }

    [Test]
    public void Without_own_arguments_returns_a_new_array()
    {
        string[] args =
            ["--city", "Oslo", "-p", "AddReading(city=Oslo)", "--continue", "-p", "--script", "f.cmdr", "--output", "json"];
        var copy = args.ToArray();

        var kept = CommandeerAttach.WithoutOwnArguments(args);

        Assert.Multiple(() =>
        {
            Assert.That(kept, Is.Not.SameAs(args));
            Assert.That(args, Is.EqualTo(copy));
        });
    }

    [Test]
    public void Without_own_arguments_rejects_null()
    {
        Assert.That(
            () => CommandeerAttach.WithoutOwnArguments(null!),
            Throws.ArgumentNullException.With.Property(nameof(ArgumentNullException.ParamName)).EqualTo("args"));
    }

    /// <summary>
    /// The configuration a host builds from <paramref name="args"/>: the command-line provider, no switch mappings.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The built configuration.</returns>
    private static IConfigurationRoot Configuration(string[] args) =>
        new ConfigurationBuilder().AddCommandLine(args).Build();

    /// <summary>Every key of <paramref name="configuration"/>, nested ones included.</summary>
    /// <param name="configuration">The configuration to read.</param>
    /// <returns>The keys.</returns>
    private static IEnumerable<string> Keys(IConfiguration configuration) =>
        configuration.AsEnumerable().Select(pair => pair.Key);

    /// <summary>Every key of <paramref name="configuration"/> with its value.</summary>
    /// <param name="configuration">The configuration to read.</param>
    /// <returns>The pairs, by key.</returns>
    private static Dictionary<string, string?> Pairs(IConfiguration configuration) =>
        configuration.AsEnumerable().ToDictionary(pair => pair.Key, pair => pair.Value);
}
