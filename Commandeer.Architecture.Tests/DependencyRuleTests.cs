namespace Commandeer.Architecture.Tests;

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
        var assembly = typeof(Commandeer.Cqrs.Abstractions.Result).Assembly;

        Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.Cqrs.Abstractions"));
        Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
    }

    [Test]
    public void Cqrs_references_only_abstractions()
    {
        var assembly = typeof(Commandeer.Cqrs.CqrsServiceCollectionExtensions).Assembly;

        Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.Cqrs"));
        Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
    }

    [Test]
    public void App_references_only_abstractions()
    {
        var assembly = typeof(Commandeer.App.AppBuilder).Assembly;

        Assert.Multiple(() =>
        {
            Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.App"));
            Assert.That(DependencyRule.Allowed["Commandeer.App"], Is.EqualTo(new[] { "Commandeer.Cqrs.Abstractions" }));
            Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
            Assert.That(assembly.GetReferencedAssemblies().Select(r => r.Name), Has.None.EqualTo("Commandeer.Cqrs"));
        });
    }

    [Test]
    public void App_must_not_reference_cqrs()
    {
        var violations = DependencyRule.Check(Graph(("Commandeer.App", ["Commandeer.Cqrs.Abstractions", "Commandeer.Cqrs"])));

        Assert.That(violations, Is.EqualTo(new[] { "Commandeer.App must not reference Commandeer.Cqrs" }));
    }

    /// <summary>
    /// FluentValidation is allowed in Cqrs (the validation behaviour) and App (startup validators, P9); App may take
    /// the package without using it yet, so only Cqrs is required to reference it.
    /// </summary>
    [Test]
    public void Only_cqrs_and_app_reference_fluentvalidation()
    {
        static IEnumerable<string> ReferencesOf(System.Reflection.Assembly assembly) =>
            assembly.GetReferencedAssemblies().Select(r => r.Name!);

        Assert.Multiple(() =>
        {
            Assert.That(ReferencesOf(typeof(Commandeer.Cqrs.CqrsServiceCollectionExtensions).Assembly), Has.One.EqualTo("FluentValidation"));
            foreach (var name in new[] { "Commandeer.Cqrs.Abstractions", "Commandeer.Console", "Commandeer.Cmd", "Commandeer.Asp" })
                Assert.That(ReferencesOf(System.Reflection.Assembly.Load(name)), Has.None.EqualTo("FluentValidation"), name);
        });
    }

    [Test]
    public void Console_references_only_app_cqrs_and_abstractions()
    {
        var assembly = typeof(Commandeer.Console.CommandeerApp).Assembly;

        Assert.Multiple(() =>
        {
            Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.Console"));
            Assert.That(assembly.GetReferencedAssemblies().Select(r => r.Name), Has.One.EqualTo("Commandeer.App"));
            Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
        });
    }

    [Test]
    public void Cmd_references_only_console_and_below()
    {
        var assembly = System.Reflection.Assembly.Load("Commandeer.Cmd");

        Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.Cmd"));
        Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
    }

    [Test]
    public void Asp_references_only_cmd_and_below()
    {
        var assembly = System.Reflection.Assembly.Load("Commandeer.Asp");

        Assert.That(assembly.GetName().Name, Is.EqualTo("Commandeer.Asp"));
        Assert.That(DependencyRule.Check(GraphOf(assembly)), Is.Empty);
    }

    [Test]
    public void No_framework_package_needs_the_aspnetcore_shared_framework()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Commandeer.Architecture.Tests.runtimeconfig.json");
        using var config = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var options = config.RootElement.GetProperty("runtimeOptions");
        var frameworks = options.TryGetProperty("frameworks", out var list)
            ? list.EnumerateArray().ToArray()
            : [options.GetProperty("framework")];

        Assert.That(frameworks.Select(f => f.GetProperty("name").GetString()).ToArray(), Is.EqualTo(new[] { "Microsoft.NETCore.App" }));
    }

    [Test]
    public void Console_has_no_pipe_code()
    {
        var references = typeof(Commandeer.Console.CommandeerApp).Assembly.GetReferencedAssemblies().Select(r => r.Name);

        Assert.That(references, Has.None.EqualTo("System.IO.Pipes").And.None.EqualTo("System.Net.Sockets"));
    }

    [Test]
    public void Console_shows_its_internals_to_cmd()
    {
        var friends = typeof(Commandeer.Console.CommandeerApp).Assembly
            .GetCustomAttributes(typeof(System.Runtime.CompilerServices.InternalsVisibleToAttribute), inherit: false)
            .Cast<System.Runtime.CompilerServices.InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName);

        Assert.That(friends, Has.One.EqualTo("Commandeer.Cmd"));
    }

    [Test]
    public void Forbidden_reference_is_reported()
    {
        var violations = DependencyRule.Check(Graph(
            ("Commandeer.Cqrs", ["Commandeer.Cqrs.Abstractions", "Commandeer.Console"])));

        Assert.That(violations, Is.EqualTo(new[] { "Commandeer.Cqrs must not reference Commandeer.Console" }));
    }

    [Test]
    public void Reference_from_the_base_is_reported()
    {
        var violations = DependencyRule.Check(Graph(("Commandeer.Cqrs.Abstractions", ["Commandeer.Cqrs"])));

        Assert.That(violations, Is.EqualTo(new[] { "Commandeer.Cqrs.Abstractions must not reference Commandeer.Cqrs" }));
    }

    [Test]
    public void Cmd_may_reference_console_and_below()
    {
        var violations = DependencyRule.Check(Graph(
            ("Commandeer.Cmd", ["Commandeer.Console", "Commandeer.App", "Commandeer.Cqrs", "Commandeer.Cqrs.Abstractions"])));

        Assert.That(violations, Is.Empty);
    }

    [Test]
    public void Console_must_not_reference_cmd()
    {
        var violations = DependencyRule.Check(Graph(
            ("Commandeer.Console", ["Commandeer.Cqrs", "Commandeer.Cqrs.Abstractions", "Commandeer.Cmd"])));

        Assert.That(violations, Is.EqualTo(new[] { "Commandeer.Console must not reference Commandeer.Cmd" }));
    }

    [Test]
    public void Asp_may_reference_cmd_and_below()
    {
        var violations = DependencyRule.Check(Graph(
            ("Commandeer.Asp", ["Commandeer.Cmd", "Commandeer.Console", "Commandeer.App", "Commandeer.Cqrs", "Commandeer.Cqrs.Abstractions"])));

        Assert.That(violations, Is.Empty);
    }

    [Test]
    public void Cmd_must_not_reference_asp()
    {
        var violations = DependencyRule.Check(Graph(("Commandeer.Cmd", ["Commandeer.Console", "Commandeer.Asp"])));

        Assert.That(violations, Is.EqualTo(new[] { "Commandeer.Cmd must not reference Commandeer.Asp" }));
    }

    [Test]
    public void Unknown_framework_assembly_is_reported()
    {
        var violations = DependencyRule.Check(Graph(("Commandeer.Unknown", ["Commandeer.Console"])));

        Assert.That(violations, Is.EqualTo(new[] { "Commandeer.Unknown has no row in the dependency rule" }));
    }

    [Test]
    public void Non_framework_references_are_ignored()
    {
        var violations = DependencyRule.Check(Graph(
            ("Commandeer.Console", ["Commandeer.Cqrs", "System.Text.Json", "Microsoft.Extensions.DependencyInjection"])));

        Assert.That(violations, Is.Empty);
    }
}
