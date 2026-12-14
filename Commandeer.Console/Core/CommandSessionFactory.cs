using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Console.Core;

/// <summary>
/// The <see cref="ICommandSessionFactory"/> registered by
/// <see cref="CommandeerServiceCollectionExtensions.AddCommandeer(IServiceCollection, Assembly[])"/>: builds each
/// <see cref="CommandSession"/> from the registered <see cref="ConsoleCommands"/> and <see cref="IDispatcher"/>.
/// </summary>
/// <param name="commands">The app's commands, the built-in ones included.</param>
/// <param name="dispatcher">Sends every request other than Help and Exit.</param>
internal sealed class CommandSessionFactory(ConsoleCommands commands, IDispatcher dispatcher) : ICommandSessionFactory
{
    /// <inheritdoc />
    public ICommandSession CreateSession(params IOutputSink[] outputs) => Create(outputs, owned: null);

    /// <summary>
    /// Creates a session, optionally owning <paramref name="owned"/> (the service provider <see cref="CommandeerApp"/>
    /// built for it), which it disposes with itself.
    /// </summary>
    /// <param name="outputs">Where outcomes go, in this order.</param>
    /// <param name="owned">Disposed when the session is; null when the caller owns the provider.</param>
    /// <returns>A new, open session.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outputs"/> or one of its items is null.</exception>
    public CommandSession Create(IReadOnlyList<IOutputSink> outputs, IAsyncDisposable? owned)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        if (outputs.Any(output => output is null))
            throw new ArgumentNullException(nameof(outputs), "An output is null.");

        return new CommandSession(commands, dispatcher, outputs.ToList(), owned);
    }
}
