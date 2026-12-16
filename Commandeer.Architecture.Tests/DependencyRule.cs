namespace Commandeer.Architecture.Tests;

/// <summary>
/// The package graph of design 2.2 as a table: for each framework assembly, the <c>Commandeer.*</c> assemblies it
/// may reference. <see cref="Check"/> compares a reference graph with the table, so the rule can be tested on
/// made-up graphs as well as on the built assemblies (see <see cref="DependencyRuleTests"/>).
/// </summary>
internal static class DependencyRule
{
    /// <summary>The prefix that marks a framework assembly; references to anything else are not checked.</summary>
    internal const string FrameworkPrefix = "Commandeer.";

    /// <summary>
    /// Each framework assembly and the framework assemblies it may reference. A new package adds its row
    /// here (N2 added App, N3 Cmd, N4 Asp).
    /// It also needs a <c>ProjectReference</c> in this test project, or the built-assembly checks never see it.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>
    {
        ["Commandeer.Cqrs.Abstractions"] = [],
        ["Commandeer.Cqrs"] = ["Commandeer.Cqrs.Abstractions"],
        ["Commandeer.App"] = ["Commandeer.Cqrs.Abstractions"],
        ["Commandeer.Console"] = ["Commandeer.App", "Commandeer.Cqrs", "Commandeer.Cqrs.Abstractions"],
        ["Commandeer.Cmd"] = ["Commandeer.Console", "Commandeer.App", "Commandeer.Cqrs", "Commandeer.Cqrs.Abstractions"],
        ["Commandeer.Asp"] = ["Commandeer.Cmd", "Commandeer.Console", "Commandeer.App", "Commandeer.Cqrs", "Commandeer.Cqrs.Abstractions"],
    };

    /// <summary>
    /// Checks a reference graph against <see cref="Allowed"/>. Only references whose name starts with
    /// <see cref="FrameworkPrefix"/> are checked.
    /// </summary>
    /// <param name="graph">Each assembly's name and the names of the assemblies it references.</param>
    /// <returns>One message per violation, empty when the graph follows the rule.</returns>
    internal static IReadOnlyList<string> Check(IReadOnlyDictionary<string, IEnumerable<string>> graph)
    {
        var violations = new List<string>();
        foreach (var (assembly, references) in graph)
        {
            if (!Allowed.TryGetValue(assembly, out var allowed))
            {
                violations.Add($"{assembly} has no row in the dependency rule");
                continue;
            }
            foreach (var reference in references.Where(r => r.StartsWith(FrameworkPrefix, StringComparison.Ordinal) && !allowed.Contains(r)))
                violations.Add($"{assembly} must not reference {reference}");
        }
        return violations;
    }
}
