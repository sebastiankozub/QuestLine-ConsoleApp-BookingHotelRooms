namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// Something that happened, such as a room that was booked, raised by a command handler through
/// <see cref="IEventCollector"/> and handled by every <see cref="IEventHandler{TEvent}"/> of its exact type once the
/// <see cref="ICommand"/> or <see cref="ICommand{TResponse}"/> has succeeded.
/// </summary>
/// <remarks>
/// A marker: implement it on an immutable record that names what happened in the past tense, such as
/// <c>RoomBooked</c>. Events are published in process, in the request's DI scope; there is no outbox, retry or
/// delivery to other processes.
/// </remarks>
public interface IEvent;

/// <summary>
/// Reacts to one event type after the command that raised it has succeeded, for example to keep a read model
/// current. Handlers are found by the same assembly scan as <see cref="IRequestHandler{TRequest, TResponse}"/>; an
/// event may have any number of them, and they run in registration order.
/// </summary>
/// <remarks>
/// Only handlers of the event's exact runtime type run: a handler of a base type or of <see cref="IEvent"/> does
/// not receive its subtypes. A handler runs in the command's DI scope, so it shares the command handler's scoped
/// services. An exception thrown here is logged with the handler, event and command names; it does not undo the
/// command, change its reply or stop the other handlers and events. Raising a further event from here through
/// <see cref="IEventCollector"/> is refused with an <see cref="InvalidOperationException"/>; a command sent from here
/// through <see cref="ICommandDispatcher"/> runs nested in the same scope and publishes its own events once it
/// succeeds.
/// </remarks>
/// <typeparam name="TEvent">The event this handler reacts to.</typeparam>
public interface IEventHandler<in TEvent> where TEvent : IEvent
{
    /// <summary>
    /// Reacts to <paramref name="event"/>. Called once per raised event, after the command succeeded and after the
    /// app's behaviours inside the event step have returned a success.
    /// </summary>
    /// <param name="event">The event the command handler raised.</param>
    /// <param name="cancellationToken">Never cancelled: the command has succeeded, so its events are always
    /// delivered, even when the caller has given up since.</param>
    /// <returns>A task that completes when the reaction is done.</returns>
    Task HandleAsync(TEvent @event, CancellationToken cancellationToken = default);
}

/// <summary>
/// Collects the events a command handler raises, for publishing to their <see cref="IEventHandler{TEvent}"/>s once
/// the <see cref="ICommand"/> or <see cref="ICommand{TResponse}"/> has succeeded. Take it in the handler's
/// constructor; there is one collector per top-level request, shared by the requests nested in it.
/// </summary>
/// <remarks>
/// Events are published in the order they were raised. A command that fails, whether its handler returns a failure,
/// throws, or an app behaviour turns its result into a failure, publishes none of them. Events raised while a query
/// is handled are not published. The events of a command sent from inside another command's handler wait for that
/// outer command and are published with its own, only once it succeeds.
/// </remarks>
public interface IEventCollector
{
    /// <summary>Records <paramref name="event"/> for publishing after the command succeeds.</summary>
    /// <param name="event">What happened.</param>
    /// <exception cref="ArgumentNullException"><paramref name="event"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The request's events are already being published, that is, an
    /// <see cref="IEventHandler{TEvent}"/> is raising it; or it is raised outside a request's handler (an app
    /// behaviour running outside the built-in event behaviour, or a scope the app created), where it would never be
    /// published.</exception>
    void Raise(IEvent @event);
}
