using System.Collections;
using QuickConsole.Abstractions;

namespace QuickConsole.Commands;

internal static class DefaultResultFormatter
{
    public static string Format(object? response) => response switch
    {
        null => string.Empty,
        Unit => "OK",
        string text => text,
        IEnumerable items => string.Concat(items.Cast<object?>().Select(item => $"{item}{Environment.NewLine}")),
        _ => response.ToString() ?? string.Empty,
    };
}
