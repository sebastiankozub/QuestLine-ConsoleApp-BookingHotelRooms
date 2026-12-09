# Making QuickConsole fully CQRS

At the moment QuickConsole is CQRS mostly in name:

- `CommandHandler<T>` and `QueryHandler<T>` differ only in whether the output is one string or
  several lines.
- Both take raw `string[]` arguments and format their own output.
- Commands return data (`TestCommand` returns `bool`).
- Reads and writes go through the same `DataContext`.

To make it fully CQRS, the framework needs to separate three things: the **messages**, the **two
sides** (writes and reads), and the **console**.

See also [QuickConsole/README.md](../QuickConsole/README.md) for the current design, its status and how
to use it.

---

## 1. Make requests typed messages, not strings

Commands change state and return nothing, or at most a new id. Queries return data and change
nothing. Put these contracts in a core project that has no console dependency:

```csharp
public interface ICommand;
public interface ICommand<TResponse> : ICommand;      // e.g. returns the new id
public interface IQuery<TResult>;

public interface ICommandHandler<in TCommand> where TCommand : ICommand
{
    Task<Result> HandleAsync(TCommand command, CancellationToken ct);
}

public interface ICommandHandler<in TCommand, TResponse> where TCommand : ICommand<TResponse>
{
    Task<Result<TResponse>> HandleAsync(TCommand command, CancellationToken ct);
}

public interface IQueryHandler<in TQuery, TResult> where TQuery : IQuery<TResult>
{
    Task<Result<TResult>> HandleAsync(TQuery query, CancellationToken ct);
}

public interface IDispatcher
{
    Task<Result> SendAsync(ICommand command, CancellationToken ct = default);
    Task<Result<TResponse>> SendAsync<TResponse>(ICommand<TResponse> command, CancellationToken ct = default);
    Task<Result<TResult>> QueryAsync<TResult>(IQuery<TResult> query, CancellationToken ct = default);
}
```

The dispatcher finds the handler through DI using `IQueryHandler<,>` filled in with the request's
type, and caches that lookup per type. That's about 50 lines. MediatR moved to a commercial licence in
2025, so a small dispatcher of your own (or a source-generated mediator) is a reasonable choice here.

---

## 2. Report outcomes as values, not exceptions

> **Status:** implemented in `QuickConsole.Abstractions` (`Error`, `Result`, `Result<T>`, `Unit`) and used by
> the handler base classes, the booking validators and `RoomAvailabilityService`. The typed `ICommand`/
> `IQuery` contracts and dispatcher from section 1 are not built yet.

Exceptions are for unexpected faults (bugs, I/O failures). Expected outcomes such as a validation
failure, "hotel not found" or "no rooms free" are returned as a `Result`:

```csharp
public readonly record struct Error(string Code, string Message);

public class Result
{
    public bool IsSuccess { get; }
    public Error? Error { get; }
    public static Result Success() => ...;
    public static Result Failure(Error error) => ...;
}

public class Result<T> : Result { public T Value { get; } ... }
```

- Commands return `Result`, or `Result<TId>` when they create something.
- The validation step returns `Result.Failure` with the rule violations instead of throwing.
- The outermost pipeline step catches unexpected exceptions and converts them to
  `Result.Failure(Error.Unexpected)`, so the prompt loop never crashes. The current base classes do
  this with `ExceptionHandlerResult`.
- The console adapter prints success, or `code: message` on failure. A non-interactive mode can map
  that to an exit code.

---

## 3. Add a pipeline around every request

Shared behaviour moves out of individual handlers into wrappers that run around every request:

```
request → Logging → Validation → [commands only] UnitOfWork → handler → [commands] publish events
```

- **Validation:** DataAnnotations or FluentValidation rules on the request record, returning a failed
  `Result`. This replaces the static `*Validator` classes and the `try/catch` in each handler.
- **Unit of work (optional):** if the app registers an `IUnitOfWork`, it commits after each successful
  command. The `Save()` command then disappears,
  because persistence becomes a side effect of every command rather than something the user has to
  type.
- **Queries get a read-only context**, so a query can't accidentally write.

---

## 4. Separate the write side and the read side

- **Persistence is an application concern.** The framework never references `DataContext`. The store
  can be a database or ORM, a folder of files or an external system. The write side is whatever
  port the app defines (for example `IBookingRepository`), and the framework knows only the optional
  `IUnitOfWork { Task CommitAsync(CancellationToken ct); }`. Apps whose store has no commit step
  simply do not register it.
- **Write side:** the repository with the bookings list. Only command handlers touch it, and it is backed by the existing `DataContext` in this app. A `BookRoom`
  command checks the rules, adds the booking and raises a `RoomBooked` event.
- **Read side:** queries depend on a read port such as `IAvailabilityReader`. Here it is an in-memory
  availability table (hotel → room type → day → free count), built from the bookings at startup and
  updated by a `RoomBooked` event handler, but a SQL view, a cache or an external call would fit the
  same port. `Search` and
  `Availability` read only from it, so they become simple lookups instead of recalculating
  availability on every call.

In a single-process console app the event can update the read model immediately, so readers never
see stale data, and you still get the separation. A separate read database or event sourcing would add
complexity this app doesn't need yet. With files or an external system there is no atomic commit
across the write and the read-model update, so keeping them consistent would need idempotent handlers
or an outbox.

---

## 5. Make the console a thin layer on top

QuickConsole becomes an adapter: it turns a typed line into a request record, sends it, and formats
the result.

```csharp
[ConsoleCommand("Availability", Aliases = ["Availa"], Description = "Free rooms per day")]
public record AvailabilityQuery(string HotelId, DateRange Period, string RoomType)
    : IQuery<IReadOnlyList<DayAvailability>>;

[ConsoleCommand("Book")]
public record BookRoom(string HotelId, DateRange Stay, string RoomType) : ICommand;

// "20270101" or "20270101-20270105": the Availability date parsing moves into this type
public readonly record struct DateRange(DateOnly From, DateOnly To) : IParsable<DateRange> { ... }

public class DayAvailabilityFormatter : IResultFormatter<IReadOnlyList<DayAvailability>> { ... }
```

- **Binding:** a generic binder matches the typed arguments, in order, to the record's constructor
  parameters, using `IParsable<T>` or a `TypeConverter` to convert each one.
- **Registry:** the attribute supplies the command name, aliases and help text, so one registry built
  at startup replaces the string dictionaries and the hard-coded `IsAlias`.
- **Output:** commands print "OK" or a validation error, and queries are printed by a formatter.
  Handlers no longer produce text, so you can reuse them unchanged behind an API or in tests.

---

## Migration path

Each step ships on its own, and the app keeps working throughout.

1. **Core contracts and dispatcher.** Add the core project with the contracts, the dispatcher and
   handler registration by assembly scan. The current dispatch path stays in place.
2. **Console adapter.** Add `[ConsoleCommand]`, the argument binder, `IResultFormatter<T>` and the
   registry, and send new-style requests through the dispatcher.
3. **Booking commands.** Rewrite `Search` and `Availability` as queries using `DateRange`. Move saving
   into the unit-of-work step and add a real `BookRoom` command.
4. **Pipeline and cleanup.** Add the validation and logging steps, then delete `OldCommandHandler`,
   `CommandHandler<T>` and `QueryHandler<T>`.
5. **Read side.** Add the availability read model and `RoomBooked` events.
6. **Split the assemblies** into `QuickConsole.Cqrs` (the core) and `QuickConsole` (the console
   adapter).

Steps 1–3 are where most of the value is. After them, handlers are plain classes that take typed input
and contain only logic. Steps 5–6 are what turn it from command/query handlers into CQRS with separate
read and write sides.
