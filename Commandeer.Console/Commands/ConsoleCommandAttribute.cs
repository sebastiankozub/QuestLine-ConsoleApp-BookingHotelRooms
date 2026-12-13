namespace Commandeer.Console.Commands;

/// <summary>
/// Optional console metadata of a request. Without it the command is named after the request type,
/// minus a trailing "Query" or "Command".
/// </summary>
/// <example><c>[ConsoleCommand("Find", Aliases = ["F"], Usage = "Find(hotelId, yyyyMMdd)")]</c></example>
/// <param name="name">The command's name; null keeps the name derived from the type.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ConsoleCommandAttribute(string? name = null) : Attribute
{
    /// <summary>The command's name, or null for the name derived from the type. Matched case-insensitively.</summary>
    public string? Name { get; } = name;

    /// <summary>
    /// Other names the command answers to. They must not clash with another command's name or alias; more can be
    /// added at startup through <see cref="CommandeerApp.Aliases"/>.
    /// </summary>
    public string[] Aliases { get; set; } = [];

    /// <summary>
    /// Overrides the generated usage text, for example to show a date format. Shown in help as
    /// <see cref="CommandInfo.Usage"/> and appended to argument errors.
    /// </summary>
    public string? Usage { get; set; }
}
