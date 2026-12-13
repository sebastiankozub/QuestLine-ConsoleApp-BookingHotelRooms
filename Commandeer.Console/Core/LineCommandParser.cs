using System.Text.RegularExpressions;

namespace Commandeer.Console.Core;

/// <summary>
/// Splits a line of the form <c>Name(arg1, arg2)</c> into its name and raw arguments. It knows nothing about
/// which commands exist; <see cref="ConsoleCommands"/> looks the name up and binds the arguments.
/// </summary>
internal sealed class LineCommandParser
{
    private static readonly Regex Pattern = new(@"^(\w+)\s*\(([^)]*)?\)$", RegexOptions.Compiled);

    /// <summary>Parses one line. Surrounding whitespace is ignored and every argument is trimmed.</summary>
    /// <param name="command">The line as typed.</param>
    /// <returns>
    /// The command name and its arguments split on commas; <c>Name()</c> gives a single empty argument. A
    /// malformed line gives an empty name and no arguments.
    /// </returns>
    public (string CommandName, string[] Parameters) Parse(string command)
    {
        var match = Pattern.Match(command.Trim());

        if (!match.Success)
            return ("", []);

        var commandName = match.Groups[1].Value.Trim();
        var parameters = match.Groups[2].Value.Split(',').Select(p => p.Trim()).ToArray();

        return (commandName, parameters);
    }
}
