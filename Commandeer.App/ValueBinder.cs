using System.Globalization;
using System.Reflection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.App;

/// <summary>
/// Turns text into a typed value: a string, an enum or a type that parses itself (<see cref="IParsable{TSelf}"/>),
/// each optionally nullable, read with the invariant culture. Console's command lines bind their arguments through
/// it, and a tool built on <see cref="AppBuilder"/> alone can use it for its own text (design D50).
/// </summary>
/// <remarks>
/// <see cref="CanBind"/> says whether a type is supported, <see cref="TryBind"/> converts and
/// <see cref="TypeName"/> names the type in a message such as "'abc' is not a valid whole number". Enums are matched
/// by member name, ignoring case; a number that names no member is refused. The text is converted as given: trim it
/// first if spaces around it should not count.
/// </remarks>
public static class ValueBinder
{
    private static readonly MethodInfo TryParseMethod =
        typeof(ValueBinder).GetMethod(nameof(TryParse), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>
    /// Whether text can be bound to <paramref name="type"/>: a string, an enum or an <see cref="IParsable{TSelf}"/>
    /// of itself, or the nullable form of one of them. Console checks this for every command parameter at startup.
    /// </summary>
    /// <param name="type">The target type.</param>
    /// <returns><see langword="true"/> when <see cref="TryBind"/> can convert text to it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
    public static bool CanBind(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var target = Nullable.GetUnderlyingType(type) ?? type;

        return target == typeof(string)
               || target.IsEnum
               || target.GetInterfaces().Any(i => i.IsGenericType
                                                  && i.GetGenericTypeDefinition() == typeof(IParsable<>)
                                                  && i.GetGenericArguments()[0] == target);
    }

    /// <summary>
    /// Converts <paramref name="text"/> to <paramref name="type"/> (see <see cref="CanBind"/>), with the invariant
    /// culture. For a nullable type the value is of its underlying type.
    /// </summary>
    /// <param name="text">The text, converted as given.</param>
    /// <param name="type">The target type; one that <see cref="CanBind"/> accepts.</param>
    /// <param name="value">The typed value, or null when the text does not convert.</param>
    /// <returns>Whether the text converted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="type"/> is null.</exception>
    /// <exception cref="ArgumentException"><see cref="CanBind"/> refuses <paramref name="type"/>.</exception>
    public static bool TryBind(string text, Type type, out object? value)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!CanBind(type))
            throw new ArgumentException(
                $"{type} cannot be bound from text: use a string, an enum or a type that implements IParsable<T> of itself.",
                nameof(type));

        var target = Nullable.GetUnderlyingType(type) ?? type;
        var bound = TryConvert(text, target, out value);
        if (!bound)
            value = null;
        return bound;
    }

    /// <summary>
    /// The type's name as messages show it: "whole number" for <see cref="int"/>, <see cref="long"/> and
    /// <see cref="uint"/>, "date or date range" for <see cref="DateRange"/>, otherwise the type's own name. A nullable
    /// type is named by its underlying type.
    /// </summary>
    /// <param name="type">The target type.</param>
    /// <returns>The name for messages, such as "whole number" or "Decimal".</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
    public static string TypeName(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var target = Nullable.GetUnderlyingType(type) ?? type;

        return target == typeof(int) || target == typeof(long) || target == typeof(uint) ? "whole number"
            : target == typeof(DateRange) ? "date or date range"
            : target.Name;
    }

    /// <summary>Converts text to a type that is not nullable and that <see cref="CanBind"/> accepts.</summary>
    /// <param name="text">The text.</param>
    /// <param name="type">The target type.</param>
    /// <param name="value">The value when the text converted.</param>
    /// <returns>Whether the text converted.</returns>
    private static bool TryConvert(string text, Type type, out object? value)
    {
        if (type == typeof(string))
        {
            value = text;
            return true;
        }

        if (type.IsEnum)
            return Enum.TryParse(type, text, ignoreCase: true, out value) && Enum.IsDefined(type, value);

        var arguments = new object?[] { text, null };
        var parsed = (bool)TryParseMethod.MakeGenericMethod(type).Invoke(null, arguments)!;
        value = arguments[1];
        return parsed;
    }

    /// <summary>Calls <typeparamref name="T"/>'s own <see cref="IParsable{TSelf}.TryParse"/>.</summary>
    /// <typeparam name="T">The parsable type.</typeparam>
    /// <param name="text">The text.</param>
    /// <param name="value">The parsed value, boxed.</param>
    /// <returns>Whether the text parsed.</returns>
    private static bool TryParse<T>(string text, out object? value) where T : IParsable<T>
    {
        var parsed = T.TryParse(text, CultureInfo.InvariantCulture, out var result);
        value = result;
        return parsed;
    }
}
