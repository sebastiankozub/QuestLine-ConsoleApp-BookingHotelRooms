# QuickConsole: target design

QuickConsole is a framework for building console apps quickly on CQRS. It is made of three segments
that work together: **cqrs**, **params** and **app**.

The plan to get there is in [quickconsole-implementation-plan.md](quickconsole-implementation-plan.md).
The current state and usage are in [../QuickConsole/README.md](../QuickConsole/README.md). The cqrs
segment, what it has and what it still needs, is covered in [quickconsole-cqrs.md](quickconsole-cqrs.md).

## 1. Goal

**Make building a console application with real structure (commands, queries, validation, services,
tests) as quick as writing a script, without giving up the structure.**

A developer who has a use case writes:

1. a `record` describing the input,
2. a handler class containing only the logic,
3. a line in the app's shell, if the default text isn't good enough.

QuickConsole does the rest: reading startup arguments and command lines, converting text into typed
requests, finding the handler, validation, error reporting as values, `Help` and `Exit`. Calling `Send`
and writing the output stay in the app.

### Principles

| Principle | What it means in practice |
|---|---|
| **Convention over registration** | Requests and handlers are found by scanning; names and usage come from the types. |
| **One concept, one place** | Parsing, validation, logic and display are separate and each lives in exactly one place. |
| **Failures are values** | Expected failures are returned as `Result`; only bugs throw. |
| **The app owns the output** | QuickConsole reads but never writes. It offers output helpers the app may call. |
| **Persistence is the app's business** | QuickConsole never references a database, ORM or file layout. |
| **Segments, not a monolith** | Each segment has one job and can be used without the others below it. |
| **Small surface** | Few public types, each with one job. No dependency on third-party mediator libraries. |

### Non-goals

* Not a general command-line parser for one-shot tools with many flags (use `System.CommandLine`
  for that). QuickConsole is built for interactive and scripted *sessions* of typed commands.
* Not event sourcing, not a distributed system, no message broker. Everything runs in one process.
* Not a UI framework. Everything the user sees is the app's.
* No hosting framework, plugins or background jobs of its own.

---

## 2. The three segments

| Segment | Job | Used alone for |
|---|---|---|
| **cqrs** | requests, handlers, dispatcher, pipeline, `Result`, events | the same handlers behind an API, a worker or tests |
| **params** | text into typed values: command lines (`Search(H1, 30, SGL)`) and startup arguments (`--hotels file`) | any tool that needs typed input from text |
| **app** | builder, prompt loop, `Help`/`Exit`, run modes, the shell contract, output helpers | – (it puts the other two together) |

```
                 ┌──────────────────────────── app ────────────────────────────┐
 startup args ──▶│ builder ── params: args → record ── services                 │
 command line ──▶│ loop ───── params: line → request ── IConsoleShell (yours) ─┼──▶ output (yours)
                 └─────────────────────────────────────────────┬────────────────┘
                                                               │ SendAsync(request)
                                                               ▼
                                     cqrs: scope → behaviours → handler → Result
```

### 2.1 How they cooperate

* **app → params:** the loop asks params to turn a line into a request; the builder asks params to bind
  the startup arguments.
* **app → cqrs:** the builder registers the handlers; the shell sends each request.
* **params → app:** command names, usage and parameter descriptions feed `Help` and `Help(Name)`.
* **cqrs and params share one error model:** both return `Result` with an `Error(Code, Message)`, so the
  shell shows parse errors and handler errors the same way, and run modes map codes to exit codes.
* **params and cqrs never reference each other.** Both depend only on `QuickConsole.Abstractions`.

### 2.2 Projects

| Project | Segment | Depends on |
|---|---|---|
| `QuickConsole.Abstractions` | shared: request and handler contracts, `IDispatcher`, `Result`, `Error`, `Unit`, `DateRange` | nothing |
| `QuickConsole.Cqrs` | cqrs | Abstractions |
| `QuickConsole.Params` | params | Abstractions |
| `QuickConsole` | app | Cqrs, Params |
| `QuickConsole.Testing` | test helpers | QuickConsole |

Domain and service projects reference only `QuickConsole.Abstractions`. The app references `QuickConsole`.
Today params lives inside the `QuickConsole` project as a namespace; it becomes its own project once its
boundary is clean (plan slice P1). New areas start as namespaces and become packages only when someone
needs them on their own.

---

## 3. What an application looks like

### 3.1 Startup

```csharp
public record BookingArgs(string Hotels, string Bookings);     // --hotels <file> --bookings <file>

var app = QuickConsoleApp.CreateBuilder(args);
var files = app.Arguments<BookingArgs>();                       // params; fails with usage when missing

app.Services.AddSingleton<IDataContext>(_ => new DataContext(files.Hotels, files.Bookings));
app.OnStart(services => services.GetRequiredService<IDataContext>().Initialization);

await app.RunAsync<BookingShell>();                             // REPL, or a run/script mode from args
```

### 3.2 A query and a command

```csharp
[Description("Free rooms per day")]
public record AvailabilityQuery(
    [Description("Hotel id")] string HotelId,
    [Description("yyyyMMdd or yyyyMMdd-yyyyMMdd")] DateRange Period,
    [Description("Room type")] string RoomType) : IQuery<AvailabilityResponse>;

public class AvailabilityHandler(IRoomAvailabilityService rooms)
    : IQueryHandler<AvailabilityQuery, AvailabilityResponse>
{
    public Task<Result<AvailabilityResponse>> HandleAsync(AvailabilityQuery q, CancellationToken ct)
        => rooms.GetAsync(q.HotelId, q.Period, q.RoomType, ct);
}

public record SaveCommand : ICommand;       // success or failure, no value
```

### 3.3 The app's shell

Small apps use the built-in default shell (6.7) and write no shell at all. An app that wants its own
presentation implements `IConsoleShell`:

```csharp
public async Task<Result> ExecuteAsync(string line, object request, CancellationToken ct)
{
    var result = await dispatcher.SendAsync(request, ct);

    if (result.IsFailure) ShowError(line, result.Error);
    else output.Table(result.Value);              // optional output helper

    return result;                                // lets run modes choose the exit code
}
```

### 3.4 A test

```csharp
var run = await QuickConsoleTest.RunAsync<BookingShell>(["Save()"], services => services.AddSingleton(fakeStore));

Assert.That(run.Results.Single().IsSuccess);
```

---

## 4. Segment: cqrs

Gap analysis and the booking sample's path to full CQRS: [quickconsole-cqrs.md](quickconsole-cqrs.md).

### 4.1 Contracts (`QuickConsole.Abstractions`)

```csharp
public interface IRequest<TResponse>;
public interface ICommand : IRequest<Unit>;
public interface ICommand<TResponse> : IRequest<TResponse>;
public interface IQuery<TResponse> : IRequest<TResponse>;

public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    Task<Result<TResponse>> HandleAsync(TRequest request, CancellationToken ct);
}
// ICommandHandler<TCommand>, ICommandHandler<TCommand, TResponse>, IQueryHandler<TQuery, TResponse>

public interface IDispatcher
{
    Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken ct = default);
    Task<Result<object>> SendAsync(object request, CancellationToken ct = default);   // type known at run time
}
```

`Error` codes: `Parse`, `Validation`, `NotFound`, `Unexpected` today; `Conflict`, `Forbidden` and
`Cancelled` to come.

**Errors versus exceptions.** Handlers return expected failures as a failed `Result` and let faults
throw. `ExceptionBehavior` is the single place that turns an exception into `Error.Unexpected`, so
handlers have no `try/catch` unless they translate one specific exception into a meaningful error. See
[quickconsole-cqrs.md § 2.3](quickconsole-cqrs.md#23-outcomes-as-values).

### 4.2 Dispatcher and pipeline (`QuickConsole.Cqrs`)

* **Resolution:** a cached invoker per request type; the handler comes from a **new DI scope per
  request**.
* **Pipeline:** behaviours wrap the handler, outermost first:

  | Order | Behaviour | Role |
  |---|---|---|
  | 1 | `ExceptionBehavior` | unexpected exceptions become `Error.Unexpected`; cancellation becomes `Error.Cancelled`. |
  | 2 | `LoggingBehavior` | request name, outcome and duration through `ILogger`. |
  | 3 | `ValidationBehavior` | DataAnnotations on the record plus any `IValidator<TRequest>`; every violation in one `Error.Validation`. |
  | 4 | `EventBehavior` | commands only: publishes the events the handler raised, after it succeeds. |
  | – | your own | `IPipelineBehavior<TRequest, TResponse>`, ordered by an `Order` property; for example saving after each command. |

  Today the dispatcher runs `IValidator<T>` and catches exceptions itself; both move into behaviours.

### 4.3 Events, and what is left to the app

* **Events:** `IEvent`, `IEventHandler<TEvent>` and `IEventCollector` (`events.Raise(new RoomBooked(...))`),
  published in process, in order, after the command succeeds. A failing event handler is reported but
  does not undo the command.
* **Persistence is the app's business.** The framework has no unit of work, repositories or storage
  format. Handlers depend on ports the app defines; when to save is the app's choice, for example in its
  own behaviour.
* **Read side:** query handlers depend on read ports the app defines, which it may keep current with
  event handlers (projections). See the booking sample in [quickconsole-cqrs.md](quickconsole-cqrs.md).

---

## 5. Segment: params

### 5.1 Command lines

`ConsoleCommands` turns `Name(a, b, c)` into a request record.

* **Registry:** built once from public request types, classes or structs. The name is the type name
  without `Query`/`Command`, or `[ConsoleCommand("Name")]`; aliases come from the attribute and from the
  app. Names and aliases match ignoring case. Clashes, and commands without a handler, fail at startup.
* **Binding:** positional, to the record's constructor; `IParsable<T>`, enums, nullable and optional
  parameters.
* **To come:**
  * quoted values with commas: `AddGuest("Doe, John", 2)`;
  * named arguments: `Search(hotelId=H1, days=30, roomType=SGL)`, which also skip optional ones;
  * rest parameters (`params string[] Tags`);
  * `ICommandArgumentConverter<T>` for types that are not `IParsable<T>`;
  * `[Description]` or XML doc comments on the record and its parameters, exposed through `CommandInfo`
    for help, completion and prompting.
* **Errors** name the parameter, the text and the usage line:
  `'abc' is not a valid whole number for 'daysAhead'. Usage: Search(hotelId, daysAhead, roomType)`.
  An unknown name suggests the closest command (`Did you mean Search?`). An `ArgumentException` from the
  request's constructor is a `Validation` error, not `Unexpected`.

### 5.2 Startup arguments

The same binder binds `--name value` pairs to a record: `app.Arguments<BookingArgs>()`. Parameter names
match case-insensitively; defaults make an argument optional; a missing or invalid one fails before
startup with a usage line built from the record (`--hotels <file> --bookings <file>`).
`RequiredArgument(name)` stays as a shortcut for a single value.

Startup arguments are also part of `app.Configuration`, which is registered as `IConfiguration` with
options support: `--Section:Key value` overrides a settings file, and handlers can take `IOptions<T>`
bound with `app.Options<T>(section)`.

---

## 6. Segment: app

### 6.1 Builder and shell

`QuickConsoleApp` reads startup arguments, collects services, aliases and startup work, registers the
handlers and runs. `IConsoleShell` is the app's single presentation class:

| Member | Called when |
|---|---|
| `ShowPrompt()` | before each line |
| `ExecuteAsync(line, request, ct)` | a line became a request; the shell sends it and shows the outcome |
| `ShowError(line, error)` | a line could not be parsed, or execution threw |
| `ShowHelp(line, commands)` | `Help()`, or `Help(Name)` with one command and its parameters |
| `ShowExit(line)` | `Exit()` or the end of input; a blank line only shows the prompt again |

Planned contract changes: `ExecuteAsync` takes a `CancellationToken` and returns the `Result`, so run
modes know the outcome.

### 6.2 Built-in commands

`Help`, `Help(Name)` and `Exit` are built-in requests, so they are parsed and aliased like the app's own.

### 6.3 Run modes

| Mode | Invocation | Behaviour |
|---|---|---|
| Interactive | `app` | prompt loop |
| Single command | `app run "Search(H1, 30, SGL)"`, or `app Search H1 30 SGL` | one command, then exit |
| Script | `app script commands.txt` | lines in order, stop at the first failure unless `--continue` |

Exit codes: 0 success, 1 failed result, 2 parse error, 70 unexpected. With `--output json`, every
result and error is written as one JSON object per command, so any app can be used from scripts.

### 6.4 Cancellation

Ctrl+C cancels the running command and returns to the prompt; a second Ctrl+C at the prompt exits.

### 6.5 Output helpers

Optional helpers the shell may call; QuickConsole never calls them itself:

* a table writer for a list of records (columns from public properties, aligned);
* coloured success and error lines, switched off when output is redirected;
* a progress indicator for long commands.

### 6.6 Interactive line editing

When the console is interactive: history with the arrow keys, Tab completion of command names and
aliases, and basic line editing. Off when input is redirected.

### 6.7 Default shell

An optional `DefaultShell` lets a new app start with requests and handlers only:

| Result | Shown as |
|---|---|
| a collection of records | a table, columns from public properties |
| one object | key/value lines |
| `Unit` | `OK` |
| a scalar or string | the value |
| an `Error` | coloured line with code and message |

An app adjusts single types with `IResultRenderer<T>` registered in DI, and replaces the whole shell
when it needs to. `app.RunAsync()` without a shell type uses the default shell.

### 6.8 Inline handlers

For small tools a command can be a lambda:

```csharp
app.Command("Ping", (int n) => n * 2);
app.Query("Hotels", (IHotelStore store) => store.All());
```

Parameters that are `IParsable<T>` are command arguments; the rest come from DI. Each lambda becomes a
generated request and handler, so the pipeline, help and tests treat it like any other command. A
command that grows moves to a request record and a handler class without changing its name.

### 6.9 Prompting for missing arguments

In interactive mode, `Search()` with required arguments missing asks for each one ("hotelId:",
"days (number):", "roomType [SGL|DBL]:") instead of failing. Run and script modes still fail with the
usage line.

---

## 7. Cross-cutting

* **Testing (`QuickConsole.Testing`):** runs lines through the real app with test services and returns
  what the shell received and the results, so a test is about five lines. Handlers and validators stay
  plain classes for unit tests.
* **Getting started:** `samples/HelloQuickConsole` (about 30 lines) and `dotnet new quickconsole`.
* **Scaffolding:** `dotnet quickconsole add query ListOrders` writes the request, handler and test.
* **Snapshot tests:** the testing package compares a run's transcript with a stored file.
* **Packaging:** NuGet packages per project in 2.2.
* **Later, optional:** analyzers (duplicate names, unbindable parameters) and a source generator for the
  registry and invokers (trimming and AOT).
* **Add-on packages, outside the core:** `QuickConsole.Storage.Json` (JSON file store and a
  save-after-command behaviour) and `QuickConsole.Spectre` (renderers on Spectre.Console).

---

## 8. Current state

| Segment | Done | Open |
|---|---|---|
| cqrs | contracts, dispatcher with scope per request, `SendAsync(object)`, `IValidator<T>`, `Result` | behaviours, extra error codes, events |
| params | line parser, registry, positional binder, aliases, case-insensitive names, `DateRange`, `RequiredArgument` | struct requests, "did you mean", own project, startup-argument records, quoted/named/rest, converters, descriptions |
| app | `QuickConsoleApp`, `IConsoleShell`, loop, `Help`, `Exit`, `OnStart`, handler check at startup, blank line keeps the session | configuration in DI, default shell, inline handlers, `Help(Name)`, cancellation, run modes, JSON output, prompting, output helpers, line editing |
| cross-cutting | tests for each segment | testing package with snapshots, sample, template, scaffolding, packaging, add-ons |

The review of December 2026 found the gaps listed first in each "Open" cell; they are the fixes track
(F1–F7) in the plan.

---

## 9. Decisions

| # | Decision | Choice | Why |
|---|---|---|---|
| D1 | Own dispatcher or a mediator library | **Own** | MediatR is now commercially licensed; our needs are small and the error model is ours. |
| D2 | Reflection or source generator | **Reflection first**, generator later | Value sooner; the generator only changes how metadata is produced. |
| D3 | Positional or named arguments | **Both** | Positional is fastest to type; named makes long commands readable. |
| D4 | Commands return a value | **Allowed** (`ICommand<TResponse>`) | Strict void commands force a follow-up query to learn an id. |
| D5 | Events | **In process, after the command succeeds** | Lets apps build projections and notifications; kept small. |
| D6 | Where `Result` lives | **`QuickConsole.Abstractions`** | Services use it without referencing the console. |
| D7 | Target frameworks | **net8.0 now; net10.0 when the repo moves** | Keeps CI green; nothing newer is needed. |
| D8 | Who writes output | **The app's shell**; QuickConsole offers helpers and an optional default shell | Apps differ most in what they show, but a new app should not need a shell to start. |
| D9 | Segment boundaries | **Namespaces first, packages when needed alone** | Avoids splitting before the boundaries settle. |
| D10 | Startup arguments and command arguments | **One binder for both** | Same conversion rules and error messages everywhere. |
| D11 | Persistence and saving | **Left to the app** | Stores differ too much; an app-level behaviour covers saving after commands. |
| D12 | Handler failures | **`Result` for expected, exceptions for faults** | One catch in the pipeline; handlers stay free of `try/catch`, and signatures say how they fail. |

### Open questions for the owner

1. Named arguments as `key=value` or `--key value`? (Recommendation: `key=value`, because it stays
   inside the `Name(...)` syntax.)
2. Are single-command and script modes wanted in the first release?
3. Own output helpers, or a thin adapter over Spectre.Console?
4. Own line editing (history, completion), or leave it to the terminal?
5. Inline handlers (6.8): wanted, or does one way (records and handler classes) keep things simpler?
6. Add-on packages: in this repository, or separate ones?
