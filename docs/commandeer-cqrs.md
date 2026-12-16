# Making Commandeer fully CQRS

This document covers the **cqrs** segment of Commandeer: what the framework has, what it still needs,
and what is left to the application. The whole framework is described in
[commandeer-framework-design.md](commandeer-framework-design.md); the slices named here are in
[commandeer-implementation-plan.md](commandeer-implementation-plan.md).

The core is not where Commandeer competes: it gives every operation one shape, and the value is in the
layers above it (design, "Positioning"). It stays small and standard: separate command and query
dispatch, behaviours and events, nothing more (D18).

State as of December 2026.

---

## 1. Where it stands

### 1.1 Framework

| CQRS property | State | Where |
|---|---|---|
| Requests are typed messages, not strings | ✅ | `ICommand`, `ICommand<T>`, `IQuery<T>` in `Commandeer.Cqrs.Abstractions/Messaging.cs` |
| Commands and queries have separate handler contracts | ✅ | `ICommandHandler<,>`, `IQueryHandler<,>` |
| Commands and queries have separate dispatch | ✅ | `ICommandDispatcher`, `IQueryDispatcher`; `IDispatcher` for generic callers; one instance (C0) |
| One dispatcher, a DI scope per request | ✅ | `Commandeer.Cqrs/Dispatcher.cs` |
| Outcomes are values, not exceptions | ✅ | `Result`, `Result<T>`, `Error`, compared by value |
| Errors carry a code and per-field details | ✅ | `Error` codes `Parse` … `Cancelled`, `ErrorDetail(Field, Message)` (C1) |
| Rules run before the handler | ✅ | FluentValidation's `AbstractValidator<T>`, found by the scan, run by the built-in `ValidationBehavior`; all failures at once (C4) |
| Handlers know nothing about the console | ✅ | the session sends; the app's shell only displays |
| Handlers depend on ports the app defines | ✅ | any service registered in DI |
| Cross-cutting behaviour written once | ✅ | an app's `IPipelineBehavior<TRequest, TResponse>`, registered with `AddCommandeerBehavior` (C2); exceptions and cancellation in the built-in `ExceptionBehavior` (C3); validation in the built-in `ValidationBehavior` (C4); one log line per request in the built-in `LoggingBehavior` (C5); events in the built-in `EventBehavior` (C6) |
| Commands can announce what happened | ✅ | `IEventCollector`, `IEventHandler<T>`, `IEvent` in `Commandeer.Cqrs.Abstractions/Events.cs`, published by the built-in `EventBehavior` after a command succeeds (C6) |

### 1.2 Left to the application

The framework does not decide how an app stores data, when it saves, or how it builds its read side.
**Persistence is the app's business.** These are choices each app makes with the tools above:

| Choice | Booking sample today | Possible later (sample slices) |
|---|---|---|
| When data is saved | the user types `Save()` | the sample may add its own behaviour that saves after each successful command (S3) |
| Separate write and read sides | queries recalculate availability from the bookings list | a read model kept current by events (S2) |
| Queries cannot write | query handlers could take `IDataContext` | query handlers depend only on read ports without write methods (S2) |

---

## 2. What is in place

### 2.1 Messages and handlers

```csharp
public record ListOrdersQuery(string CustomerId) : IQuery<OrderList>;
public record CancelOrderCommand(int OrderId) : ICommand;   // success or failure, no value

public class ListOrdersQueryHandler(IOrderStore orders) : IQueryHandler<ListOrdersQuery, OrderList>
{
    public async Task<Result<OrderList>> HandleAsync(ListOrdersQuery query, CancellationToken ct = default) { ... }
}
```

A command may return a value (`ICommand<T>`), for example the id of what it created. Without that, the
caller would need a follow-up query just to learn the id.

### 2.2 Dispatcher

* `ICommandDispatcher.SendAsync` and `IQueryDispatcher.QueryAsync` for application code, so the
  command/query split shows in its dependencies (C0).
* `IDispatcher.SendAsync<TResponse>(IRequest<TResponse>)` for generic typed callers, and
  `SendAsync(object)` for the session, which learns the request type only at run time. All three
  contracts are one instance.
* The handler is resolved from a new DI scope per request, so scoped services behave as in a web request.
* Handlers are registered by scanning the assemblies the app passes in. Two handlers for one request
  fail at startup.
* Validators (FluentValidation's `IValidator<T>`, usually `AbstractValidator<T>`) are registered by the same
  scan, as transient; a handler or validator already registered with the same class is not added again.
* The registered `IPipelineBehavior<TRequest, TResponse>`s run around the handler in ascending
  `Order` (equal orders in registration order), each resolved in the request's scope (C2). A behaviour can
  return its own result without calling the next step.
* The built-in `ExceptionBehavior` (`Order` -400, registered by `AddCommandeerCqrs`) turns an unexpected
  exception, from a behaviour inside it or the handler, into `Error.Unexpected` "An unexpected error occurred
  (id 3f2a9c1b)." and logs the exception at Error under the same id; the caller's own cancellation becomes
  `Error.Cancelled` "<Name> was cancelled." (C3). A handler's own timeout (an `OperationCanceledException`
  while the caller's token is not cancelled) is a fault like any other. The dispatcher itself catches nothing.
* The built-in `ValidationBehavior` (`Order` -200, registered by `AddCommandeerCqrs`) runs every validator of
  the request, resolved in its scope, and returns all failures in one `Error.Validation`: the message joins the
  failures' texts with a space, and each detail is the property path in camelCase with the failure's text (C4).
  A validator that throws, or cannot be built, is a fault for `ExceptionBehavior`.

### 2.3 Outcomes as values

A failure takes one of two channels, depending on its kind:

| Kind | Example | Handler | Reaches the app as |
|---|---|---|---|
| **Expected**, part of the business | hotel not found, room full, date in the past | **returns** a failed `Result`: `return Error.NotFound(...)` | that `Error` |
| **Fault**, a bug or a broken environment | null reference, file locked, disk full | lets the exception **propagate** | `Error.Unexpected` |

* **One catch for everyone.** `ExceptionBehavior` (C3) catches every exception
  except the caller's own cancellation and turns it into `Error.Unexpected`. `SendAsync` therefore always returns a
  `Result`: the app needs no `try/catch` around it, and handlers need none inside. Validation runs inside it, so
  a validator that throws is `Error.Unexpected` too (C4).
* **Catch in a handler only to translate a specific exception** into a meaningful error, for example
  `IOException` on save into `Error.Conflict("orders file is locked")`. Never a catch-all.
* **Do not throw for expected cases.** If the user can cause it, return it. The signature then says how
  a handler can fail, and no stack trace is built for an ordinary outcome.
* **The caller's cancellation is `Error.Cancelled`** (C3), so a cancelled request also returns a `Result`.

Outputs show parse errors and handler errors the same way (the JSON standard carries the code, message
and details), and `-p`/`-r` runs map error codes to exit codes.

---

## 3. What the framework still needs

### 3.1 Pipeline (C2–C5)

Behaviours wrap every request, outermost first:

```
request → Exception → Logging → Validation → Event → [app's own behaviours] → handler
```

* ✅ `IPipelineBehavior<TRequest, TResponse>` with an order, composed by the dispatcher (C2). An app registers
  each behaviour with `AddCommandeerBehavior<T>()` or `AddCommandeerBehavior(typeof(MyBehavior<,>))`; none is
  scanned. The built-ins get orders -400 to -100, so an app's behaviour (default 0) runs inside them.
* ✅ The dispatcher's `try/catch` became `ExceptionBehavior`: a fault is `Error.Unexpected` with an id that
  matches the logged exception, and the caller's cancellation is `Error.Cancelled` (C3).
* ✅ The validator loop became `ValidationBehavior` on FluentValidation: every `AbstractValidator<TRequest>`
  found by scanning runs, and all failures come back in one `Error.Validation` whose details name each
  field (C4). Commandeer's own `IValidator<T>` is removed; the booking validators and `BookingRules`
  became `AbstractValidator<T>` classes.
* ✅ `LoggingBehavior` at -300 logs one line per request with its name, outcome code and duration, at
  Information on success, Warning for an expected failure and Error for `Unexpected`, never with the request's
  fields (C5). A logging provider that throws is ignored by `LoggingBehavior` and `ExceptionBehavior`, so it never
  changes a request's reply or adds a line, and the line's scope reads "BookRoom NotFound 3 ms" with the console
  logger's `IncludeScopes` (F26, D46).

Behaviours see whether a request is a command or a query, so an app's own behaviour can act on commands
only. Saving after each successful command is one example; it belongs to the app, not the framework.

### 3.2 Events (C6, done)

* ✅ Handlers raise events through `IEventCollector`: `events.Raise(new RoomBooked(...))`.
* ✅ After the command succeeds and its result has passed the app's behaviours, `EventBehavior` (-100) publishes
  them in process, in raise order, to every `IEventHandler<T>` of their exact type, in registration order, in the
  command's DI scope and with `CancellationToken.None`.
* ✅ Events from a failed command are dropped, and a query's are never published. A failing event handler is
  logged at Error (category `Commandeer.Cqrs.EventBehavior`) and does not undo the command or stop the other
  handlers. Raising from an event handler is refused.
* ✅ A command nested in another command leaves its events to the outer one: they are published with its events,
  only after it succeeds; a nested command that fails drops its own (C8). A command sent from an event handler
  publishes its own events once it succeeds.
* ✅ Each call of the `next` an app behaviour receives is an attempt: a retried or swallowed attempt that failed
  drops the events it raised (nested commands' included), so a retrying behaviour publishes the successful
  attempt's events once. Events may be raised from parallel tasks of the handler's flow. An app's own
  `IEventCollector` registration is refused with `Unexpected`, a handler that cannot be built is logged as
  `IEventHandler<A>`, and a logging provider that throws on the failure entry never changes the reply (F27, D47).
* What events are for (projections, notifications, audit) is up to the app.

### 3.3 Chaining requests in code (C8, done)

* ✅ Composition at the call site: `BindAsync`, `MapAsync` and `Ensure` on `Task<Result<T>>` in
  `Commandeer.Cqrs.Abstractions`, so `await commands.SendAsync(a).BindAsync(id => queries.QueryAsync(new B(id)))`
  stops at the first failure.
* ✅ Nested dispatch: a request sent from inside a handler runs in the caller's DI scope (tracked with an
  `AsyncLocal` in the dispatcher), through every behaviour and validator. A send that outlives its caller's
  request, or goes through another container's dispatcher, is top-level.
* ✅ Depth limit: `CqrsOptions.MaxNestingDepth` (default 16), set with
  `AddCommandeerCqrs(o => o.MaxNestingDepth = 8, assemblies)`; past it the nested request is refused with
  `Unexpected` "BookRoom is nested more than 16 requests deep (BookRoom → … → BookRoom).", the whole chain
  written out. A negative value throws at registration and leaves the options unchanged; an app's own
  `CqrsOptions` instance with a negative depth stops the dispatcher from being built, and `CqrsOptions` registered
  by factory or type is refused at registration (F28, D48).
* ✅ `IEventCollector.Raise` outside a request's handler (an app behaviour outside `EventBehavior` of a top-level
  request, or a scope the app created) throws instead of dropping the event, and a flow that captured a request's
  `ExecutionContext` (a timer, a background loop) no longer keeps its disposed scope alive (F28, D48).
* Nested requests sent in parallel from one handler, a send started on another task while the caller's request
  runs, and a behaviour calling `next()` concurrently are not supported (they would share one scope and its
  events); the user guide says so (F28).

---

## 4. The booking sample on top (a sample only)

The booking app is only a sample. It shows how an app uses the framework for real write and read sides;
none of this is in the framework, and another app makes its own choices.

### 4.1 Write side (S1)

Command handlers depend on write ports, never on the store directly:

```csharp
public interface IBookingStore
{
    Task AddAsync(Booking booking, CancellationToken ct);
}
```

A real command, `BookRoom(HotelId, Stay, RoomType)`, checks that a room is free for the whole stay,
returns `Error.Conflict` if not, adds the booking and raises `RoomBooked`. The placeholder `TestCommand`
and `QueryAutoAdded` go at the same time.

### 4.2 Read side (S2)

Query handlers depend only on read ports:

```csharp
public interface IAvailabilityReader
{
    IReadOnlyList<DayAvailability> Get(string hotelId, DateRange period, string roomType);
}
```

* An in-memory table (hotel → room type → day → free rooms), built from the bookings at startup and
  updated by an `IEventHandler<RoomBooked>` (a projection).
* `Search` and `Availability` become lookups instead of recalculating on every call, and their handlers
  stop taking `IDataContext`, so queries cannot write.
* **Consistency:** in one process the projection runs right after the command, so readers see their own
  writes. With files or an external system, projections must be idempotent, and the read model can be
  rebuilt from the bookings at startup.

### 4.3 Saving (S3, optional)

The sample keeps `Save()` by default. As an example of an app-level behaviour, it may add a
`SaveAfterCommandBehavior` that calls `DataContext.SaveAsync()` after each successful command.

---

## 5. What "fully CQRS" does not mean here

* **No persistence in the framework.** No unit of work, no repositories, no storage format.
* **No separate read database.** The read side is whatever the app puts behind its read ports.
* **No event sourcing.** Events announce changes; the app's data remains the source of truth.
* **No message broker or outbox** unless an app adds one behind its own ports.

---

## 6. Order

C0 (command and query dispatch) is done. C1 (error details) comes next, with the output work in plan
milestone M1; C2–C6 (pipeline and events) are milestone M5 (C6 moved there from M9, design D37); the sample
slices S1–S3 and watching events from a terminal (R7) are milestone M9. Since C6 every row in section 1.1 is ✅.
