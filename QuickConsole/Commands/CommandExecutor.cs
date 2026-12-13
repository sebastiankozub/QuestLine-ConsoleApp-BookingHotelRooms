using Microsoft.Extensions.DependencyInjection;
using QuickConsole.Abstractions;

namespace QuickConsole.Commands;

/// <summary>Sends a bound request and formats the response; hides the generic types from the console loop.</summary>
internal abstract class CommandExecutor
{
    public abstract Task<Result<string>> ExecuteAsync(object request, IServiceProvider services, CancellationToken cancellationToken);
}

internal sealed class CommandExecutor<TRequest, TResponse> : CommandExecutor where TRequest : IRequest<TResponse>
{
    public override async Task<Result<string>> ExecuteAsync(object request, IServiceProvider services, CancellationToken cancellationToken)
    {
        var typedRequest = (TRequest)request;

        var dispatcher = services.GetRequiredService<IDispatcher>();
        var result = await dispatcher.SendAsync(typedRequest, cancellationToken);
        if (result.IsFailure)
            return Result.Failure<string>(result.Error);

        await using var scope = services.CreateAsyncScope();
        var formatter = scope.ServiceProvider.GetService<IResultFormatter<TRequest, TResponse>>();

        return formatter is null
            ? DefaultResultFormatter.Format(result.Value)
            : formatter.Format(typedRequest, result.Value);
    }
}
