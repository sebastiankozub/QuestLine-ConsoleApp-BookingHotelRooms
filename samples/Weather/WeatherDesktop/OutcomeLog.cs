using System.Collections;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using WeatherSample;

namespace WeatherDesktop;

/// <summary>
/// The text <see cref="ForecastForm"/> adds to its log for each <see cref="SessionOutcome"/>: a tick or a cross,
/// the line as typed, and a failure's error inline. A forecast's value is left out, because
/// <see cref="ForecastChart"/> shows it.
/// </summary>
internal static class OutcomeLog
{
    /// <summary>Builds the log line for one outcome.</summary>
    /// <param name="outcome">An outcome the session passed to the form's <see cref="EventSink"/>.</param>
    /// <returns>
    /// <c>✗ line: message (details)</c> for a failure; <c>✓ line</c> for a forecast, <see cref="Unit"/> or no value;
    /// <c>✓ line: a, b, c</c> for a list; otherwise <c>✓ line: value</c>.
    /// </returns>
    public static string Line(SessionOutcome outcome)
    {
        if (outcome.Result.IsFailure)
            return $"✗ {outcome.Line}: {Describe(outcome.Result.Error)}";

        return outcome.Result.Value switch
        {
            null or Unit or WeatherForecast => $"✓ {outcome.Line}",
            string text => $"✓ {outcome.Line}: {text}",
            IEnumerable items => $"✓ {outcome.Line}: {string.Join(", ", items.Cast<object?>().Select(Item))}",
            var value => $"✓ {outcome.Line}: {value}",
        };
    }

    /// <summary>The error's message, followed by its details in parentheses when it has any.</summary>
    private static string Describe(Error error) =>
        error.Details.Count == 0 ? error.Message : $"{error.Message} ({string.Join("; ", error.Details)})";

    /// <summary>One list item: a command's usage for <c>Help()</c>, otherwise the item's own text.</summary>
    private static string? Item(object? item) => item is CommandInfo command ? command.Usage : item?.ToString();
}
