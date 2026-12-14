using System.Reflection;

namespace Commandeer.Architecture.Tests;

/// <summary>
/// Checks that each framework assembly's public types live under its root namespace, which is the
/// assembly's (and the package's) name; see <see cref="DependencyRule.Allowed"/> for the assemblies.
/// </summary>
public class NamingTests
{
    private static IEnumerable<Assembly> FrameworkAssemblies() =>
    [
        typeof(Commandeer.Cqrs.Abstractions.Result).Assembly,
        typeof(Commandeer.Cqrs.CqrsServiceCollectionExtensions).Assembly,
        typeof(Commandeer.Console.CommandeerApp).Assembly,
        Assembly.Load("Commandeer.Cmd"),
        Assembly.Load("Commandeer.Asp"),
    ];

    [TestCaseSource(nameof(FrameworkAssemblies))]
    public void Public_types_live_under_the_assembly_name(Assembly assembly)
    {
        var root = assembly.GetName().Name!;

        var outside = assembly.GetExportedTypes()
            .Where(t => t.Namespace != root && t.Namespace?.StartsWith(root + ".", StringComparison.Ordinal) != true)
            .Select(t => t.FullName)
            .ToArray();

        Assert.That(outside, Is.Empty);
    }
}
