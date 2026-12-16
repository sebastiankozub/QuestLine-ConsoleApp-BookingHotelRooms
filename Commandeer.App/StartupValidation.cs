using FluentValidation;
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
    /// <see cref="IOptions{TOptions}"/> as a service takes them.
    /// </summary>
    /// <typeparam name="T">The options class.</typeparam>
    /// <param name="services">The services the options and validators come from: a scope of the app's.</param>
    /// <param name="section">The section the options were bound from; it prefixes each message.</param>
    /// <returns>The prefixed messages, as <see cref="MessagesAsync{T}"/> gives them.</returns>
    public static Task<IReadOnlyList<string>> OptionsMessagesAsync<T>(IServiceProvider services, string section)
        where T : class =>
        MessagesAsync(services, services.GetRequiredService<IOptions<T>>().Value, section);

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
