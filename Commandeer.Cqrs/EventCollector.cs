using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The scoped <see cref="IEventCollector"/>: one per request's DI scope, so a command's events never mix with another
/// request's, and the scope's disposal drops the events of a command that failed.
/// <see cref="EventBehavior{TRequest, TResponse}"/> takes them with <see cref="TakeAll"/> once the command has
/// succeeded; <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs"/> registers it.
/// </summary>
internal sealed class EventCollector : IEventCollector
{
    private readonly List<IEvent> _events = [];

    private bool _publishing;

    /// <inheritdoc />
    public void Raise(IEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        if (_publishing)
            throw new InvalidOperationException(
                $"{@event.GetType().Name} was raised while events were being published; raise events from a command handler.");

        _events.Add(@event);
    }

    /// <summary>
    /// Returns the raised events in raise order and switches the collector to publishing, after which
    /// <see cref="Raise"/> is refused.
    /// </summary>
    /// <returns>The events raised so far; empty when none was.</returns>
    internal IReadOnlyList<IEvent> TakeAll()
    {
        _publishing = true;
        var events = _events.ToArray();
        _events.Clear();
        return events;
    }
}
