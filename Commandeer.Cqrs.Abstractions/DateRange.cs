using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// An inclusive range of days, written as <c>yyyyMMdd</c> or <c>yyyyMMdd-yyyyMMdd</c>.
/// Ends given in reverse order are swapped.
/// </summary>
/// <remarks>
/// Because it is <see cref="IParsable{TSelf}"/>, a request constructor can take a <see cref="DateRange"/>
/// parameter and the console binds it from text such as <c>20240901-20240903</c>; a single day is a range
/// whose <see cref="From"/> and <see cref="To"/> are equal.
/// </remarks>
public readonly record struct DateRange : IParsable<DateRange>
{
    private const string DayFormat = "yyyyMMdd";

    /// <summary>The first day of the range, never later than <see cref="To"/>.</summary>
    public DateOnly From { get; }

    /// <summary>The last day of the range, included; never earlier than <see cref="From"/>.</summary>
    public DateOnly To { get; }

    /// <summary>
    /// Creates a range covering both days. The ends may be given in either order: the earlier one becomes
    /// <see cref="From"/> and the later one <see cref="To"/>.
    /// </summary>
    /// <param name="from">One end of the range.</param>
    /// <param name="to">The other end of the range.</param>
    public DateRange(DateOnly from, DateOnly to) => (From, To) = from <= to ? (from, to) : (to, from);

    /// <summary>
    /// Parses <c>yyyyMMdd</c> or <c>yyyyMMdd-yyyyMMdd</c> into a <see cref="DateRange"/>. Use
    /// <see cref="TryParse"/> when the text comes from a user and a bad value is expected.
    /// </summary>
    /// <param name="s">The text to parse.</param>
    /// <param name="provider">Ignored: the format is always invariant.</param>
    /// <returns>The parsed range, with its ends in order.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> is not a day or a range of days.</exception>
    public static DateRange Parse(string s, IFormatProvider? provider) =>
        TryParse(s, provider, out var range)
            ? range
            : throw new FormatException($"'{s}' is not a valid date or date range.");

    /// <summary>
    /// Tries to parse <c>yyyyMMdd</c> or <c>yyyyMMdd-yyyyMMdd</c> into a <see cref="DateRange"/>.
    /// This is what the console's argument binding calls for a <see cref="DateRange"/> parameter.
    /// </summary>
    /// <param name="s">The text to parse; null fails.</param>
    /// <param name="provider">Ignored: the format is always invariant.</param>
    /// <param name="result">The parsed range on success; <c>default</c> otherwise.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> was a day or a range of days.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out DateRange result)
    {
        result = default;

        var parts = s?.Split('-', StringSplitOptions.TrimEntries) ?? [];
        if (parts.Length is not (1 or 2))
            return false;

        if (!TryParseDay(parts[0], out var from) || !TryParseDay(parts[^1], out var to))
            return false;

        result = new DateRange(from, to);
        return true;
    }

    private static bool TryParseDay(string text, out DateOnly day) =>
        DateOnly.TryParseExact(text, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
}
