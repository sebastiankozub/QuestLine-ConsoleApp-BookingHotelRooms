using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace QuickConsole.Abstractions;

/// <summary>
/// An inclusive range of days, written as <c>yyyyMMdd</c> or <c>yyyyMMdd-yyyyMMdd</c>.
/// Ends given in reverse order are swapped.
/// </summary>
public readonly record struct DateRange : IParsable<DateRange>
{
    private const string DayFormat = "yyyyMMdd";

    public DateOnly From { get; }
    public DateOnly To { get; }

    public DateRange(DateOnly from, DateOnly to) => (From, To) = from <= to ? (from, to) : (to, from);

    public static DateRange Parse(string s, IFormatProvider? provider) =>
        TryParse(s, provider, out var range)
            ? range
            : throw new FormatException($"'{s}' is not a valid date or date range.");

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
