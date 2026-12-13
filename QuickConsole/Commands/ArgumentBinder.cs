using System.Globalization;
using System.Reflection;
using QuickConsole.Abstractions;

namespace QuickConsole.Commands;

/// <summary>Builds a request from the positional text arguments of a command line.</summary>
internal static class ArgumentBinder
{
    private static readonly MethodInfo TryParseMethod =
        typeof(ArgumentBinder).GetMethod(nameof(TryParse), BindingFlags.NonPublic | BindingFlags.Static)!;

    public static bool CanBind(Type type)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;

        return target == typeof(string)
               || target.IsEnum
               || target.GetInterfaces().Any(i => i.IsGenericType
                                                  && i.GetGenericTypeDefinition() == typeof(IParsable<>)
                                                  && i.GetGenericArguments()[0] == target);
    }

    public static string DisplayName(string parameterName) => char.ToLowerInvariant(parameterName[0]) + parameterName[1..];

    public static Result<object> Bind(CommandDescriptor command, string[] arguments)
    {
        // "Name()" is parsed as a single empty argument
        arguments = arguments is [""] ? [] : arguments.Select(a => a.Trim()).ToArray();

        var parameters = command.Constructor.GetParameters();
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

        return command.Constructor.Invoke(values);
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
