using System.Diagnostics.CodeAnalysis;

namespace Commandeer.Cmd;

/// <summary>
/// One thing a <c>-p</c> run (or the <c>-r</c> client) executes, in the order given: a line (<c>-p "line"</c>) or a script
/// file (<c>-p --script file</c>). A script is read whole when the arguments are checked (<see cref="TryReadScript"/>,
/// design D34), so nothing reads the file later. Read by <see cref="ProcessArguments"/> and <see cref="ClientArguments"/>,
/// run by <see cref="ProcessRunner"/> and <see cref="Attach.AttachClient"/>.
/// </summary>
internal sealed class ProcessItem
{
    private readonly IReadOnlyList<string> _lines;

    private ProcessItem(string? line, string? scriptPath, IReadOnlyList<string> lines)
    {
        Line = line;
        ScriptPath = scriptPath;
        _lines = lines;
    }

    /// <summary>The line to run; null for a script.</summary>
    public string? Line { get; }

    /// <summary>The script file the lines were read from; null for a line.</summary>
    public string? ScriptPath { get; }

    /// <summary>An item that runs one line.</summary>
    /// <param name="line">The line, as given after <c>-p</c> or <c>-r</c>.</param>
    /// <returns>The item.</returns>
    public static ProcessItem ForLine(string line) => new(line, scriptPath: null, [line]);

    /// <summary>
    /// Reads a script file whole, without blank lines and lines whose first non-blank character is <c>#</c> (design
    /// D27). A file that cannot be read (gone since it was found, locked, a folder, or not open to this user) is a misuse
    /// of the switches (design D34), not a fault.
    /// </summary>
    /// <param name="path">The script file, as given after <c>--script</c>.</param>
    /// <param name="item">The item with the script's lines; null when the file could not be read.</param>
    /// <param name="misuse">
    /// <c>Cannot read script file &lt;path&gt;: &lt;reason&gt;.</c> for exit code 64, the reason being the exception's
    /// message without its full stop; null when the file was read.
    /// </param>
    /// <returns>True when the file was read.</returns>
    public static bool TryReadScript(
        string path, [NotNullWhen(true)] out ProcessItem? item, [NotNullWhen(false)] out string? misuse)
    {
        try
        {
            var lines = File.ReadAllLines(path)
                .Where(line => line.Trim() is { Length: > 0 } text && !text.StartsWith('#'))
                .ToList();
            item = new ProcessItem(line: null, path, lines);
            misuse = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            item = null;
            misuse = $"Cannot read script file {path}: {ex.Message.TrimEnd().TrimEnd('.')}.";
            return false;
        }
    }

    /// <summary>The lines this item runs: the line itself, or the script's lines as they were read.</summary>
    /// <returns>The lines, in order; the script file is not read again.</returns>
    public IEnumerable<string> Lines() => _lines;
}
