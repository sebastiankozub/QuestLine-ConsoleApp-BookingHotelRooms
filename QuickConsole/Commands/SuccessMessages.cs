using Microsoft.Extensions.DependencyInjection;
using QuickConsole.Abstractions;
using QuickConsole.Commands;

namespace QuickConsole;

public static class SuccessMessageExtensions
{
    /// <summary>
    /// Text the console prints when <typeparamref name="TCommand"/> succeeds, instead of "OK".
    /// It replaces any formatter registered for the command earlier.
    /// </summary>
    public static IServiceCollection AddSuccessMessage<TCommand>(this IServiceCollection services, string message)
        where TCommand : ICommand
        => services.AddSingleton<IResultFormatter<TCommand, Unit>>(new FixedMessage<TCommand>(message));

    private sealed class FixedMessage<TCommand>(string message) : IResultFormatter<TCommand, Unit>
    {
        public string Format(TCommand request, Unit response) => message;
    }
}
