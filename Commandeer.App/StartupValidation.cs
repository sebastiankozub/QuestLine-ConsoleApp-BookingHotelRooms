using System.Collections;
using System.ComponentModel;
using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Commandeer.App;

/// <summary>
/// Runs FluentValidation's <see cref="IValidator{T}"/> for an app's startup values before its
/// <see cref="AppBuilder.OnStart"/> work (P9, design D50): the record bound with <see cref="AppBuilder.Arguments{T}"/>
/// and each options class bound with <see cref="AppBuilder.Options{T}"/>. The validators come from the app's services;
/// every message is collected and reported in one <see cref="StartupException"/>.
/// </summary>
/// <remarks>
/// App does not use Cqrs's validation behaviour: it resolves the validators itself, so App needs only FluentValidation.
/// Like Cqrs's <c>ValidationBehavior</c>, it resolves them in a scope (F32): one scope for every check, disposed
/// before <see cref="ThrowIfInvalidAsync"/> returns or throws, so a scoped validator, or one taking a scoped service
/// such as a <c>DbContext</c>, lives only for the validation, and a provider that validates scopes accepts it. A
/// validator that throws is a fault, not a refused value: its exception comes out unchanged.
/// </remarks>
internal static class StartupValidation
{
    /// <summary>
    /// The messages of every <see cref="IValidator{T}"/> registered for <typeparamref name="T"/>, run with
    /// <see cref="IValidator{T}.ValidateAsync"/> in registration order, each prefixed with <c>&lt;section&gt;: </c>
    /// when <paramref name="section"/> is given.
    /// </summary>
    /// <typeparam name="T">The validated type: the startup-argument record or an options class.</typeparam>
    /// <param name="services">The services the validators come from: a scope of the app's.</param>
    /// <param name="value">The value to validate.</param>
    /// <param name="section">The options' section, or null for the startup-argument record, whose messages stay as
    /// they are.</param>
    /// <returns>The messages, in the order the validators and their rules give them; empty when the value is valid or
    /// no validator is registered.</returns>
    public static async Task<IReadOnlyList<string>> MessagesAsync<T>(
        IServiceProvider services, T value, string? section)
    {
        var messages = new List<string>();

        foreach (var validator in services.GetServices<IValidator<T>>())
        {
            var result = await validator.ValidateAsync(new ValidationContext<T>(value));
            messages.AddRange(result.Errors.Select(e => section is null ? e.ErrorMessage : $"{section}: {e.ErrorMessage}"));
        }

        return messages;
    }

    /// <summary>
    /// The messages for the options class <typeparamref name="T"/> bound from <paramref name="section"/>, read through
    /// <see cref="IOptions{TOptions}"/> as a service takes them. A value the configuration binder cannot convert is a
    /// message of its own (F33), and then the validators do not run for the class.
    /// </summary>
    /// <remarks>
    /// When reading the options throws <see cref="InvalidOperationException"/>, <see cref="ConversionProblems"/> looks
    /// for the values that caused it; when it finds none (a collection, or a property with a non-public setter), the
    /// exception comes out unchanged.
    /// </remarks>
    /// <typeparam name="T">The options class.</typeparam>
    /// <param name="services">The services the options and validators come from: a scope of the app's.</param>
    /// <param name="configuration">The configuration section the options were bound from.</param>
    /// <param name="section">The section's key as the app gave it; it prefixes each message.</param>
    /// <returns>The prefixed messages, as <see cref="MessagesAsync{T}"/> gives them, or the conversion problems.</returns>
    /// <exception cref="InvalidOperationException">The binder failed and no value that cannot be converted was found.
    /// </exception>
    public static Task<IReadOnlyList<string>> OptionsMessagesAsync<T>(
        IServiceProvider services, IConfiguration configuration, string section)
        where T : class
    {
        T value;
        try
        {
            value = services.GetRequiredService<IOptions<T>>().Value;
        }
        catch (InvalidOperationException)
        {
            var problems = ConversionProblems(typeof(T), configuration, path: null)
                .Select(problem => $"{section}: {problem}")
                .ToList();
            if (problems.Count == 0)
                throw;

            return Task.FromResult<IReadOnlyList<string>>(problems);
        }

        return MessagesAsync(services, value, section);
    }

    /// <summary>
    /// The values in <paramref name="configuration"/> that the configuration binder cannot convert for
    /// <paramref name="type"/>'s public settable properties, nested classes followed recursively, each as
    /// <c>'&lt;text&gt;' is not a valid &lt;type&gt; for &lt;Property[:Nested]&gt;.</c> with the type named by
    /// <see cref="ValueBinder.TypeName"/>. Strings and collections are not looked at, and a nested class only when
    /// its section has values, so a class that refers to itself is walked no deeper than the configuration goes.
    /// </summary>
    /// <param name="type">The options class, or a class nested in it.</param>
    /// <param name="configuration">The section <paramref name="type"/> is bound from.</param>
    /// <param name="path">The path of <paramref name="type"/> under the options class, or null for the class itself.
    /// </param>
    /// <returns>The problems, in property order.</returns>
    private static IEnumerable<string> ConversionProblems(Type type, IConfiguration configuration, string? path)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var propertyType = property.PropertyType;
            if (property.GetIndexParameters().Length > 0
                || propertyType == typeof(string)
                || typeof(IEnumerable).IsAssignableFrom(propertyType))
                continue;

            var child = configuration.GetSection(property.Name);
            var name = path is null ? property.Name : $"{path}:{property.Name}";

            if (TypeDescriptor.GetConverter(propertyType).CanConvertFrom(typeof(string)))
            {
                if (property.SetMethod is not { IsPublic: true } || child.Value is not { } text)
                    continue;

                string? problem = null;
                try
                {
                    _ = configuration.GetValue(propertyType, property.Name);
                }
                catch (InvalidOperationException)
                {
                    problem = $"'{text}' is not a valid {ValueBinder.TypeName(propertyType)} for {name}.";
                }

                if (problem is not null)
                    yield return problem;
            }
            else if (propertyType.IsClass && child.GetChildren().Any())
            {
                // Only a section with values is followed: the configuration is finite, so a class that refers to
                // itself, or a type graph that loops, cannot recurse without end.
                foreach (var problem in ConversionProblems(propertyType, child, name))
                    yield return problem;
            }
        }
    }

    /// <summary>
    /// Runs every check in order, with the services of one <see cref="IServiceScope"/> of
    /// <paramref name="services"/>, disposes that scope, and throws one <see cref="StartupException"/> with all their
    /// messages when any failed.
    /// </summary>
    /// <param name="services">The app's built services; the checks get a scope of them.</param>
    /// <param name="checks">The checks: the startup-argument record's first, then each options class's in the order
    /// they were bound.</param>
    /// <param name="usage">The usage line for the exception.</param>
    /// <returns>A task that completes when every value is valid.</returns>
    /// <exception cref="StartupException">A validator refused a value; every message is listed.</exception>
    public static async Task ThrowIfInvalidAsync(
        IServiceProvider services,
        IEnumerable<Func<IServiceProvider, Task<IReadOnlyList<string>>>> checks,
        string usage)
    {
        var problems = new List<string>();
        await using (var scope = services.CreateAsyncScope())
        {
            foreach (var check in checks)
                problems.AddRange(await check(scope.ServiceProvider));
        }

        if (problems.Count > 0)
            throw new StartupException(problems, usage);
    }
}
