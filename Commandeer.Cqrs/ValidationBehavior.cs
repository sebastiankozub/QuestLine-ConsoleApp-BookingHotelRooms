using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The built-in <see cref="IPipelineBehavior{TRequest, TResponse}"/> at <see cref="BehaviorOrder.Validation"/>
/// (design D37): runs every FluentValidation <see cref="IValidator{T}"/> registered for the request and stops an
/// invalid one with a single <see cref="Error.Validation"/> that lists every failure.
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(
///     Microsoft.Extensions.DependencyInjection.IServiceCollection, System.Reflection.Assembly[])"/>
/// registers it once for every request.
/// </summary>
/// <remarks>
/// The validators run in registration order, each to the end of its own rules, so the caller gets all failures at
/// once. The error's message is the failures' messages joined by one space, and each failure is an
/// <see cref="ErrorDetail"/> whose field is the property path in camelCase ("Stay.To" becomes "stay.to"; a rule on
/// the whole request has an empty field). Validators are resolved inside <see cref="HandleAsync"/>, so a validator
/// that cannot be built, or that throws, is a fault for <see cref="ExceptionBehavior{TRequest, TResponse}"/>.
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TResponse">The handler's response type.</typeparam>
/// <param name="services">The request's own DI scope, where its validators are resolved.</param>
internal sealed class ValidationBehavior<TRequest, TResponse>(IServiceProvider services)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <inheritdoc />
    public int Order => BehaviorOrder.Validation;

    /// <summary>
    /// Validates <paramref name="request"/> with every registered validator and calls <paramref name="next"/> only
    /// when none of them reports a failure.
    /// </summary>
    /// <param name="request">The request being sent.</param>
    /// <param name="next">The behaviours inside this one and the handler.</param>
    /// <param name="cancellationToken">The caller's token, passed on to asynchronous rules.</param>
    /// <returns>What <paramref name="next"/> returned, or the <see cref="Error.Validation"/> failure.</returns>
    public async Task<Result<TResponse>> HandleAsync(
        TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
    {
        var validators = services.GetServices<IValidator<TRequest>>().ToList();
        if (validators.Count == 0)
            return await next();

        var failures = new List<ValidationFailure>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(new ValidationContext<TRequest>(request), cancellationToken);
            failures.AddRange(result.Errors);
        }

        if (failures.Count == 0)
            return await next();

        var details = failures.Select(f => new ErrorDetail(Field(f.PropertyName), f.ErrorMessage)).ToArray();
        return Result.Failure<TResponse>(
            Error.Validation(string.Join(" ", failures.Select(f => f.ErrorMessage)), details));
    }

    /// <summary>
    /// Turns FluentValidation's property path into a detail field: the first letter of each dot-separated segment
    /// lower-cased, so "Stay.To" becomes "stay.to" and "Items[0].Name" becomes "items[0].name".
    /// </summary>
    /// <param name="propertyName">The failure's property path; null or empty for a rule on the whole request.</param>
    /// <returns>The camelCase path, or an empty string.</returns>
    internal static string Field(string? propertyName) =>
        string.IsNullOrEmpty(propertyName)
            ? ""
            : string.Join('.', propertyName.Split('.').Select(s => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..]));
}
