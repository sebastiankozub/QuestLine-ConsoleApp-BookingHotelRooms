# Making QuickConsole fully CQRS

This document covers the **cqrs** segment of QuickConsole: what is in place, what is still missing to
call it full CQRS, and how the booking sample gets there. The whole framework is described in
[quickconsole-framework-design.md](quickconsole-framework-design.md); the slices named here (C1–C9) are
in [quickconsole-implementation-plan.md](quickconsole-implementation-plan.md).

State as of December 2026.

---

## 1. Where it stands

| CQRS property | State | Where |
|---|---|---|
| Requests are typed messages, not strings | ✅ | `ICommand`, `ICommand<T>`, `IQuery<T>` in `QuickConsole.Abstractions/Messaging.cs` |
| Commands and queries have separate handler contracts | ✅ | `ICommandHandler<,>`, `IQueryHandler<,>` |
| One dispatcher, a DI scope per request | ✅ | `QuickConsole.Cqrs/Dispatcher.cs` |
| Outcomes are values, not exceptions | ✅ | `Result`, `Result<T>`, `Error` |
| Rules run before the handler | ✅ | `IValidator<T>`, run by the dispatcher |
| Handlers know nothing about the console | ✅ | the app's shell sends and displays |
| Cross-cutting behaviour written once | ❌ | validation and exception handling are hard-wired in the dispatcher |
| Saving is a consequence of a command | ❌ | the user types `Save()` |
| Commands announce what happened | ❌ | no events |
| A separate read side | ❌ | queries recalculate availability from the bookings list on every call |
| Queries cannot write | ❌ | query handlers can take `IDataContext` and change it |

**In short:** the message side is done, and commands and queries are separate in the types. What is
missing is the part that makes the separation pay off: a pipeline, writes that commit and raise events,
and a read side kept up to date by those events.

---

## 2. What is in place

### 2.1 Messages and handlers

```csharp
public record SearchQuery(string HotelId, int DaysAhead, string RoomType) : IQuery<SearchResponse>;
public record SaveCommand : ICommand;                       // success or failure, no value

public class SearchQueryHandler(IRoomAvailabilityService rooms)
    : IQueryHandler<SearchQuery, SearchResponse>
{
    public async Task<Result<SearchResponse>> HandleAsync(SearchQuery query, CancellationToken ct = default) { ... }
}
```

A command may return a value (`ICommand<T>`), for example the id of what it created. Without that, the
caller would need a follow-up query just to learn the id.

### 2.2 Dispatcher

* `SendAsync<TResponse>(IRequest<TResponse>)` for typed callers, and `SendAsync(object)` for the console,
  which learns the request type only at run time.
* The handler is resolved from a new DI scope per request, so scoped services behave as in a web request.
* Handlers are registered by scanning the assemblies the app passes in. Two handlers for one request
  fail at startup.
* Registered `IValidator<TRequest>` instances run first; the first failure is returned.
* An unexpected exception becomes `Error.Unexpected`; cancellation is passed through.

### 2.3 Outcomes as values

Expected outcomes ("hotel not found", a rule violation) are a failed `Result` with an
`Error(Code, Message)`. Exceptions are only for faults. The shell shows parse errors and handler errors
the same way, and run modes will map error codes to exit codes.

---

## 3. What is missing

### 3.1 Pipeline (C1–C5)

Behaviours wrap every request, outermost first:

```
request → Exception → Logging → Validation → [commands] UnitOfWork → [commands] Events → handler
```

* `IPipelineBehavior<TRequest, TResponse>` with an order, composed by the dispatcher (C2).
* The dispatcher's `try/catch` becomes `ExceptionBehavior`; cancellation becomes `Error.Cancelled` (C1, C3).
* The validator loop becomes `ValidationBehavior`, adds DataAnnotations on the record and returns every
  violation at once (C4).
* `LoggingBehavior` records request name, outcome and duration (C5).

Behaviours see whether a request is a command or a query, which is how the next two steps apply to
commands only.

### 3.2 Saving as a consequence of a command (C6)

* The framework knows one optional port: `IUnitOfWork { Task CommitAsync(CancellationToken ct); }`.
* `UnitOfWorkBehavior` commits after every successful command and never after a query or a failure.
* An app whose store has no commit step (an external API, for example) does not register it.
* In the sample, `DataContext` implements it and the `Save()` command is removed.

### 3.3 Events (C7)

* Handlers raise events through `IEventCollector`: `events.Raise(new RoomBooked(...))`.
* After the commit, `EventBehavior` publishes them in process, in order, to every `IEventHandler<T>`.
* Events from a failed command are dropped. A failing event handler is reported but does not undo the
  command.

### 3.4 Write side (C8)

Command handlers depend on write ports the app defines, never on the store directly:

```csharp
public interface IBookingStore
{
    Task AddAsync(Booking booking, CancellationToken ct);
}
```

The sample gains a real command, `BookRoom(HotelId, Stay, RoomType)`. It checks that a room is free for
the whole stay, returns `Error.Conflict` if not, adds the booking and raises `RoomBooked`. The
placeholder `TestCommand` and `QueryAutoAdded` go at the same time.

### 3.5 Read side (C9)

Query handlers depend only on read ports:

```csharp
public interface IAvailabilityReader
{
    IReadOnlyList<DayAvailability> Get(string hotelId, DateRange period, string roomType);
}
```

* In the sample it is an in-memory table (hotel → room type → day → free rooms), built from the bookings
  at startup and updated by an `IEventHandler<RoomBooked>` (a projection).
* `Search` and `Availability` become lookups instead of recalculating on every call.
* A SQL view, a cache or an external service would fit the same port.

**Queries cannot write** follows from this: read ports expose no write methods, and query handlers stop
taking `IDataContext`. An analyzer could enforce it later (X5).

### 3.6 Consistency

In one process the projection runs right after the commit, so readers see their own writes. With files
or an external system there is no atomic commit across the write and the projection, so:

* projections must be idempotent (replaying `RoomBooked` changes nothing);
* the read model can be rebuilt from the write side at startup.

---

## 4. What "fully CQRS" does not mean here

* **No separate read database.** One process and one store are enough for a console app; the read model
  lives in memory or behind a port.
* **No event sourcing.** Events announce changes; the bookings remain the source of truth.
* **No message broker or outbox** unless an app adds one behind its own ports.

---

## 5. Order

The pipeline comes first because every later step is a behaviour: C1–C5, then C6 (unit of work), C7
(events), C8 (write side and `BookRoom`) and C9 (read side). After C9 every row in section 1 is ✅.
