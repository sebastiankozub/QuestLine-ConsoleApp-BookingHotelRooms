# Using the CQRS core without a console

The CQRS core (`Commandeer.Cqrs.Abstractions` and `Commandeer.Cqrs`) has no dependency on consoles or text.
A worker service, a web endpoint or a test can register the handlers and send commands and queries
directly. The text layer is an optional front end on top of the same handlers.

```csharp
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Cqrs;

var services = new ServiceCollection()
    .AddSingleton<IOrderStore, InMemoryOrderStore>()
    .AddCommandeerCqrs(typeof(ListOrdersQuery).Assembly);    // dispatchers + every handler and validator found

await using var provider = services.BuildServiceProvider();
```

## Commands and queries

Depend on the side you need, so the command/query split shows in your constructors:

```csharp
public class OrdersEndpoint(IQueryDispatcher queries, ICommandDispatcher commands)
{
    public Task<Result<IReadOnlyList<string>>> List(string customer) =>
        queries.QueryAsync(new ListOrdersQuery(customer));      // IQuery<T> only

    public Task<Result<Unit>> Cancel(int id) =>
        commands.SendAsync(new CancelOrderCommand(id));         // ICommand → Result<Unit>

    public Task<Result<int>> Place(string customer) =>
        commands.SendAsync(new PlaceOrderCommand(customer));    // ICommand<int> → Result<int>
}
```

`IQueryDispatcher` doesn't accept commands, so read-only code can't change state by accident.

`IDispatcher` is the general form that accepts any request. Use it only in code that treats commands and
queries alike. The text layer is one example: it learns the request type at run time.

All three are **the same singleton**, so the pipeline below is identical whichever you use.

## What every dispatch guarantees

- Each request runs in its **own DI scope**, except one sent from inside a handler, which shares its caller's
  (see [Chaining requests](#chaining-requests)).
- The request's validators (FluentValidation `AbstractValidator<T>`, found by the scan) all run in Commandeer's
  `ValidationBehavior` at `Order` -200. If any rule fails, every failure comes back in one `Validation` error
  with a detail per field, and the behaviours inside it and the handler aren't called.
- The behaviours you registered run around the handler (see below).
- A command's events are published once it has succeeded, by Commandeer's `EventBehavior` at `Order` -100
  (see [Events](#events)); a failed command or a query publishes none.
- An exception thrown by a behaviour or a handler comes back as an `Unexpected` failure "An unexpected error
  occurred (id 3f2a9c1b).", never with the exception's message. The full exception is logged at Error under
  the same id (`ErrorId`) through the app's `ILoggerFactory`, so the id a user reports finds the log entry;
  without logging the reply still carries an id. A console app adds its providers to `app.Logging`
  ([Logging](getting-started.md#logging)).
- When **your own** token is cancelled, the request comes back as a `Cancelled` failure "<Name> was
  cancelled." (the request type's name) instead of throwing. A handler's own timeout stays `Unexpected`.
- Commandeer's `ExceptionBehavior` does this at `Order` -400, and `AddCommandeerCqrs` always registers it. A
  behaviour of yours with a lower `Order` runs outside it: it sees these failures, and what it throws itself
  reaches your call, so it handles its own exceptions. `Order` -400 itself is reserved: pick -401 or lower to
  run outside, -399 or higher to run inside.
- Validation runs inside `ExceptionBehavior`, so an exception thrown by a validator (in a rule or its
  constructor) is `Unexpected` too.
- When the app registers an `ILoggerFactory` (a generic host always does), Commandeer's `LoggingBehavior` at
  `Order` -300 logs **one line per request**, category `Commandeer.Cqrs.LoggingBehavior`:
  "BookRoom ended with NotFound in 3 ms." (template `{RequestName} ended with {Outcome} in {DurationMs} ms.`,
  written inside a scope holding the same three properties, which the console logger with `IncludeScopes`
  prints as "=> BookRoom NotFound 3 ms"). `Outcome` is `Succeeded` or the error's code; the line is at
  Information on success, Error for `Unexpected` and Warning for any other failure, your own codes included.
  It never logs the request's fields or the error's message, since a message may quote a field. A fault
  gives this Error line and `ExceptionBehavior`'s entry, which carries the exception and its id. Without an
  `ILoggerFactory` nothing is logged. A logging provider that throws never changes a request's reply: its
  exception is ignored and the caller gets what the handler produced. To quieten the line, set the
  `Commandeer.Cqrs.LoggingBehavior` category to Warning in your logging configuration (raising all of
  `Commandeer.Cqrs` would also hide other Commandeer entries). A `CommandeerApp` always has an
  `ILoggerFactory`, with no provider until it adds one to `app.Logging`, and reads its levels from
  `Logging:LogLevel` in `app.Configuration`.
- A request with no handler gives an `Unexpected` failure. `AddCommandeerCqrs` throws at registration if a
  request has two handlers; calling it again with the same assembly changes nothing.

## Wrapping every request

To run the same code around every request, or every command (auditing, saving after a successful command,
timing), write a pipeline behaviour instead of repeating it in each handler:

```csharp
public sealed class AuditCommands<TRequest, TResponse>(IAuditLog audit)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand, IRequest<TResponse>              // commands only: queries skip it
{
    public async Task<Result<TResponse>> HandleAsync(
        TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
    {
        var result = await next();                              // the inner behaviours, then the handler
        if (result.IsSuccess)
            audit.Record(request);
        return result;
    }
}

services
    .AddCommandeerCqrs(typeof(ListOrdersQuery).Assembly)
    .AddCommandeerBehavior(typeof(AuditCommands<,>));           // open generic: every request it fits
```

- Register each behaviour yourself, with `AddCommandeerBehavior<MyBehavior>()` for a class that implements
  `IPipelineBehavior<,>` for given request types, or `AddCommandeerBehavior(typeof(MyBehavior<,>))` for an
  open generic one. Behaviours are **never scanned**: a class you did not register does not run. A type that
  is not a behaviour throws `ArgumentException` at registration.
- `Order` decides where it runs: lower runs further outside. It defaults to 0, which is inside Commandeer's
  own behaviours (exceptions at -400, logging at -300, validation at -200, events at -100), so your behaviour
  sees only valid requests, and a command's events wait until it has returned a success. A behaviour below
  -200 runs outside validation: it also sees invalid requests and their `Validation` failures. One between
  -400 and -300 runs outside logging: what it returns without calling `next` is not logged. Declare
  `public int Order => -500;` in your class to run outside them all. Equal orders run in registration order.
- A closed behaviour applies to its own request type only: `IPipelineBehavior<IAuditable, Unit>` does not
  wrap a request that implements `IAuditable`. To wrap a family of requests, write an open generic with a
  constraint, as above.
- A behaviour can stop a request by returning a failure, such as `Error.Forbidden("...")`, without calling
  `next`. The behaviours inside it and the handler don't run.
- Each request resolves new behaviour instances in its own DI scope, so a behaviour can take the same scoped
  services (a unit of work, a `DbContext`) as the handler.
- `AddCommandeerCqrs` replaces an `IDispatcher` you registered yourself: wrapping dispatch is a behaviour's
  job, not a decorator's.

## Events

A command handler announces what happened by raising an event; other handlers react to it once the command
has succeeded, for example to keep a read model current:

```csharp
public sealed record OrderPlaced(int OrderId, string Customer) : IEvent;

internal sealed class PlaceOrderHandler(IOrderStore store, IEventCollector events)
    : ICommandHandler<PlaceOrderCommand, int>
{
    public Task<Result<int>> HandleAsync(PlaceOrderCommand command, CancellationToken cancellationToken = default)
    {
        var id = store.Add(command.Customer);
        events.Raise(new OrderPlaced(id, command.Customer));    // published after the command succeeds
        return Task.FromResult(Result.Success(id));
    }
}

internal sealed class OrderTotals(ITotalsStore totals) : IEventHandler<OrderPlaced>
{
    public Task HandleAsync(OrderPlaced @event, CancellationToken cancellationToken = default)
    {
        totals.Count(@event.Customer);
        return Task.CompletedTask;
    }
}
```

- `AddCommandeerCqrs` finds every `IEventHandler<T>` in the scanned assemblies; an event may have any number
  of them. `IEventCollector` is registered for you, one per request's scope. Do **not** register your own: its
  events would never be published, so every request then fails with `Unexpected`, and the logged
  `InvalidOperationException` reads "IEventCollector is registered by the app as MyCollector, so its events
  would never be published; remove that registration: AddCommandeerCqrs registers the collector."
- Commandeer's `EventBehavior` at `Order` -100 publishes the events **after the command succeeded and its
  result passed your behaviours** (which run inside it, at 0): an app behaviour that saves after the command
  has saved before any event handler runs, and if it returns a failure the events are dropped.
- Each call of the `next` your behaviour gets is an **attempt**. An attempt that fails or throws drops the
  events raised in it, those of the commands nested in it included, even when your behaviour then retries it
  or turns the failure into a success: a retrying behaviour publishes only the events of the attempt that
  succeeded, once, and one that swallows a failed attempt publishes nothing.
- A handler may raise events from tasks it runs in parallel (`Task.WhenAll`, `Parallel.ForEachAsync`) and
  awaits before it returns; every event is kept.
- Events go out in the order they were raised, each to its handlers in registration order. Only handlers of
  the event's **exact type** run: an `IEventHandler<IEvent>` does not receive every event.
- Event handlers run in the **command's DI scope**, so they share its scoped services (a unit of work, a
  `DbContext`), and they get `CancellationToken.None`: once the command has succeeded, its events are
  delivered even if the caller has given up since.
- An event handler that throws does **not** undo the command or change its reply, and the other handlers and
  events still run. With an `ILoggerFactory` the exception is logged at Error, category
  `Commandeer.Cqrs.EventBehavior`: "OrderTotals failed handling OrderPlaced raised by PlaceOrderCommand."
  (template `{EventHandler} failed handling {EventName} raised by {RequestName}.`). When the event's handlers
  cannot be built (a missing dependency), that is logged the same way, naming `IEventHandler<OrderPlaced>`, and
  none of that event's handlers run. A logging provider that throws on this entry is ignored: the reply stays
  the command's.
- A command that fails, whether its handler returns a failure or throws, publishes nothing. Events raised
  while a **query** is handled are never published.
- Raising an event from an event handler is refused: `Raise` throws `InvalidOperationException`, which is
  logged as that handler's failure. Raise events from a command handler. An event handler that sends a command
  is fine: the command runs nested (see below), and its events are published as soon as it succeeds.
- Raising outside a request's handler is refused too, since the event would never be published: from an app
  behaviour running outside `EventBehavior` (`Order` below -100) of a top-level request, or from a scope your code
  created itself. `Raise` throws `InvalidOperationException` "OrderPlaced was raised outside a request's handler,
  where it would never be published; raise events from a command handler."; in a behaviour the request then fails
  with `Unexpected`, before its handler runs if it raised before `next()`, or after it, with the command's events
  already published, if it raised after `next()` returned. In a nested request the caller's events are still being
  collected, so such a behaviour's event goes out with the caller's.
- An app behaviour must not call `next()` concurrently (hedging: two attempts at once). Its attempts share the
  request's scope and events, as nested requests do, so call `next()` again only after the previous call ended.

## Chaining requests

When one piece of work needs two requests, such as "book a room, then read the booking", there are four
places to put the second step. Take the first that fits.

**1. Compose at the call site.** Whoever starts the work (an endpoint, a service, a form) sends each request
and chains the results; the first failure stops the chain:

```csharp
Result<Booking> booking = await commands.SendAsync(new BookRoomCommand(hotel, stay, type))
    .BindAsync(id => queries.QueryAsync(new BookingQuery(id)));
```

`BindAsync`, `MapAsync` and `Ensure` continue a `Task<Result<T>>` (see
[Composing results](results-and-errors.md#composing-results)). Each request is a top-level one, in its own scope.

**2. Share logic through a domain service.** When two handlers need the same rule or calculation, put it in a
service both take in their constructors, not in a handler that the other calls.

**3. React with events.** "After X, do Y" belongs in an `IEventHandler<T>` of the event X raises
(see [Events](#events)), which runs only once X has succeeded.

**4. Nested dispatch, when a handler really needs another request.** A handler may take `ICommandDispatcher` or
`IQueryDispatcher` and send a request itself:

```csharp
internal sealed class CheckInHandler(ICommandDispatcher commands, HotelDbContext db)
    : ICommandHandler<CheckInCommand>
{
    public async Task<Result<Unit>> HandleAsync(CheckInCommand command, CancellationToken cancellationToken = default)
    {
        var charged = await commands.SendAsync(new ChargeDepositCommand(command.BookingId), cancellationToken);
        if (charged.IsFailure)
            return charged.Error;

        db.Bookings.Find(command.BookingId)!.CheckedIn = true;  // the same DbContext ChargeDeposit used
        return Unit.Value;
    }
}
```

- The nested request runs in **the caller's DI scope**: both handlers get the same scoped services (a
  `DbContext`, a unit of work), and the scope is disposed once, after the top-level request has ended.
- Behaviours and validators run for it as for any request, and the logging behaviour writes a line for it.
  A fault in it comes back to the calling handler as an `Unexpected` failure, never as an exception.
- **Events:** a command nested in another command (directly or through a query) leaves its events to the
  outer one; they are published with the outer command's, in raise order, only after the outer command
  succeeds, and dropped if it fails. A nested command that fails drops the events it raised itself, even
  when the calling handler carries on and succeeds. A command sent from an event handler publishes its own
  events as soon as it succeeds, since its outer command already has.
- **Depth limit:** a request more than 16 requests below the top-level one is refused, before anything runs for
  it, with an `Unexpected` failure that names the chain: "BookRoom is nested more than 16 requests deep
  (BookRoom → Charge → … → BookRoom)." Runaway recursion, such as an event handler that sends the command that
  raised its event, ends there instead of overflowing the stack. Change the limit with
  `AddCommandeerCqrs(o => o.MaxNestingDepth = 8, assemblies)`; 0 refuses every nested request, and a negative
  value throws `ArgumentOutOfRangeException` at registration and leaves the options as they were. A
  `CqrsOptions` instance you register yourself, before `AddCommandeerCqrs`, is the one it sets; a negative depth
  in it stops the dispatcher from being built with the same exception. Registering `CqrsOptions` with a factory
  or a type before `AddCommandeerCqrs` is refused with `InvalidOperationException`: register an instance, or set
  the options with `AddCommandeerCqrs(o => ...)`.
- **Await one nested request at a time.** Nested requests share one scope and its services, so sending two at
  once (`Task.WhenAll`) is not supported. The same goes for a send started on another task while the calling
  handler's request is still running (`_ = Task.Run(() => commands.SendAsync(...))`): it is nested too, shares the
  caller's scope, which can be disposed under it, and its events, and is not supported. Send it after the
  request has ended, or from code outside the request.
- A request counts as nested only while its caller's request is running in the same flow and goes through the
  same container. A send left running on a background task after the caller's request has ended, or one through
  another container's dispatcher, is a top-level request in a new scope of its own. A timer or background loop
  started during a request carries its flow, but not its scope: once the request has ended, the scope is released
  and a send from there is top-level.

## When the type is known only at run time

`SendAsync(object request)` is for callers that build requests dynamically, such as a parser. It returns
`Result<object>` with the response boxed. An object that isn't an `IRequest<T>` gives an `Unexpected`
failure.

## Lifetimes

| Service | Lifetime |
|---|---|
| `ICommandDispatcher`, `IQueryDispatcher`, `IDispatcher` | one singleton behind all three |
| handlers, event handlers, validators | transient, resolved in the request's scope |
| `IEventCollector` | scoped: one per top-level request, shared by the requests nested in it; registered by `AddCommandeerCqrs` only, an app's own is refused |
| behaviours (`AddCommandeerBehavior`) | scoped: new instances per request, resolved in its scope |
| `CqrsOptions` | one singleton instance per service collection |

A nested request's scope is its caller's (see [Chaining requests](#chaining-requests)): a scoped service it
takes is the very instance the calling handler got.

The dispatcher class itself is internal. Depend on `ICommandDispatcher` or `IQueryDispatcher`, or on `IDispatcher` in generic code.

Next: [Testing](testing.md).
