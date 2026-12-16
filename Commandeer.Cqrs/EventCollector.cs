using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The scoped <see cref="IEventCollector"/>: one per top-level request's DI scope, shared by the requests nested in it,
/// so a command's events never mix with another top-level request's.
/// <see cref="EventBehavior{TRequest, TResponse}"/> opens a <see cref="Segment"/> for each request it wraps and
/// closes it when the request ends, and <see cref="Dispatcher"/> runs each attempt of an app behaviour inside it
/// through <see cref="AttemptAsync{T}"/>;
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(
///     Microsoft.Extensions.DependencyInjection.IServiceCollection, System.Reflection.Assembly[])"/>
/// registers it.
/// </summary>
/// <remarks>
/// The open segments form a stack, one per running request and one per running attempt, and <see cref="Raise"/> adds
/// to the top one. An attempt that succeeds hands its events to the segment below it; one that fails or throws drops
/// them, so a retrying behaviour publishes only the attempt that succeeded. A query's segment is dropped when it
/// closes, and so is a failed command's. A command that succeeds hands its events to the nearest command, or attempt
/// of a command, below it that is still collecting, so they are published with that one's (design 4.4) and dropped
/// with a failed attempt; with none, it publishes them itself, and its segment then refuses <see cref="Raise"/> until
/// it closes, which is what keeps an <see cref="IEventHandler{TEvent}"/> from raising. With no segment open (an app
/// behaviour outside <see cref="EventBehavior{TRequest, TResponse}"/> of a top-level request, or a scope the app
/// created) <see cref="Raise"/> throws, since the event would never be published (D42). Every member takes a lock,
/// so a handler may raise from tasks it runs in parallel.
/// </remarks>
internal sealed class EventCollector : IEventCollector
{
    private readonly object _gate = new();
    private readonly List<Segment> _segments = [];

    /// <inheritdoc />
    public void Raise(IEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        lock (_gate)
        {
            if (_segments.Count == 0)
                throw new InvalidOperationException(
                    $"{@event.GetType().Name} was raised outside a request's handler, where it would never be published; raise events from a command handler.");

            var top = _segments[^1];
            if (top.Publishing)
                throw new InvalidOperationException(
                    $"{@event.GetType().Name} was raised while events were being published; raise events from a command handler.");

            top.Events.Add(@event);
        }
    }

    /// <summary>Opens the segment of a request that is starting, on top of the stack.</summary>
    /// <param name="isCommand">True for a command, whose events may be published; false for a query.</param>
    /// <returns>The segment, to pass to <see cref="Complete"/> and <see cref="Close"/>.</returns>
    internal Segment Open(bool isCommand)
    {
        var segment = new Segment(isCommand);
        lock (_gate)
            _segments.Add(segment);
        return segment;
    }

    /// <summary>
    /// Runs one attempt of an app behaviour's <c>next</c> in a segment of its own, of the same kind as the segment
    /// below it: on a success its events go to that segment, on a failure or an exception they are dropped.
    /// </summary>
    /// <typeparam name="T">The request's response type.</typeparam>
    /// <param name="next">The attempt: the behaviours inside the caller and the handler.</param>
    /// <returns>What <paramref name="next"/> returned; it runs without a segment when no request is collecting.</returns>
    internal async Task<Result<T>> AttemptAsync<T>(Func<Task<Result<T>>> next)
    {
        Segment? attempt = null;
        lock (_gate)
        {
            if (_segments.Count > 0)
                _segments.Add(attempt = new Segment(_segments[^1].IsCommand));
        }

        if (attempt is null)
            return await next();

        try
        {
            var result = await next();
            if (result.IsSuccess)
            {
                lock (_gate)
                {
                    var index = _segments.LastIndexOf(attempt);
                    if (index > 0)
                        _segments[index - 1].Events.AddRange(attempt.Events);
                    attempt.Events.Clear();
                }
            }

            return result;
        }
        finally
        {
            Close(attempt);
        }
    }

    /// <summary>
    /// Ends a command that succeeded: hands its events to the nearest command, or attempt of a command, below it that
    /// is still collecting, or, with none, switches the segment to publishing and returns them.
    /// </summary>
    /// <param name="segment">The command's segment, on top of the stack.</param>
    /// <returns>The events to publish now, in raise order; empty when an outer command took them.</returns>
    internal IReadOnlyList<IEvent> Complete(Segment segment)
    {
        lock (_gate)
        {
            var index = _segments.LastIndexOf(segment);
            for (var i = index - 1; i >= 0; i--)
            {
                if (_segments[i] is { IsCommand: true, Publishing: false } outer)
                {
                    outer.Events.AddRange(segment.Events);
                    segment.Events.Clear();
                    return [];
                }
            }

            segment.Publishing = true;
            var events = segment.Events.ToArray();
            segment.Events.Clear();
            return events;
        }
    }

    /// <summary>Closes a request's or an attempt's segment, dropping any events still in it.</summary>
    /// <param name="segment">The segment <see cref="Open"/> or <see cref="AttemptAsync{T}"/> opened.</param>
    internal void Close(Segment segment)
    {
        lock (_gate)
            _segments.Remove(segment);
    }

    /// <summary>The events one running request, or one attempt inside it, has raised so far.</summary>
    /// <param name="isCommand">True for a command or an attempt of one, false for a query or an attempt of one.</param>
    internal sealed class Segment(bool isCommand)
    {
        /// <summary>True for a command, or an attempt of one, whose events may be published or handed on.</summary>
        public bool IsCommand { get; } = isCommand;

        /// <summary>True once the command's events are being published; <see cref="Raise"/> is then refused.</summary>
        public bool Publishing { get; set; }

        /// <summary>The events raised while this segment was on top, in raise order.</summary>
        public List<IEvent> Events { get; } = [];
    }
}
