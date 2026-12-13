# QuickConsole: target design

> **Direction (December 2026):** QuickConsole is a framework for building console apps quickly. It owns
> the input side (startup arguments, prompt loop, parsing, `Help`, `Exit`); the app's shell calls `Send`
> and owns everything the user sees.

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
3. a line in the app's shell, if the default text isn't good enough.

The framework does the rest of the input path: reading, parsing and converting the typed arguments,
finding the handler, validation and error reporting as values. Calling `Send` and writing the output
stay in the app.

### Principles

| Principle | What it means in practice |
|---|---|
| **Convention over registration** | Handlers are found by scanning; command names and usage come from the types. |
| **One concept, one place** | Parsing, validation, logic and formatting are separate and each lives in exactly one place. |
| **Failures are values** | Expected failures are returned as `Result`; only bugs throw. (Already implemented.) |
| **The app owns the output** | The framework reads but never writes. Handlers are reusable and trivially testable. |
| **Persistence is the app's business** | The framework never references a database, ORM or file layout. |
| **Small surface** | Few public types, each with one job. No dependency on third-party mediator libraries. |

### Non-goals

* Not a general command-line parser for one-shot tools with many flags (use `System.CommandLine`
  for that). QuickConsole is built for interactive and scripted *sessions* of typed commands.
* Not event sourcing, not a distributed system, no message broker. Everything runs in one process.
* Not a UI framework. Everything the user sees is the app's.

---

## 2. What an application looks like

### 2.1 Startup

```csharp
var app = QuickConsoleApp.CreateBuilder(args);
var hotels = app.RequiredArgument("hotels");
app.Services.AddSingleton<IDataContext>(_ => new DataContext(hotels));
await app.RunAsync<BookingShell>();
```

### 2.2 A query and a command

```csharp
public record AvailabilityQuery(string HotelId, DateRange Period, string RoomType)
    : IQuery<AvailabilityResponse>;

public class AvailabilityHandler(IRoomAvailabilityService rooms)
    : IQueryHandler<AvailabilityQuery, AvailabilityResponse>
{
    public Task<Result<AvailabilityResponse>> HandleAsync(AvailabilityQuery q, CancellationToken ct)
        => rooms.GetAsync(q.HotelId, q.Period, q.RoomType, ct);
}

public record SaveCommand : ICommand;       // success or failure, no value
```

### 2.3 The app's shell

```csharp
public async Task ExecuteAsync(string line, object request)
{
    var result = await dispatcher.SendAsync(request);
    // display the result or the error
}
```

`IConsoleShell` also shows the prompt, parse errors, help and the goodbye. The same `IDispatcher` serves
any other front end without going through text at all.

---

## 3. Architecture

### 3.1 Projects

```
QuickConsole.Abstractions   contracts, Result, Error, Unit, DateRange; no dependencies
QuickConsole.Cqrs           dispatcher, pipeline, events, registration
QuickConsole                app builder, prompt loop, parser, registry, binder; uses Cqrs
```

Domain and service layers reference only `QuickConsole.Abstractions`. The app references `QuickConsole`.

```
 QuickConsole:  arguments → services → loop → line → request
                                                      │
 application:                        IConsoleShell ◀──┘ calls SendAsync, displays
                                           │
 QuickConsole.Cqrs:        scope → behaviours → handler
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

### 3.5 Console side (`QuickConsole`)

`QuickConsoleApp` builds and runs the app; `IConsoleShell` is what the app implements. `Help` and `Exit`
are built-in requests, so they are parsed and aliased like the app's own.

**Command registry.** Built once at startup from types, with no handler instantiation. The name is the
type name without `Query`/`Command`, or `[ConsoleCommand("Name")]`; aliases come from the attribute and
from a dictionary the app passes in. Name and alias clashes fail at startup.

**Argument binder.** Binds `Name(a, b, c)` positionally to the record's constructor, using
`IParsable<T>`, enums, nullable and optional parameters. Errors name the parameter and show the usage
line. Still to come: named arguments (`Search(hotelId=H1, days=30, roomType=SGL)`), quoted values with
commas, `T[]` rest parameters, and parameter descriptions for the app's help.

### 3.6 Hosting and run modes

`QuickConsoleApp` uses a plain `ServiceCollection`. Later it could sit on the Generic Host for logging
and graceful shutdown, and add single-command and script modes, without changing the shell contract.

### 3.7 Testing

Handlers and validators are plain classes. What the user sees is tested by setting `app.Input` and
letting the shell write to a `StringWriter`. No testing package is needed.

### 3.8 Developer tooling (later)

* `dotnet new quickconsole`: solution with a sample loop, query, command and test.
* Analyzers for duplicate command names and unbindable parameters.
* Optional source generator replacing reflection (enables trimming and AOT).

---

## 4. From today to the target

| Today | Target |
|---|---|
| exceptions and validation handled inside `Dispatcher` | pipeline behaviours (3.3) |
| positional arguments only | named, quoted and rest arguments |
| `Save()` typed by the user | unit of work after every successful command |
| no events | in-process events after commit |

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
2. Are single-command and script modes wanted?
