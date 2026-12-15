using System.Xml.Linq;

namespace WeatherWebTest;

/// <summary>The weather web app reaches Commandeer only through <c>Commandeer.Asp</c> (slice W1, row 10, plan N4).</summary>
public sealed class ProjectReferenceTests
{
    [Test]
    public void WeatherWeb_references_Commandeer_only_through_Asp()
    {
        var project = XDocument.Load(WeatherWebProject());

        var references = project.Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/')))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(references.Where(r => r.StartsWith("Commandeer.")), Is.EqualTo(new[] { "Commandeer.Asp" }));
            Assert.That(references.Where(r => !r.StartsWith("Commandeer.")), Is.EqualTo(new[] { "WeatherSample" }));
        });
    }

    /// <summary><c>samples/Weather/WeatherWeb/WeatherWeb.csproj</c>, found by walking up from the test's folder.</summary>
    private static string WeatherWebProject()
    {
        for (var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "Weather", "WeatherWeb", "WeatherWeb.csproj");
            if (File.Exists(candidate))
                return candidate;
        }

        throw new AssertionException("samples/Weather/WeatherWeb/WeatherWeb.csproj not found above the test folder.");
    }
}
