using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The outermost built-in <see cref="IPipelineBehavior{TRequest, TResponse}"/> (<see cref="BehaviorOrder.Exception"/>,
/// design D37): a fault from a behaviour inside it or from the handler becomes an <see cref="Error.UnexpectedCode"/>
/// failure with a short id, and the caller's own cancellation becomes an <see cref="Error.CancelledCode"/> failure.
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Assembly[])"/>
/// registers it once for every request.
/// </summary>
/// <remarks>
/// The user sees "An unexpected error occurred (id 3f2a9c1b)." and never the exception's message; the full exception
/// is logged at <see cref="LogLevel.Error"/> with the same id as <c>ErrorId</c>, so the id a user reports finds the
/// entry. Only an <see cref="OperationCanceledException"/> while the caller's token is cancelled is
/// <see cref="Error.Cancelled"/>; a handler's own timeout is a fault like any other. A logging provider that throws
/// on the entry is ignored (design D46): the reply with the id is returned either way.
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TResponse">The handler's response type.</typeparam>
/// <param name="loggerFactory">The app's logging; null when the app has none, and then nothing is logged.</param>
internal sealed class ExceptionBehavior<TRequest, TResponse>(ILoggerFactory? loggerFactory = null)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <summary>The logger category, the same for every request type.</summary>
    internal const string Category = "Commandeer.Cqrs.ExceptionBehavior";

    private readonly ILogger? _logger = loggerFactory?.CreateLogger(Category);

    /// <inheritdoc />
    public int Order => BehaviorOrder.Exception;

    /// <summary>
    /// Runs <paramref name="next"/> and turns what it throws into a failed result: the caller's cancellation into
    /// <see cref="Error.Cancelled"/>, anything else into <see cref="Error.Unexpected"/> with a logged id.
    /// </summary>
    /// <param name="request">The request being sent.</param>
    /// <param name="next">The behaviours inside this one and the handler.</param>
    /// <param name="cancellationToken">The caller's token; only its cancellation counts as cancelled.</param>
    /// <returns>What <paramref name="next"/> returned, or the failure that replaces its exception.</returns>
    public async Task<Result<TResponse>> HandleAsync(
        TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
    {
        try
        {
            return await next();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<TResponse>(Error.Cancelled($"{typeof(TRequest).Name} was cancelled."));
        }
        catch (Exception ex)
        {
            var id = RandomNumberGenerator.GetHexString(8, lowercase: true);
            try
            {
                _logger?.LogError(ex, "{RequestName} failed with an unexpected error (id {ErrorId}).", typeof(TRequest).Name, id);
            }
            catch (Exception)
            {
                // a broken logging provider has no other channel; the reply with the id is returned anyway (F26)
            }

            return Result.Failure<TResponse>(Error.Unexpected($"An unexpected error occurred (id {id})."));
        }
    }
}
