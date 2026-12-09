using QuickConsole.Abstractions;

namespace QuickConsole.Handler;

public interface IHandler
{
    string DefaultHandlerName { get; }
    Task<IHandlerResult> HandleAsync(string[] parameters);
}

/// <summary>
/// Handler for state-changing actions.
/// Expected failures (bad input, rule violations) are returned as a failed <see cref="Result{T}"/>;
/// only unexpected exceptions are thrown and they are converted to an <see cref="Error.UnexpectedCode"/> failure.
/// </summary>
/// <typeparam name="T">Type returned by HandleInternalAsync. Use <see cref="Unit"/> when there is nothing to return.</typeparam>
public abstract class CommandHandler<T>(string defaultHandlerName) : IHandler where T : notnull
{
    public string DefaultHandlerName => _defaultHandlerName;

    protected readonly string _defaultHandlerName = defaultHandlerName;

    /// <summary>Formats a successful result for the console.</summary>
    public abstract CommandHandlerResult BuildResultFrom(T internalHandlerResult);

    /// <summary>Turns raw command line parameters into typed ones, or fails with a parse/validation error.</summary>
    protected abstract Task<Result<Dictionary<string, IEnumerable<object>>>> BuildParametersForHandleInternal(string[] parameters);

    protected abstract Task<Result<T>> HandleInternalAsync(Dictionary<string, IEnumerable<object>> parametersDictionary);

    public Task<IHandlerResult> HandleAsync(string[] parameters) =>
        HandlerPipeline.RunAsync(parameters, BuildParametersForHandleInternal, HandleInternalAsync,
            value => BuildResultFrom(value));
}

/// <summary>
/// Handler for read-only requests. See <see cref="CommandHandler{T}"/> for the error model.
/// </summary>
public abstract class QueryHandler<T>(string defaultHandlerName) : IHandler where T : notnull
{
    public string DefaultHandlerName => _defaultHandlerName;

    protected readonly string _defaultHandlerName = defaultHandlerName;

    /// <summary>Formats a successful result for the console.</summary>
    public abstract IHandlerResult BuildResultFrom(T internalHandlerResult);

    protected abstract Task<Result<Dictionary<string, IEnumerable<object>>>> BuildParametersForHandleInternal(string[] parameters);

    protected abstract Task<Result<T>> HandleInternalAsync(Dictionary<string, IEnumerable<object>> parametersDictionary);

    public Task<IHandlerResult> HandleAsync(string[] parameters) =>
        HandlerPipeline.RunAsync(parameters, BuildParametersForHandleInternal, HandleInternalAsync, BuildResultFrom);
}

internal static class HandlerPipeline
{
    public static async Task<IHandlerResult> RunAsync<T>(
        string[] parameters,
        Func<string[], Task<Result<Dictionary<string, IEnumerable<object>>>>> buildParameters,
        Func<Dictionary<string, IEnumerable<object>>, Task<Result<T>>> handle,
        Func<T, IHandlerResult> buildResult)
    {
        try
        {
            var parametersResult = await buildParameters(parameters);
            if (parametersResult.IsFailure)
                return new FailureHandlerResult(parametersResult.Error);

            var handleResult = await handle(parametersResult.Value);
            if (handleResult.IsFailure)
                return new FailureHandlerResult(handleResult.Error);

            return buildResult(handleResult.Value);
        }
        catch (Exception ex)
        {
            return new FailureHandlerResult(Error.Unexpected(ex.Message));
        }
    }
}
