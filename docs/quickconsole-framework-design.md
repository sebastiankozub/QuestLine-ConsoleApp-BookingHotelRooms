# QuickConsole: target design

This is the design for the finished framework. The step-by-step plan to get there is in
[quickconsole-implementation-plan.md](quickconsole-implementation-plan.md). The earlier, shorter sketch is
[quickconsole-cqrs.md](quickconsole-cqrs.md), and the current state is described in
[../QuickConsole/README.md](../QuickConsole/README.md).

## 1. Goal

**Make building a console application with real structure (commands, queries, validation, services,
tests) as quick as writing a script, without giving up the structure.**

A developer who has a use case should write:

1. a `record` describing the input,
2. a handler class containing only the logic,
3. optionally a formatter, if the default output isn't good enough.

Everything else is the framework's job: finding the handler, parsing and converting the typed
arguments, validation, error reporting, help text, logging, output, saving, exit codes and testing.

### Principles

| Principle | What it means in practice |
|---|---|
| **Convention over registration** | Handlers are found by scanning; names, help text and usage come from the types. |
| **One concept, one place** | Parsing, validation, logic and formatting are separate and each lives in exactly one place. |
| **Failures are values** | Expected failures are returned as `Result`; only bugs throw. (Already implemented.) |
| **Console is an adapter** | Handlers know nothing about the console, so they are reusable and trivially testable. |
| **Persistence is the app's business** | The framework never references a database, ORM or file layout. |
| **Small surface** | Few public types, each with one job. No dependency on third-party mediator libraries. |

### Non-goals

* Not a general command-line parser for one-shot tools with many flags (use `System.CommandLine`
  for that). QuickConsole is built for interactive and scripted *sessions* of typed commands.
* Not event sourcing, not a distributed system, no message broker. Everything runs in one process.
* Not a UI framework. Output is text; colour and tables are an optional formatter concern.

---

## 2. What an application looks like

### 2.1 Program.cs

```csharp
var builder = QuickConsoleApp.CreateBuilder(args);          // wraps Generic Host

builder.Services.AddSingleton<IBookingStore, JsonBookingStore>();   // your own services
builder.Services.AddTransient<IRoomAvailabilityService, RoomAvailabilityService>();

builder.AddQuickConsole(o => o.Title = "Booking console");  // scans the entry assembly for handlers

await builder.Build().RunAsync();                           // REPL, script file or single command
```

### 2.2 A query: 10 lines of your own code

```csharp
[ConsoleCommand(Description = "Free rooms per day", Aliases = ["Availa"])]   // name defaults to "Availability"
public record AvailabilityQuery(
    [Description("Hotel id")]  string HotelId,
    [Description("yyyyMMdd or yyyyMMdd-yyyyMMdd")] DateRange Period,
    [Description("Room type")] string RoomType) : IQuery<IReadOnlyList<DayAvailability>>;

public class AvailabilityHandler(IRoomAvailabilityService rooms)
    : IQueryHandler<AvailabilityQuery, IReadOnlyList<DayAvailability>>
{
    public Task<Result<IReadOnlyList<DayAvailability>>> HandleAsync(AvailabilityQuery q, CancellationToken ct)
        => rooms.GetAsync(q.HotelId, q.Period, q.RoomType, ct);
}

public record DayAvailability(DateOnly Day, int FreeRooms);      // default table formatter prints this
```

### 2.3 A command

```csharp
[ConsoleCommand(Description = "Book a room")]
public record BookRoom(string HotelId, DateRange Stay, string RoomType) : ICommand<BookingId>;

public class BookRoomHandler(IBookingStore store, IRoomAvailabilityService rooms)
    : ICommandHandler<BookRoom, BookingId>
{
    public async Task<Result<BookingId>> HandleAsync(BookRoom c, CancellationToken ct)
    {
        var free = await rooms.GetAsync(c.HotelId, c.Stay, c.RoomType, ct);
        if (free.IsFailure) return free.Error;
        if (free.Value.Any(d => d.FreeRooms == 0)) return Error.Conflict("No room free for the whole stay.");

        return await store.AddAsync(Booking.From(c), ct);        // implicit Result<BookingId> from value
    }
}
```

### 2.4 At the prompt

```
>> Availability(H1, 20270101-20270105, DBL)
Day         FreeRooms
2027-01-01  3
...
>> Availability(H1, 2027, DBL)
Failed [Parse]: '2027' is not a valid date range. Usage: Availability(hotelId, dateRange, roomType)
>> Help(Availability)
Availability(hotelId, period, roomType)   Free rooms per day   (alias: Availa)
  hotelId   string      Hotel id
  period    DateRange   yyyyMMdd or yyyyMMdd-yyyyMMdd
  roomType  string      Room type
```

### 2.5 A test, without a console

```csharp
var app = new QuickConsoleTestHost(services => services.AddSingleton(fakeStore));   // QuickConsole.Testing

var result = await app.RunAsync("BookRoom(H1, 20270101-20270103, SGL)");

Assert.That(result.IsSuccess);
Assert.That(app.Output, Does.Contain("BookingId"));
```

**Compared with today:** a booking command currently needs about 40 lines in a handler class, a static
validator class, custom exception classes and output formatting inside the handler, and the user sees
exception type names when it fails.

---

## 3. Architecture

### 3.1 Projects

```
QuickConsole.Abstractions   contracts only; no dependencies           (exists: Result, Error, Unit)
QuickConsole.Cqrs           dispatcher, pipeline, events, registration; depends on Abstractions + DI
QuickConsole                console adapter: binding, REPL, help, formatting, hosting; depends on Cqrs
QuickConsole.Testing        test host, fake console, assertions       (optional package)
templates/                  `dotnet new quickconsole`
```

Your domain and service layers reference only `QuickConsole.Abstractions` (for `Result` and the
message contracts). Only the app's entry project references `QuickConsole`.

```
 ┌──────────────────────── console adapter (QuickConsole) ───────────────────────┐
 │ IConsoleIO ─▶ line parser ─▶ command registry ─▶ argument binder ─▶ request   │
 │      ▲                        (names/aliases/help)                    │       │
 │      │                                                                ▼       │
 │ result renderer ◀── formatters ◀──────────────────────────────  IDispatcher   │
 └──────────────────────────────────────────────────────────────────────┬────────┘
                                                                         │
 ┌──────────────────────────── CQRS core (QuickConsole.Cqrs) ────────────▼────────┐
 │ scope per request ─▶ behaviours ─▶ handler ─▶ [commands] unit of work ─▶ events │
 │   logging · validation · exception→Result · timing · (your own)                  │
 └──────────────────────────────────────────────────────────────────────────────────┘
        write side: your ports (repositories)     read side: your ports (readers)
```

### 3.2 Messages and handlers (`QuickConsole.Abstractions`)

```csharp
public interface IRequest<TResponse>;
public interface ICommand : IRequest<Unit>;
public interface ICommand<TResponse> : IRequest<TResponse>;
public interface IQuery<TResponse> : IRequest<TResponse>;

public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    Task<Result<TResponse>> HandleAsync(TRequest request, CancellationToken ct);
}
public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand, Unit> where TCommand : ICommand;
public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, TResponse> where TCommand : ICommand<TResponse>;
public interface IQueryHandler<in TQuery, TResponse> : IRequestHandler<TQuery, TResponse> where TQuery : IQuery<TResponse>;

public interface IDispatcher
{
    Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken ct = default);
}
```

* Commands and queries share one dispatch path, so a pipeline is written once. The interface split
  keeps the CQRS distinction visible and lets behaviours treat them differently (queries never run the
  unit of work or publish events).
* `Error` gets a few more standard codes: `Conflict`, `Forbidden` and `Cancelled`, beside `Parse`,
  `Validation`, `NotFound` and `Unexpected`.

### 3.3 Dispatcher and pipeline (`QuickConsole.Cqrs`)

* **Resolution:** the dispatcher closes `IRequestHandler<,>` over the request type, caches the compiled
  invoker per request type, and resolves the handler from a **new DI scope per request**.
* **Pipeline:** behaviours wrap the handler, outermost first:

  | Order | Behaviour | Role |
  |---|---|---|
  | 1 | `ExceptionBehavior` | catches unexpected exceptions and returns `Error.Unexpected` (cancellation becomes `Error.Cancelled`). |
  | 2 | `LoggingBehavior` | logs request name, outcome, and duration through `ILogger`. |
  | 3 | `ValidationBehavior` | DataAnnotations on the request record, plus any `IValidator<TRequest>` you register. Returns `Error.Validation` listing every violation. |
  | 4 | `UnitOfWorkBehavior` | commands only: calls `IUnitOfWork.CommitAsync` after a successful handler, and only if the app registered one. |
  | 5 | `EventBehavior` | commands only: publishes the events the handler raised, after commit. |
  | – | your own | implement `IPipelineBehavior<TRequest, TResponse>` and register it; ordering by an `Order` property. |

* **Events:** `IEvent`, `IEventHandler<TEvent>`, and a small `IEventCollector` that handlers add events
  to (`events.Raise(new RoomBooked(...))`). They are published in process, in order, after the commit
  succeeded. A failing event handler is logged and reported but does not undo the command.

### 3.4 Persistence and the two sides

* The framework knows only `IUnitOfWork { Task CommitAsync(CancellationToken) }`, and only if the app
  registers it. A JSON-file app, an EF Core app or an app that calls an external API all plug in the
  same way, or not at all.
* **Write side:** handlers depend on ports you define (`IBookingStore`).
* **Read side:** query handlers depend on read ports (`IAvailabilityReader`). A projection is an
  `IEventHandler<RoomBooked>` that updates the read model, so the read side can be an in-memory table,
  a SQL view or a cache, without the framework caring.
* **Consistency:** with a single store the unit of work gives atomicity. With files or an external
  system there is no atomic commit across the write and the projection, so projections must be
  idempotent. This is documented, not hidden.

### 3.5 Console adapter (`QuickConsole`)

**Command registry.** Built once at startup from types, with no handler instantiation:

| Metadata | Source | Default |
|---|---|---|
| Name | `[ConsoleCommand("Name")]` | request type name minus `Query`/`Command` suffix |
| Aliases | `[ConsoleCommand(Aliases = [...])]` plus a configuration dictionary | none |
| Description | `[ConsoleCommand(Description = ...)]` or XML-doc-free `[Description]` | empty |
| Parameters | the record's primary constructor | – |
| Parameter help | `[Description]` on parameters | empty |

Name and alias clashes are detected at startup and fail fast with a clear message.

**Argument binder.** Binds `Name(a, b, c)` positionally to the constructor parameters:

* converts each token with `IParsable<T>` (all primitives, `DateOnly`, `Guid`, enums), or a
  registered `ICommandArgumentConverter<T>` (for example `DateRange` from `yyyyMMdd` or
  `yyyyMMdd-yyyyMMdd`);
* supports optional parameters (`int Days = 30`), nullable types and `T[]` (rest parameter);
* supports named arguments as well: `Search(hotelId=H1, days=30, roomType=SGL)`;
* supports quoted values containing commas: `AddGuest("Doe, John", 2)`;
* returns `Error.Parse` with the parameter name, the offending text and the usage line:
  `'abc' is not a valid Int32 for 'days'. Usage: Search(hotelId, days, roomType)`.

**Output.**

* `IResultFormatter<T>` is optional. The default formatter prints scalars with `ToString()`, a
  collection of records as an aligned table (columns from the public properties), and a single record
  as `name: value` lines. A command with no value prints `OK`.
* A failed `Result` prints `Failed [Code]: message`. Everything goes through `IConsoleIO`, so colour
  and layout can be swapped (a Spectre.Console implementation could be a separate package).

**Built-in commands:** `Help()` lists commands with descriptions; `Help(Name)` shows usage and
parameter help; `Exit()`. Their names are configurable. Aliases for built-ins are configuration too.

**Modes:**

| Mode | Invocation | Behaviour |
|---|---|---|
| Interactive | `app` | prompt loop. Ctrl+C cancels the running command, not the app. |
| Single command | `app run "Search(H1, 30, SGL)"` | runs one command and exits with a status code (0 success, 1 failed result, 2 parse error, 70 unexpected). |
| Script | `app script commands.txt` | runs lines in order, stops at the first failure unless `--continue`. |

### 3.6 Hosting

* Built on `Microsoft.Extensions.Hosting`: configuration layering (`appsettings.json`, environment,
  command line), logging, options with validation on start, graceful shutdown, async startup (so apps
  no longer hand-write `await dataContext.Initialization`).
* The REPL runs as a hosted service. `QuickConsoleApp.CreateBuilder` is a thin convenience wrapper over
  `Host.CreateApplicationBuilder`.
* Application-specific startup arguments (like `--hotels`, `--bookings`) are plain configuration keys
  read by the app's own services. QuickConsole does not parse them.

### 3.7 Testing (`QuickConsole.Testing`)

* `QuickConsoleTestHost`: builds the real DI container with test overrides, runs command lines, and
  exposes `Result`, text output and the exit code.
* `FakeConsoleIO`: scripted input, captured output.
* Handlers are plain classes, so unit tests call `HandleAsync` directly. `Result` makes the assertions
  one-liners.

### 3.8 Developer tooling (later)

* `dotnet new quickconsole`: solution with sample query, command, test and CI file.
* Analyzers: handler without a request type, duplicate command names, record parameter type without a
  converter. These errors surface at build time instead of at startup.
* Optional source generator that emits the registry and invokers, replacing reflection with
  compile-time code (also enables trimming and AOT). The reflection version is built first, and the
  generator must produce identical metadata.

---

## 4. From today to the target

| Today | Target |
|---|---|
| `QueryHandler<T>` / `CommandHandler<T>` base classes taking `string[]` and returning `Dictionary<string, IEnumerable<object>>` | typed request records plus `IQueryHandler` / `ICommandHandler`; the binder replaces `BuildParametersForHandleInternal` |
| `BuildResultFrom` inside every handler | optional `IResultFormatter<T>` with sensible defaults |
| handler name as a constructor string; name map built by instantiating every handler | `[ConsoleCommand]` metadata and a registry built from types |
| `CommandLineProcessor.IsAlias` hard-coded for two commands | aliases in the registry and in configuration |
| static `*Validator` classes returning `Result` | `ValidationBehavior` with DataAnnotations or `IValidator<T>` |
| `Save()` typed by the user | `UnitOfWorkBehavior` commits after every successful command |
| manual `ServiceCollection` and `Environment.Exit` | Generic Host and `IHostApplicationLifetime` |
| booking code in `QuickConsole` (`ConsoleBookingAppArgsParser`, banner, `Search`/`Availability` options) | none; moves to the app or to configuration |
| `Console.*` calls in `ConsoleAppInterface` | `IConsoleIO` |

Already done and kept: `QuickConsole.Abstractions` (`Result`, `Result<T>`, `Error`, `Unit`), the line
parser, dispatcher fixes, keyed DI discovery idea (replaced by the registry), and the tests around them.

---

## 5. Decisions

| # | Decision | Recommendation | Why |
|---|---|---|---|
| D1 | Own dispatcher or a mediator library | **Own** (about 150 lines) | MediatR is now commercially licensed; our needs are small, and the error model is ours (`Result`). |
| D2 | Reflection or source generator for registry and invokers | **Reflection first**, generator later behind the same metadata model | Gets value sooner; the generator only changes how metadata is produced. |
| D3 | Positional arguments only, or named as well | **Both** | Positional is fastest to type; named makes long commands readable. |
| D4 | Commands return a value | **Allowed** (`ICommand<TResponse>`, for example a new id) | Strict void commands force a follow-up query just to learn an id. |
| D5 | Events in the first version | **Yes, in process, after commit** | Needed for projections and the read side; kept small. |
| D6 | Keep `QueryHandler<T>` / `CommandHandler<T>` base classes | **Remove after migration** | Two ways to write a handler is the cost the typed model is meant to remove. |
| D7 | Where `Result` lives | **`QuickConsole.Abstractions`** (done) | Services can use it without referencing the console package. |
| D8 | Target frameworks | **net8.0 now; add net10.0 when the SDK is used by the repo** | Keeps CI green; the code needs nothing newer. |

### Open questions for the owner

1. Should named arguments use `key=value` or `--key value`? (Recommendation: `key=value`, because it
   stays inside the `Name(...)` syntax.)
2. Is a non-interactive mode (single command and script) wanted in the first release?
3. Is a separate Spectre.Console formatter package worth planning for?
4. Should command history and line editing (arrow keys) be part of the framework or left to the
   terminal or `rlwrap`?
