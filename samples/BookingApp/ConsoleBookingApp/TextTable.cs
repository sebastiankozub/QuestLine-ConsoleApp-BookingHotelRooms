namespace ConsoleBookingApp;

/// <summary>
/// Aligned text columns for the lists <see cref="BookingTextFormatter"/> shows (hotels, room types, bookings, help).
/// The sample's own helper: a built-in table for any app is the plain-text formatter's job (plan slice A7).
/// </summary>
internal static class TextTable
{
    private const string Gap = "  ";

    /// <summary>
    /// Pads each cell to the widest cell of its column, with two spaces between columns and none at the end of a
    /// line. Rows may have different lengths; a missing cell counts as empty.
    /// </summary>
    /// <param name="rows">The rows, each a list of cells.</param>
    /// <returns>One line per row, each ending in a newline; empty when there are no rows.</returns>
    public static string Of(IEnumerable<IReadOnlyList<string>> rows)
    {
        var table = rows.ToList();
        if (table.Count == 0)
            return string.Empty;

        var columns = table.Max(row => row.Count);
        var widths = Enumerable.Range(0, columns)
            .Select(column => table.Max(row => column < row.Count ? row[column].Length : 0))
            .ToArray();

        return string.Concat(table.Select(row =>
            string.Join(Gap, Enumerable.Range(0, columns)
                .Select(column => (column < row.Count ? row[column] : string.Empty).PadRight(widths[column])))
                .TrimEnd() + Environment.NewLine));
    }
}
