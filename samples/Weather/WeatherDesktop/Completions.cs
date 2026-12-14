using Commandeer.Console;

namespace WeatherDesktop;

/// <summary>
/// The auto-complete list of <see cref="ForecastForm"/>'s text box, built from
/// <see cref="ICommandSession.Commands"/>: typing <c>Fo</c> offers <c>Forecast(</c>.
/// </summary>
internal static class Completions
{
    /// <summary>Each command name once, followed by an opening parenthesis, sorted by name.</summary>
    /// <param name="commands">The commands the session knows, the built-ins included.</param>
    /// <returns>The entries for the text box's auto-complete source.</returns>
    public static string[] From(IEnumerable<CommandInfo> commands) =>
        commands.Select(c => c.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(name => name + "(").ToArray();
}
