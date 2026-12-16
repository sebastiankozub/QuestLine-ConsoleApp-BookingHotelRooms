using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The scoped <see cref="IEventCollector"/>: one per top-level request's DI scope, shared by the requests nested in it,
/// so a command's events never mix with another top-level request's.
/// <see cref="EventBehavior{TRequest, TResponse}"/> opens a <see cref="Segment"/> for each request it wraps and
/// closes it when the request ends;
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Assembly[])"/> registers it.
/// </summary>
/// <remarks>
/// The open segments form a stack, one per running request, and <see cref="Raise"/> adds to the top one. A query's
/// segment is dropped when it closes, and so is a failed command's. A command that succeeds hands its events to the
/// nearest command below it that is still collecting, so they are published with that one's (design 4.4); with none,
/// it publishes them itself, and its segment then refuses <see cref="Raise"/> until it closes, which is what keeps an
/// <see cref="IEventHandler{TEvent}"/> from raising. Requests nested in one scope run one at a time, so the stack
/// needs no lock.
/// </remarks>
internal sealed class EventCollector : IEventCollector
{
    private readonly List<Segment> _segments = [];

    /// <inheritdoc />
    public void Raise(IEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        if (_segments.Count == 0)
            return;

        var top = _segments[^1];
        if (top.Publishing)
            throw new InvalidOperationException(
                $"{@event.GetType().Name} was raised while events were being published; raise events from a command handler.");

        top.Events.Add(@event);
    }

    /// <summary>Opens the segment of a request that is starting, on top of the stack.</summary>
    /// <param name="isCommand">True for a command, whose events may be published; false for a query.</param>
    /// <returns>The segment, to pass to <see cref="Complete"/> and <see cref="Close"/>.</returns>
    internal Segment Open(bool isCommand)
    {
        var segment = new Segment(isCommand);
        _segments.Add(segment);
        return segment;
    }

    /// <summary>
    /// Ends a command that succeeded: hands its events to the nearest command below it that is still collecting, or,
    /// with none, switches the segment to publishing and returns them.
    /// </summary>
    /// <param name="segment">The command's segment, on top of the stack.</param>
    /// <returns>The events to publish now, in raise order; empty when an outer command took them.</returns>
    internal IReadOnlyList<IEvent> Complete(Segment segment)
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

    /// <summary>Closes a request's segment, dropping any events still in it.</summary>
    /// <param name="segment">The segment <see cref="Open"/> returned.</param>
    internal void Close(Segment segment) => _segments.Remove(segment);

    /// <summary>The events one running request has raised so far.</summary>
    /// <param name="isCommand">True for a command, false for a query.</param>
    internal sealed class Segment(bool isCommand)
    {
        /// <summary>True for a command, whose events may be published or handed to an outer command.</summary>
        public bool IsCommand { get; } = isCommand;

        /// <summary>True once the command's events are being published; <see cref="Raise"/> is then refused.</summary>
        public bool Publishing { get; set; }

        /// <summary>The events raised while this segment was on top, in raise order.</summary>
        public List<IEvent> Events { get; } = [];
    }
}
