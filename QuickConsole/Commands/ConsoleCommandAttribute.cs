namespace QuickConsole.Commands;

/// <summary>
/// Optional console metadata of a request. Without it the command is named after the request type,
/// minus a trailing "Query" or "Command".
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ConsoleCommandAttribute(string? name = null) : Attribute
{
    public string? Name { get; } = name;

    public string[] Aliases { get; set; } = [];

    /// <summary>Overrides the generated usage text, for example to show a date format.</summary>
    public string? Usage { get; set; }
}
