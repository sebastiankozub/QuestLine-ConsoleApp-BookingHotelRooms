using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace WeatherWebTest;

/// <summary>
/// The chart page at <c>/</c> and its vendored Chart.js, served from the app's <c>wwwroot</c> with no CDN (slice W2,
/// rows 8–10, design D35).
/// </summary>
public sealed partial class ChartPageTests
{
    private WeatherWebApp _app = null!;

    [SetUp]
    public void SetUp() => _app = new WeatherWebApp();

    [TearDown]
    public void TearDown() => _app.Dispose();

    [Test]
    public async Task Root_serves_the_chart_page_without_a_cdn()
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync("/");
        var page = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
            Assert.That(page, Does.Contain("/lib/chart.js/chart.umd.js"));
            Assert.That(page, Does.Contain("/api/cities"));
            Assert.That(page, Does.Contain("/api/forecast"));
            Assert.That(page, Does.Not.Contain("http://").And.Not.Contain("https://"), "no CDN or other URL");
        });
    }

    [Test]
    public async Task Vendored_chart_js_is_served_with_its_licence()
    {
        using var http = _app.CreateClient();

        var response = await http.GetAsync("/lib/chart.js/chart.umd.js");
        var script = await response.Content.ReadAsStringAsync();
        var webRoot = _app.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Does.EndWith("javascript"));
            Assert.That(Banner().IsMatch(script), Is.True, "Chart.js 4.x banner at the start");
            Assert.That(File.Exists(Path.Combine(webRoot, "lib", "chart.js", "LICENSE.md")), Is.True, "licence");
        });
    }

    [Test]
    public void Readme_names_the_vendored_chart_js_version()
    {
        var weather = WeatherFolder();
        var script = File.ReadAllText(Path.Combine(weather, "WeatherWeb", "wwwroot", "lib", "chart.js", "chart.umd.js"));
        var readme = File.ReadAllText(Path.Combine(weather, "README.md"));

        var banner = Banner().Match(script);

        Assert.That(banner.Success, Is.True, "Chart.js 4.x banner at the start");
        Assert.That(readme, Does.Contain($"Chart.js {banner.Groups["version"].Value}"));
    }

    /// <summary>Chart.js's licence banner at the start of <c>chart.umd.js</c>, with its 4.x.y version.</summary>
    [GeneratedRegex(@"\A/\*!\s*\*\s*Chart\.js v(?<version>4\.\d+\.\d+)\b")]
    private static partial Regex Banner();

    /// <summary><c>samples/Weather</c>, found by walking up from the test's folder.</summary>
    /// <returns>The folder's full path.</returns>
    private static string WeatherFolder()
    {
        for (var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "Weather");
            if (File.Exists(Path.Combine(candidate, "README.md")))
                return candidate;
        }

        throw new AssertionException("samples/Weather/README.md not found above the test folder.");
    }
}
