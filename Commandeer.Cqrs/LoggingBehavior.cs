using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The built-in <see cref="IPipelineBehavior{TRequest, TResponse}"/> at <see cref="BehaviorOrder.Logging"/> (design
/// D37): each request ends with one line "BookRoom ended with NotFound in 3 ms." through the app's
/// <see cref="ILoggerFactory"/>. It runs inside <see cref="ExceptionBehavior{TRequest, TResponse}"/> and outside
/// <see cref="ValidationBehavior{TRequest, TResponse}"/>;
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Assembly[])"/> registers it once for
/// every request.
/// </summary>
/// <remarks>
/// The line is at <see cref="LogLevel.Information"/> on success, <see cref="LogLevel.Error"/> for
/// <see cref="Error.UnexpectedCode"/> and <see cref="LogLevel.Warning"/> for any other failure, and it is written
/// inside a scope holding the same <c>RequestName</c>, <c>Outcome</c> and <c>DurationMs</c>. Neither the request's
/// fields nor the error's message are logged, since a message may quote a field. A fault or the caller's
/// cancellation arrives here as an exception: the line names it <see cref="Error.UnexpectedCode"/> or
/// <see cref="Error.CancelledCode"/> with <see cref="ExceptionBehavior{TRequest, TResponse}"/>'s filter, and the
/// exception is rethrown without being attached, so the exception behaviour still logs it and makes the reply.
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TResponse">The handler's response type.</typeparam>
/// <param name="loggerFactory">The app's logging; null when the app has none, and then nothing is logged.</param>
internal sealed class LoggingBehavior<TRequest, TResponse>(ILoggerFactory? loggerFactory = null)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <summary>The logger category, the same for every request type.</summary>
    internal const string Category = "Commandeer.Cqrs.LoggingBehavior";

    /// <summary>The outcome named in the line when the request succeeded.</summary>
    internal const string Succeeded = "Succeeded";

    private const string Template = "{RequestName} ended with {Outcome} in {DurationMs} ms.";

    private static readonly Action<ILogger, string, string, long, Exception?> LogInformation =
        LoggerMessage.Define<string, string, long>(LogLevel.Information, default, Template);

    private static readonly Action<ILogger, string, string, long, Exception?> LogWarning =
        LoggerMessage.Define<string, string, long>(LogLevel.Warning, default, Template);

    private static readonly Action<ILogger, string, string, long, Exception?> LogError =
        LoggerMessage.Define<string, string, long>(LogLevel.Error, default, Template);

    private readonly ILogger? _logger = loggerFactory?.CreateLogger(Category);

    /// <inheritdoc />
    public int Order => BehaviorOrder.Logging;

    /// <summary>
    /// Runs <paramref name="next"/> and logs one line with the request's name, outcome code and duration; what
    /// <paramref name="next"/> returns or throws passes through unchanged.
    /// </summary>
    /// <param name="request">The request being sent; none of its fields is logged.</param>
    /// <param name="next">The behaviours inside this one and the handler.</param>
    /// <param name="cancellationToken">The caller's token; only its cancellation is logged as cancelled.</param>
    /// <returns>What <paramref name="next"/> returned.</returns>
    public async Task<Result<TResponse>> HandleAsync(
        TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
    {
        if (_logger is null)
            return await next();

        var start = Stopwatch.GetTimestamp();
        try
        {
            var result = await next();
            Write(_logger, result.IsSuccess ? null : result.Error.Code, start);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Write(_logger, Error.CancelledCode, start);
            throw;
        }
        catch (Exception)
        {
            Write(_logger, Error.UnexpectedCode, start);
            throw;
        }
    }

    /// <summary>Writes the request's one line, inside a scope holding its three values.</summary>
    /// <param name="logger">The behaviour's logger.</param>
    /// <param name="errorCode">The failure's code; null when the request succeeded.</param>
    /// <param name="start">The <see cref="Stopwatch.GetTimestamp"/> taken before the request ran.</param>
    private static void Write(ILogger logger, string? errorCode, long start)
    {
        var name = typeof(TRequest).Name;
        var durationMs = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var outcome = errorCode ?? Succeeded;
        var log = errorCode switch
        {
            null => LogInformation,
            Error.UnexpectedCode => LogError,
            _ => LogWarning,
        };

        using var scope = logger.BeginScope(new KeyValuePair<string, object?>[]
        {
            new("RequestName", name),
            new("Outcome", outcome),
            new("DurationMs", durationMs),
        });
        log(logger, name, outcome, durationMs, null);
    }
}
