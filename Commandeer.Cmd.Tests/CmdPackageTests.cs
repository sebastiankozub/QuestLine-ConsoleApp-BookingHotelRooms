using System.Reflection;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// Checks that this test project is wired to the <c>Commandeer.Cmd</c> package (design 2.2, D26), so it runs
/// in CI before the <c>-p</c> runner and the attach pipe add real tests here.
/// </summary>
public class CmdPackageTests
{
    [Test]
    public void Tests_run_against_the_cmd_assembly()
    {
        var assembly = Assembly.Load("Commandeer.Cmd");

        Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.Cmd"));
    }
}
