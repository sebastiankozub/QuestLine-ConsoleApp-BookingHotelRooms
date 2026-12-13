using System.Globalization;
using System.Reflection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Commands;

/// <summary>
/// Builds a request from the positional text arguments of a command line, using the constructor captured in a
/// <see cref="CommandDescriptor"/> by <see cref="CommandRegistry"/>.
/// </summary>
internal static class ArgumentBinder
{
    private static readonly MethodInfo TryParseMethod =
        typeof(ArgumentBinder).GetMethod(nameof(TryParse), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>
    /// Whether a constructor parameter of <paramref name="type"/> can be bound from text: a string, an enum or an
    /// <see cref="IParsable{TSelf}"/> type, optionally nullable. <see cref="CommandRegistry"/> checks this at startup.
    /// </summary>
    /// <param name="type">The parameter's declared type.</param>
    /// <returns><see langword="true"/> when <see cref="Bind"/> can convert text to it.</returns>
    public static bool CanBind(Type type)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;

        return target == typeof(string)
               || target.IsEnum
               || target.GetInterfaces().Any(i => i.IsGenericType
                                                  && i.GetGenericTypeDefinition() == typeof(IParsable<>)
                                                  && i.GetGenericArguments()[0] == target);
    }

    /// <summary>The parameter name as shown in usage text and messages: camelCase, e.g. <c>hotelId</c>.</summary>
    /// <param name="parameterName">A constructor parameter's name; not empty.</param>
    /// <returns>The name with its first letter in lower case.</returns>
    public static string DisplayName(string parameterName) => char.ToLowerInvariant(parameterName[0]) + parameterName[1..];

    /// <summary>
    /// Converts <paramref name="arguments"/> to the types of <see cref="CommandDescriptor.Parameters"/> and calls
    /// <see cref="CommandDescriptor.Create"/>. Missing trailing arguments take their parameter's default value.
    /// </summary>
    /// <param name="command">The command being bound.</param>
    /// <param name="arguments">The raw arguments between the brackets, in order.</param>
    /// <returns>The request, or an <see cref="Error.ParseCode"/> failure naming the bad argument and the usage.</returns>
    /// <exception cref="TargetInvocationException">The request's constructor threw; <see cref="ConsoleCommands.Parse"/> reports it.</exception>
    public static Result<object> Bind(CommandDescriptor command, string[] arguments)
    {
        // "Name()" is parsed as a single empty argument
        arguments = arguments is [""] ? [] : arguments.Select(a => a.Trim()).ToArray();

        var parameters = command.Parameters;
        var required = parameters.Count(p => !p.HasDefaultValue);

        if (arguments.Length < required || arguments.Length > parameters.Length || arguments.Any(string.IsNullOrEmpty))
            return Error.Parse(WrongArgumentsMessage(command, required, parameters.Length));

        var values = new object?[parameters.Length];

        for (var i = 0; i < parameters.Length; i++)
        {
            if (i >= arguments.Length)
            {
                values[i] = parameters[i].DefaultValue;
                continue;
            }

            var type = Nullable.GetUnderlyingType(parameters[i].ParameterType) ?? parameters[i].ParameterType;

            if (!TryConvert(arguments[i], type, out values[i]))
                return Error.Parse(
                    $"'{arguments[i]}' is not a valid {TypeName(type)} for '{DisplayName(parameters[i].Name!)}'. Usage: {command.Usage}");
        }

        return command.Create(values);
    }

    private static string WrongArgumentsMessage(CommandDescriptor command, int required, int total)
    {
        var expected = total == 0
            ? "no parameters"
            : $"{(required == total ? $"{total}" : $"{required} to {total}")} non-empty parameters";

        return $"Expected {expected}. Usage: {command.Usage}";
    }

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

    private static bool TryParse<T>(string text, out object? value) where T : IParsable<T>
    {
        var parsed = T.TryParse(text, CultureInfo.InvariantCulture, out var result);
        value = result;
        return parsed;
    }

    private static string TypeName(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(uint) ? "whole number"
        : type == typeof(DateRange) ? "date or date range"
        : type.Name;
}
