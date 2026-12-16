using System.Reflection;
using Commandeer.App;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Commands;

/// <summary>
/// Builds a request from the positional text arguments of a command line, using the constructor captured in a
/// <see cref="CommandDescriptor"/> by <see cref="CommandRegistry"/>. Each value is converted by
/// <see cref="ValueBinder"/> (<c>Commandeer.App</c>); this class keeps the argument counts, names and usage.
/// </summary>
internal static class ArgumentBinder
{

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

            var type = parameters[i].ParameterType;

            if (!ValueBinder.TryBind(arguments[i], type, out values[i]))
                return Error.Parse(
                    $"'{arguments[i]}' is not a valid {ValueBinder.TypeName(type)} for '{DisplayName(parameters[i].Name!)}'. Usage: {command.Usage}");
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
}
