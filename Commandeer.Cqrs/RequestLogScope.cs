using System.Collections;

namespace Commandeer.Cqrs;

/// <summary>
/// The scope <see cref="LoggingBehavior{TRequest, TResponse}"/> opens around a request's one line (design D41, F26):
/// the line's <c>RequestName</c>, <c>Outcome</c> and <c>DurationMs</c> as structured values, and the text
/// "BookRoom NotFound 3 ms" for a formatter that prints a scope with <see cref="ToString"/>.
/// </summary>
/// <remarks>
/// A bare <see cref="KeyValuePair{TKey, TValue}"/> array carries the same values, but the simple console formatter
/// with <c>IncludeScopes</c> prints it as the array's type name; this type keeps the values for structured providers
/// and reads as text for the others.
/// </remarks>
/// <param name="requestName">The request type's name, such as <c>BookRoom</c>.</param>
/// <param name="outcome">The outcome code: <c>Succeeded</c> or the failure's <see cref="Abstractions.Error.Code"/>.</param>
/// <param name="durationMs">The request's duration in whole milliseconds.</param>
internal sealed class RequestLogScope(string requestName, string outcome, long durationMs)
    : IReadOnlyList<KeyValuePair<string, object?>>
{
    /// <summary>The number of values: always three.</summary>
    public int Count => 3;

    /// <summary>Gets a value by position, in the order <c>RequestName</c>, <c>Outcome</c>, <c>DurationMs</c>.</summary>
    /// <param name="index">The position, 0 to 2.</param>
    /// <returns>The key and value at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not 0, 1 or 2.</exception>
    public KeyValuePair<string, object?> this[int index] => index switch
    {
        0 => new("RequestName", requestName),
        1 => new("Outcome", outcome),
        2 => new("DurationMs", durationMs),
        _ => throw new ArgumentOutOfRangeException(nameof(index), index, "A request's scope holds three values."),
    };

    /// <summary>Enumerates the three values in the order of the indexer.</summary>
    /// <returns>An enumerator over <c>RequestName</c>, <c>Outcome</c> and <c>DurationMs</c>.</returns>
    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
    {
        for (var i = 0; i < Count; i++)
            yield return this[i];
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The scope as text, such as "BookRoom NotFound 3 ms".</summary>
    /// <returns>The request's name, outcome and duration separated by single spaces.</returns>
    public override string ToString() => $"{requestName} {outcome} {durationMs} ms";
}
