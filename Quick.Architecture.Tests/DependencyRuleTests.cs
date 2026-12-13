namespace Quick.Architecture.Tests;

/// <summary>
/// Checks the package graph of design 2.2: the rule itself on made-up graphs, and the built framework
/// assemblies against <see cref="DependencyRule.Allowed"/>.
/// </summary>
public class DependencyRuleTests
{
    private static IReadOnlyDictionary<string, IEnumerable<string>> Graph(params (string From, string[] To)[] edges) =>
        edges.ToDictionary(e => e.From, e => (IEnumerable<string>)e.To);

    /// <summary>The built assembly's name and its references, read from compiled metadata.</summary>
    private static IReadOnlyDictionary<string, IEnumerable<string>> GraphOf(System.Reflection.Assembly assembly) =>
        new Dictionary<string, IEnumerable<string>>
        {
            [assembly.GetName().Name!] = assembly.GetReferencedAssemblies().Select(r => r.Name!).ToArray(),
        };

    [Test]
    public void Abstractions_references_no_framework_assembly()
    {
        var assembly = typeof(Quick.Cqrs.Abstractions.Result).Assembly;

        Assert.That(assembly.GetName().Name, Is.EqualTo("Quick.Cqrs.Abstractions"));
        Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
    }

    [Test]
    public void Cqrs_references_only_abstractions()
    {
        var assembly = typeof(Quick.Cqrs.CqrsServiceCollectionExtensions).Assembly;

        Assert.That(assembly.GetName().Name, Is.EqualTo("Quick.Cqrs"));
        Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
    }

    [Test]
    public void Console_references_only_cqrs_and_abstractions()
    {
        var assembly = typeof(Quick.Console.QuickConsoleApp).Assembly;

        Assert.That(assembly.GetName().Name, Is.EqualTo("Quick.Console"));
        Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
    }

    [Test]
    public void Forbidden_reference_is_reported()
    {
        var violations = DependencyRule.Check(Graph(
            ("Quick.Cqrs", ["Quick.Cqrs.Abstractions", "Quick.Console"])));

        Assert.That(violations, Is.EqualTo(new[] { "Quick.Cqrs must not reference Quick.Console" }));
    }

    [Test]
    public void Reference_from_the_base_is_reported()
    {
        var violations = DependencyRule.Check(Graph(("Quick.Cqrs.Abstractions", ["Quick.Cqrs"])));

        Assert.That(violations, Is.EqualTo(new[] { "Quick.Cqrs.Abstractions must not reference Quick.Cqrs" }));
    }

    [Test]
    public void Unknown_framework_assembly_is_reported()
    {
        var violations = DependencyRule.Check(Graph(("Quick.Cmd", ["Quick.Console"])));

        Assert.That(violations, Is.EqualTo(new[] { "Quick.Cmd has no row in the dependency rule" }));
    }

    [Test]
    public void Non_framework_references_are_ignored()
    {
        var violations = DependencyRule.Check(Graph(
            ("Quick.Console", ["Quick.Cqrs", "System.Text.Json", "Microsoft.Extensions.DependencyInjection"])));

        Assert.That(violations, Is.Empty);
    }
}
