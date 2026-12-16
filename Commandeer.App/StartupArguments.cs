using System.Reflection;

namespace Commandeer.App;

/// <summary>
/// Binds an app's startup arguments to a record for <see cref="AppBuilder.Arguments{T}"/> (P2, design D50): each
/// constructor parameter is a <c>--name value</c> argument, matched ignoring case and converted with
/// <see cref="ValueBinder"/>; a parameter with a default value is optional. Every problem is reported at once in a
/// <see cref="StartupException"/> with the usage line built from the record.
/// </summary>
/// <remarks>
/// The arguments are read the way configuration's command-line source reads them (<c>--name value</c>,
/// <c>--name=value</c>, <c>/name value</c> and <c>name=value</c>; single-dash keys are not the app's and a key without
/// a value is skipped), so a key binds here exactly when it shows up in the app's configuration. A key written with
/// <c>:</c> is configuration and <c>--environment</c> is the app's environment, so neither is an unknown argument.
/// </remarks>
internal static class StartupArguments
{
    /// <summary>The argument that names the app's environment, which no record declares (design D50).</summary>
    private const string Environment = "environment";

    /// <summary>
    /// The record's one public constructor, after checking that <see cref="ValueBinder"/> can bind each of its
    /// parameters: a record that cannot be bound is the app's mistake, so it fails as Console's command registry does.
    /// </summary>
    /// <param name="type">The record type.</param>
    /// <returns>The constructor to bind.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="type"/> has not exactly one public constructor, or a parameter's type cannot be bound from text.
    /// </exception>
    public static ConstructorInfo Constructor(Type type)
    {
        var constructors = type.GetConstructors();
        if (constructors.Length != 1)
            throw new InvalidOperationException(
                $"Startup arguments {type.Name}: {type.Name} needs exactly one public constructor.");

        var unsupported = constructors[0].GetParameters().FirstOrDefault(p => !ValueBinder.CanBind(p.ParameterType));
        if (unsupported is not null)
            throw new InvalidOperationException(
                $"Startup arguments {type.Name}: parameter '{unsupported.Name}' has type {unsupported.ParameterType.Name}, which is not IParsable<T>.");

        return constructors[0];
    }

    /// <summary>
    /// The usage line for <paramref name="constructor"/>'s parameters: <c>Usage: &lt;app&gt; --name &lt;name&gt;</c>
    /// for each one in order, an optional one in brackets. The app is the entry assembly's name, or the process's when
    /// there is no entry assembly.
    /// </summary>
    /// <param name="constructor">The record's constructor, from <see cref="Constructor"/>.</param>
    /// <returns>
    /// The usage line, such as <c>Usage: ConsoleBookingApp --hotels &lt;hotels&gt; [--nights &lt;nights&gt;]</c>.
    /// </returns>
    public static string Usage(ConstructorInfo constructor)
    {
        var arguments = constructor.GetParameters().Select(p =>
        {
            var name = DisplayName(p);
            return p.HasDefaultValue ? $"[--{name} <{name}>]" : $"--{name} <{name}>";
        });

        return string.Join(" ", arguments.Prepend(UsageWithoutArguments));
    }

    /// <summary>
    /// The usage line of an app that declares no startup-argument record: <c>Usage: &lt;app&gt;</c> alone, the app
    /// named as in <see cref="Usage"/>. A <see cref="StartupException"/> for invalid settings of such an app shows it
    /// (P9).
    /// </summary>
    public static string UsageWithoutArguments =>
        "Usage: " + (Assembly.GetEntryAssembly()?.GetName().Name
                     ?? Path.GetFileNameWithoutExtension(System.Environment.ProcessPath)
                     ?? "app");

    /// <summary>
    /// Binds <paramref name="args"/> to the record: a value for every required parameter, each value converted, and no
    /// key the record lacks. Problems are listed missing first, then badly typed, both in parameter order, then unknown
    /// keys in command-line order.
    /// </summary>
    /// <param name="constructor">The record's constructor, from <see cref="Constructor"/>.</param>
    /// <param name="args">
    /// The app's own arguments, without Commandeer's switches (<see cref="CommandeerSwitches.RemoveFrom"/>).
    /// </param>
    /// <returns>The record.</returns>
    /// <exception cref="StartupException">
    /// An argument is missing, badly typed or unknown; every problem is listed.
    /// </exception>
    public static object Bind(ConstructorInfo constructor, IReadOnlyList<string> args)
    {
        var parameters = constructor.GetParameters();
        var given = Pairs(args);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in given)
            values[key] = value;

        var missing = new List<string>();
        var badlyTyped = new List<string>();
        var bound = new object?[parameters.Length];

        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var name = DisplayName(parameter);

            if (!values.TryGetValue(parameter.Name!, out var text) || text.Length == 0)
            {
                if (parameter.HasDefaultValue)
                    bound[i] = parameter.DefaultValue;
                else
                    missing.Add($"--{name} is missing.");
            }
            else if (ValueBinder.TryBind(text, parameter.ParameterType, out var value))
                bound[i] = value;
            else
                badlyTyped.Add($"'{text}' is not a valid {ValueBinder.TypeName(parameter.ParameterType)} for --{name}.");
        }

        var unknown = given
            .Select(pair => pair.Key)
            .Where(key => !key.Contains(':')
                          && !key.Equals(Environment, StringComparison.OrdinalIgnoreCase)
                          && !parameters.Any(p => key.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(key => $"--{key} is not an argument of this app.");

        var problems = missing.Concat(badlyTyped).Concat(unknown).ToList();
        if (problems.Count > 0)
            throw new StartupException(problems, Usage(constructor));

        return constructor.Invoke(bound);
    }

    /// <summary>The name an argument is written with: the parameter's name with a lower-case first letter.</summary>
    /// <param name="parameter">A constructor parameter.</param>
    /// <returns>The name without dashes, such as <c>bookingsFile</c>.</returns>
    private static string DisplayName(ParameterInfo parameter) =>
        char.ToLowerInvariant(parameter.Name![0]) + parameter.Name[1..];

    /// <summary>
    /// The <c>key, value</c> pairs in <paramref name="args"/>, in order, read as configuration's command-line source
    /// reads them (see the remarks on <see cref="StartupArguments"/>).
    /// </summary>
    /// <param name="args">The app's own arguments.</param>
    /// <returns>Each key, without its leading dashes, with its value.</returns>
    private static List<KeyValuePair<string, string>> Pairs(IReadOnlyList<string> args)
    {
        var pairs = new List<KeyValuePair<string, string>>();

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            var start = argument.StartsWith("--", StringComparison.Ordinal) ? 2
                : argument.StartsWith('-') || argument.StartsWith('/') ? 1
                : 0;
            var separator = argument.IndexOf('=');

            // a single dash needs a switch mapping, which the app's arguments do not have: skipped on its own
            if (start == 1 && argument[0] == '-')
                continue;

            if (separator >= 0)
                pairs.Add(new(argument[start..separator], argument[(separator + 1)..]));
            else if (start > 0 && i + 1 < args.Count)
                pairs.Add(new(argument[start..], args[++i]));
        }

        return pairs;
    }
}
