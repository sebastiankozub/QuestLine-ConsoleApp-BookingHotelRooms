using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Commandeer.App.Tests;

/// <summary>
/// <see cref="AppBuilder"/>'s configuration (P8, design D50): the command line as part of
/// <see cref="AppBuilder.Configuration"/>, settings files added with <see cref="AppBuilder.AddSettingsFile"/> before it,
/// sections bound with <see cref="AppBuilder.Options{T}"/>, <see cref="IConfiguration"/> in the services and
/// <see cref="AppBuilder.Environment"/>.
/// </summary>
[NonParallelizable]
public sealed class AppConfigurationTests
{
    /// <summary>The options the tests bind from the section <c>UserInterface</c>.</summary>
    private sealed class WidthOptions
    {
        /// <summary>A number with a default, to see a value bound or left alone.</summary>
        public int Width { get; set; } = 40;

        /// <summary>A text, to see which file it came from.</summary>
        public string Title { get; set; } = "";
    }

    private List<string> _files = null!;
    private string? _environmentBefore;
    private string _currentDirectoryBefore = null!;

    [SetUp]
    public void SetUp()
    {
        _files = [];
        _environmentBefore = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        _currentDirectoryBefore = Directory.GetCurrentDirectory();
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", _environmentBefore);
        Directory.SetCurrentDirectory(_currentDirectoryBefore);
        foreach (var file in _files)
            File.Delete(file);
    }

    [Test]
    public void Command_line_is_part_of_configuration()
    {
        var app = AppBuilder.Create(["--UserInterface:Width", "80", "-p", "X()"]);

        Assert.Multiple(() =>
        {
            Assert.That(app.Configuration["UserInterface:Width"], Is.EqualTo("80"));
            Assert.That(app.Configuration["p"], Is.Null);
            Assert.That(app.Configuration.AsEnumerable().Select(pair => pair.Key),
                Is.EquivalentTo(new[] { "UserInterface", "UserInterface:Width" }));
        });
    }

    [Test]
    public async Task Configuration_resolves_as_IConfiguration()
    {
        var app = AppBuilder.Create(["--UserInterface:Width", "80"]);

        await using var services = await app.BuildAsync();

        var configuration = services.GetRequiredService<IConfiguration>();
        Assert.Multiple(() =>
        {
            Assert.That(configuration["UserInterface:Width"], Is.EqualTo("80"));
            Assert.That(configuration, Is.SameAs(app.Configuration));
        });
    }

    [Test]
    public async Task Command_line_wins_over_a_settings_file()
    {
        var file = WriteSettings("""{"UserInterface":{"Width":60,"Title":"File"}}""");
        var app = AppBuilder.Create(["--UserInterface:Width", "80"]);
        app.AddSettingsFile(file);
        app.Options<WidthOptions>("UserInterface");

        await using var services = await app.BuildAsync();

        var options = services.GetRequiredService<IOptions<WidthOptions>>().Value;
        Assert.Multiple(() =>
        {
            Assert.That(options.Width, Is.EqualTo(80));
            Assert.That(options.Title, Is.EqualTo("File"));
        });
    }

    [Test]
    public async Task Later_settings_file_wins_and_calls_chain()
    {
        var first = WriteSettings("""{"UserInterface":{"Title":"First"}}""");
        var second = WriteSettings("""{"UserInterface":{"Title":"Second"}}""");
        var app = AppBuilder.Create([]);

        var returned = app.AddSettingsFile(first).AddSettingsFile(second);
        app.Options<WidthOptions>("UserInterface");
        await using var services = await app.BuildAsync();

        Assert.Multiple(() =>
        {
            Assert.That(returned, Is.SameAs(app));
            Assert.That(services.GetRequiredService<IOptions<WidthOptions>>().Value.Title, Is.EqualTo("Second"));
        });
    }

    [Test]
    public void Value_set_in_code_survives_a_later_settings_file()
    {
        var file = WriteSettings("""{"UserInterface":{"Width":60,"Title":"File"}}""");
        var app = AppBuilder.Create(["--UserInterface:Width", "80"]);
        app.Configuration["Commandeer:Attach:Enabled"] = "false";
        app.Configuration["UserInterface:Title"] = "Code";

        app.AddSettingsFile(file);

        Assert.Multiple(() =>
        {
            Assert.That(app.Configuration["Commandeer:Attach:Enabled"], Is.EqualTo("false"));
            Assert.That(app.Configuration["UserInterface:Title"], Is.EqualTo("Code"));
            Assert.That(app.Configuration["UserInterface:Width"], Is.EqualTo("80"));
        });
    }

    [Test]
    public void Invalid_settings_file_is_refused_and_adds_nothing()
    {
        var good = WriteSettings("""{"UserInterface":{"Title":"Good"}}""");
        var bad = WriteSettings("""{"UserInterface":{"Title":""");
        var app = AppBuilder.Create([]);
        app.AddSettingsFile(good);

        Assert.Multiple(() =>
        {
            Assert.That(() => app.AddSettingsFile(bad), Throws.InstanceOf<InvalidDataException>());
            Assert.That(app.Configuration["UserInterface:Title"], Is.EqualTo("Good"));
        });
    }

    [Test]
    public void Relative_path_is_found_next_to_the_app()
    {
        var relative = WriteSettings("""{"UserInterface":{"Title":"Next to the app"}}""");
        var temp = Directory.CreateTempSubdirectory("commandeer-p8-").FullName;
        var absolute = Path.Combine(temp, "absolute.json");
        File.WriteAllText(absolute, """{"UserInterface":{"Width":70}}""");
        Directory.SetCurrentDirectory(temp);

        try
        {
            var app = AppBuilder.Create([]);
            app.AddSettingsFile(relative).AddSettingsFile(absolute);

            Assert.Multiple(() =>
            {
                Assert.That(app.Configuration["UserInterface:Title"], Is.EqualTo("Next to the app"));
                Assert.That(app.Configuration["UserInterface:Width"], Is.EqualTo("70"));
            });
        }
        finally
        {
            Directory.SetCurrentDirectory(_currentDirectoryBefore);
            File.Delete(absolute);
            Directory.Delete(temp);
        }
    }

    [Test]
    public void Missing_optional_file_is_no_error_missing_required_file_is()
    {
        var app = AppBuilder.Create([]);

        app.AddSettingsFile("missing-p8.json", optional: true);

        Assert.Multiple(() =>
        {
            Assert.That(app.Configuration.AsEnumerable(), Is.Empty);
            Assert.That(() => app.AddSettingsFile("missing-p8.json"),
                Throws.InstanceOf<FileNotFoundException>().With.Message.Contains("missing-p8.json"));
        });
    }

    [Test]
    public void Settings_file_goes_after_the_command_line_when_the_app_removed_the_settings_source()
    {
        var file = WriteSettings("""{"UserInterface":{"Width":60}}""");
        var app = AppBuilder.Create(["--UserInterface:Width", "80"]);
        RemoveSettingsSource(app);
        app.Configuration["Commandeer:Attach:Enabled"] = "false";

        app.AddSettingsFile(file);

        Assert.Multiple(() =>
        {
            Assert.That(app.Configuration["UserInterface:Width"], Is.EqualTo("60"));
            Assert.That(app.Configuration["Commandeer:Attach:Enabled"], Is.EqualTo("false"));
            Assert.That(app.Configuration.Sources[^1], Is.InstanceOf<MemoryConfigurationSource>());
        });
    }

    [Test]
    public void Fallback_reads_the_settings_file_once()
    {
        var file = WriteSettings("""{"UserInterface":{"Width":60}}""");
        var app = AppBuilder.Create([]);
        RemoveSettingsSource(app);

        app.AddSettingsFile(file);
        File.Delete(Path.Combine(AppContext.BaseDirectory, file));

        Assert.Multiple(() =>
        {
            Assert.That(() => ((IConfigurationRoot)app.Configuration).Reload(), Throws.Nothing);
            Assert.That(app.Configuration["UserInterface:Width"], Is.EqualTo("60"));
            Assert.That(app.Configuration.Sources.OfType<FileConfigurationSource>(), Is.Empty);
            Assert.That(app.Configuration.Sources[^1], Is.InstanceOf<MemoryConfigurationSource>()
                .With.Property(nameof(MemoryConfigurationSource.InitialData))
                .EquivalentTo(new Dictionary<string, string?> { ["UserInterface:Width"] = "60" }));
        });
    }

    [Test]
    public void Bad_file_refused_on_the_fallback_keeps_values_set_in_code()
    {
        var bad = WriteSettings("""{"UserInterface":{"Title":""");
        var good = WriteSettings("""{"UserInterface":{"Width":60}}""");
        var app = AppBuilder.Create([]);
        RemoveSettingsSource(app);
        app.Configuration["UserInterface:Title"] = "Code";
        var sourcesBefore = app.Configuration.Sources.Count;

        Assert.Multiple(() =>
        {
            Assert.That(() => app.AddSettingsFile(bad), Throws.InstanceOf<InvalidDataException>());
            Assert.That(app.Configuration["UserInterface:Title"], Is.EqualTo("Code"));
            Assert.That(app.Configuration.Sources, Has.Count.EqualTo(sourcesBefore));
            Assert.That(() => app.Configuration["X"] = "y", Throws.Nothing);
            Assert.That(() => app.AddSettingsFile(good), Throws.Nothing);
            Assert.That(app.Configuration["UserInterface:Width"], Is.EqualTo("60"));
        });
    }

    [Test]
    public void Missing_file_on_the_fallback_adds_nothing_or_throws()
    {
        var app = AppBuilder.Create([]);
        RemoveSettingsSource(app);
        app.Configuration["UserInterface:Title"] = "Code";
        var sourcesBefore = app.Configuration.Sources.Count;

        app.AddSettingsFile("missing-f31.json", optional: true);

        Assert.Multiple(() =>
        {
            Assert.That(app.Configuration.Sources, Has.Count.EqualTo(sourcesBefore));
            Assert.That(() => app.AddSettingsFile("missing-f31.json"),
                Throws.InstanceOf<FileNotFoundException>().With.Message.Contains("missing-f31.json"));
            Assert.That(app.Configuration.Sources, Has.Count.EqualTo(sourcesBefore));
            Assert.That(app.Configuration["UserInterface:Title"], Is.EqualTo("Code"));
        });
    }

    /// <summary>Takes Commandeer's settings source out of the app's configuration, as an app that rearranges the
    /// sources would.</summary>
    /// <param name="app">The builder whose source to remove.</param>
    private static void RemoveSettingsSource(AppBuilder app) =>
        app.Configuration.Sources.Remove(app.Configuration.Sources.OfType<SettingsFilesSource>().Single());

    [Test]
    public async Task Missing_section_binds_defaults()
    {
        var app = AppBuilder.Create([]);

        var builder = app.Options<WidthOptions>("UserInterface");
        await using var services = await app.BuildAsync();

        Assert.Multiple(() =>
        {
            Assert.That(builder, Is.InstanceOf<OptionsBuilder<WidthOptions>>());
            Assert.That(builder.Name, Is.EqualTo(Options.DefaultName));
            Assert.That(services.GetRequiredService<IOptions<WidthOptions>>().Value.Width, Is.EqualTo(40));
        });
    }

    [TestCase(null, null, "Production")]
    [TestCase("", "", "Production")]
    [TestCase("Staging", null, "Staging")]
    [TestCase("Staging", "", "Staging")]
    [TestCase(null, "Dev", "Dev")]
    [TestCase("Staging", "Dev", "Dev")]
    public void Environment_from_the_command_line_then_the_variable_then_Production(
        string? variable, string? argument, string expected)
    {
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", variable);
        string[] args = argument is null ? [] : ["--environment", argument];

        var app = AppBuilder.Create(args);

        Assert.That(app.Environment, Is.EqualTo(expected));
    }

    [Test]
    public void Bad_section_or_path_is_refused()
    {
        var app = AppBuilder.Create([]);

        Assert.Multiple(() =>
        {
            Assert.That(() => app.Options<WidthOptions>(null!), Throws.ArgumentNullException);
            Assert.That(() => app.Options<WidthOptions>(""), Throws.ArgumentException);
            Assert.That(() => app.AddSettingsFile(null!), Throws.ArgumentNullException);
            Assert.That(() => app.AddSettingsFile(""), Throws.ArgumentException);
        });
    }

    /// <summary>Writes a settings file into <see cref="AppContext.BaseDirectory"/> under a unique name.</summary>
    /// <param name="json">The file's content.</param>
    /// <returns>The file's name, relative to <see cref="AppContext.BaseDirectory"/>.</returns>
    private string WriteSettings(string json)
    {
        var name = $"p8-{Guid.NewGuid():N}.json";
        var path = Path.Combine(AppContext.BaseDirectory, name);
        File.WriteAllText(path, json);
        _files.Add(path);
        return name;
    }
}
