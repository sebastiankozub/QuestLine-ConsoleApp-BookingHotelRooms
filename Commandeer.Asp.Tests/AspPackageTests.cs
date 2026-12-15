using System.Reflection;

namespace Commandeer.Asp.Tests;

/// <summary>
/// Checks that this test project is wired to the <c>Commandeer.Asp</c> package (design 2.2, D35), so it runs
/// in CI before the generic-host integration (R4) adds real tests here.
/// </summary>
public sealed class AspPackageTests
{
    [Test]
    public void Tests_run_against_the_asp_assembly()
    {
        var assembly = Assembly.Load("Commandeer.Asp");

        Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.Asp"));
    }
}
