using System.Reflection;
using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// The built-in <see cref="IPipelineBehavior{TRequest, TResponse}"/> at <see cref="BehaviorOrder.Event"/> (design
/// 4.3, D37): once a command has succeeded, publishes the events its handler raised through
/// <see cref="IEventCollector"/> to every <see cref="IEventHandler{TEvent}"/> of their exact type.
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Assembly[])"/>
/// registers it once for every request.
/// </summary>
/// <remarks>
/// It runs inside <see cref="ValidationBehavior{TRequest, TResponse}"/> and outside the app's behaviours, so events are
/// published only when the result leaving those behaviours and the handler is a success; a failure or an exception
/// drops them with the request's <see cref="EventCollector.Segment"/>. A command nested in another command, directly
/// or through a query, leaves its events to that command, so they wait for its success (design 4.4). Events go out
/// in raise order, each to its handlers in registration order, resolved from the request's scope and called with
/// <see cref="CancellationToken.None"/>, since the command's change has already happened. An exception of an event
/// handler is logged at <see cref="LogLevel.Error"/> under <see cref="Category"/> and does not stop the other
/// handlers or change the command's result. A query's events are never published.
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TResponse">The handler's response type.</typeparam>
/// <param name="events">The request's collector.</param>
/// <param name="services">The request's own DI scope, where the event handlers are resolved.</param>
/// <param name="loggerFactory">The app's logging; null when the app has none, and then a failing handler is only
/// skipped.</param>
internal sealed class EventBehavior<TRequest, TResponse>(
    EventCollector events, IServiceProvider services, ILoggerFactory? loggerFactory = null)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    /// <summary>The logger category, the same for every request type.</summary>
    internal const string Category = "Commandeer.Cqrs.EventBehavior";

    private static readonly bool IsCommand = typeof(TRequest).GetInterfaces().Any(i =>
        i == typeof(ICommand) || (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>)));

    private static readonly Action<ILogger, string, string, string, Exception?> LogFailure =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Error, default, "{EventHandler} failed handling {EventName} raised by {RequestName}.");

    private readonly ILogger? _logger = loggerFactory?.CreateLogger(Category);

    /// <inheritdoc />
    public int Order => BehaviorOrder.Event;

    /// <summary>
    /// Runs <paramref name="next"/> in a segment of its own and, for a command whose result is a success, publishes
    /// the events its handler and the commands nested in it raised, unless an outer command takes them, before
    /// returning that result.
    /// </summary>
    /// <param name="request">The request being sent.</param>
    /// <param name="next">The app's behaviours and the handler.</param>
    /// <param name="cancellationToken">The caller's token; not passed on to event handlers.</param>
    /// <returns>What <paramref name="next"/> returned.</returns>
    public async Task<Result<TResponse>> HandleAsync(
        TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
    {
        var segment = events.Open(IsCommand);
        try
        {
            var result = await next();
            if (IsCommand && result.IsSuccess)
            {
                foreach (var @event in events.Complete(segment))
                    await EventPublisher.For(@event.GetType()).PublishAsync(@event, services, Report);
            }

            return result;
        }
        finally
        {
            events.Close(segment);
        }
    }

    /// <summary>Logs one event handler's failure, if the app has logging.</summary>
    /// <param name="handler">The type of the handler that threw.</param>
    /// <param name="event">The event it was handling.</param>
    /// <param name="exception">What it threw.</param>
    private void Report(Type handler, IEvent @event, Exception exception)
    {
        if (_logger is not null)
            LogFailure(_logger, handler.Name, @event.GetType().Name, typeof(TRequest).Name, exception);
    }
}

/// <summary>
/// Calls the <see cref="IEventHandler{TEvent}"/>s of one event type, so
/// <see cref="EventBehavior{TRequest, TResponse}"/> can publish an event it knows only as <see cref="IEvent"/>.
/// Publishers are cached per event type, as <see cref="Dispatcher"/> caches its invokers per request type.
/// </summary>
internal abstract class EventPublisher
{
    private static readonly ConcurrentDictionary<Type, EventPublisher> Publishers = new();

    /// <summary>The publisher of <paramref name="eventType"/>, created on first use.</summary>
    /// <param name="eventType">The event's runtime type.</param>
    /// <returns>The cached publisher.</returns>
    public static EventPublisher For(Type eventType) => Publishers.GetOrAdd(
        eventType,
        type => (EventPublisher)Activator.CreateInstance(typeof(EventPublisher<>).MakeGenericType(type))!);

    /// <summary>
    /// Calls each handler of the event's type in registration order with <see cref="CancellationToken.None"/>; an
    /// exception of one handler goes to <paramref name="report"/> and the next handler still runs.
    /// </summary>
    /// <param name="event">The event to publish.</param>
    /// <param name="services">The request's scope.</param>
    /// <param name="report">Told about each handler that threw, with the handler's type, or with
    /// <see cref="IEventHandler{TEvent}"/> when the handlers could not be resolved.</param>
    /// <returns>A task that completes when every handler has run.</returns>
    public abstract Task PublishAsync(IEvent @event, IServiceProvider services, Action<Type, IEvent, Exception> report);
}

/// <summary>The <see cref="EventPublisher"/> of <typeparamref name="TEvent"/>.</summary>
/// <typeparam name="TEvent">The event type.</typeparam>
internal sealed class EventPublisher<TEvent> : EventPublisher where TEvent : IEvent
{
    /// <inheritdoc />
    public override async Task PublishAsync(
        IEvent @event, IServiceProvider services, Action<Type, IEvent, Exception> report)
    {
        List<IEventHandler<TEvent>> handlers;
        try
        {
            handlers = services.GetServices<IEventHandler<TEvent>>().ToList();
        }
        catch (Exception ex)
        {
            // a handler that cannot be built is reported like one that throws: the command has already succeeded
            report(typeof(IEventHandler<TEvent>), @event, ex);
            return;
        }

        foreach (var handler in handlers)
        {
            try
            {
                await handler.HandleAsync((TEvent)@event, CancellationToken.None);
            }
            catch (Exception ex)
            {
                report(handler.GetType(), @event, ex);
            }
        }
    }
}
