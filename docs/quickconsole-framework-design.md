# QuickConsole: target design

QuickConsole is a framework for building command-driven apps quickly on CQRS: typed commands in, results
out. It is made of three segments that work together: **cqrs**, **params** and **app**.

The console is the first front end, not the only one. The same session of commands can run inside a
full-screen terminal window app, or inside a desktop app, for example with a WinForms text box as input
and the output shown in another form that subscribes to it (6.1, 6.10).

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
requests, finding the handler, validation, error reporting as values, `Help` and `Exit`, and turning
results into output items. Where the output is shown (console, terminal window, a form) is the host's
choice; how the app's own types look is the app's choice.

### Principles

| Principle | What it means in practice |
|---|---|
| **Convention over registration** | Requests and handlers are found by scanning; names and usage come from the types. |
| **One concept, one place** | Parsing, validation, logic and display are separate and each lives in exactly one place. |
| **Failures are values** | Expected failures are returned as `Result`; only bugs throw. |
| **Output is data, the host shows it** | Results become neutral output items (text, table, record, error, help). Sinks chosen by the host show them; renderers chosen by the app shape them. QuickConsole never writes to a console by itself. |
| **Any front end** | The session takes a line and returns an outcome. The console loop is one host; a terminal window or a WinForms form is another. |
| **Persistence is the app's business** | QuickConsole never references a database, ORM or file layout. |
| **Segments, not a monolith** | Each segment has one job and can be used without the others below it. |
| **Small surface** | Few public types, each with one job. No dependency on third-party mediator libraries. |
| **Proven libraries where they fit** | Rules use FluentValidation (`RuleFor(x => x.HotelId).NotEmpty().Length(2, 10)`) instead of a home-grown rule set. |

### Non-goals

* Not a general command-line parser for one-shot tools with many flags (use `System.CommandLine`
  for that). QuickConsole is built for interactive and scripted *sessions* of typed commands.
* Not event sourcing, not a distributed system, no message broker. Everything runs in one process.
* Not a UI framework: no widgets, layouts or themes. Front ends other than the console are thin adapters
  over the session, shipped as samples or add-on packages.
* No hosting framework, plugins or background jobs of its own.

---

## 2. The three segments

| Segment | Job | Used alone for |
|---|---|---|
| **cqrs** | requests, handlers, dispatcher, pipeline, `Result`, events | the same handlers behind an API, a worker or tests |
| **params** | text into typed values: command lines (`Search(H1, 30, SGL)`) and startup arguments (`--hotels file`) | any tool that needs typed input from text |
| **app** | builder, session (`Help`/`Exit`, line → request → result → output items), renderers, sinks, hosts (console loop, run modes, embedding) | – (it puts the other two together) |

```
                ┌─────────────────────────────── app ───────────────────────────────┐
 startup args ─▶│ builder ── params: args → record ── services                       │
                │                                                                    │
 host input ───▶│ session ── params: line → request ── renderers ── output items ────┼─▶ sinks ─▶ host output
 (console,      │               │                     (default + yours)              │   (console, terminal
  text box, …)  └───────────────┼────────────────────────────────────────────────────┘    window, a form, …)
                                │ SendAsync(request)
                                ▼
                 cqrs: scope → behaviours → handler → Result
```

### 2.1 How they cooperate

* **app → params:** the loop asks params to turn a line into a request; the builder asks params to bind
  the startup arguments.
* **app → cqrs:** the builder registers the handlers; the session sends each request.
* **params → app:** command names, usage and parameter descriptions feed `Help` and `Help(Name)`.
* **cqrs and params share one error model:** both return `Result` with an `Error(Code, Message)`, so the
  session renders parse errors and handler errors the same way, and run modes map codes to exit codes.
* **params and cqrs never reference each other.** Both depend only on `QuickConsole.Abstractions`.

### 2.2 Projects

| Project | Segment | Depends on |
|---|---|---|
| `QuickConsole.Abstractions` | shared: request and handler contracts, `IDispatcher`, `Result`, `Error`, `Unit`, `DateRange` | nothing |
| `QuickConsole.Cqrs` | cqrs | Abstractions, FluentValidation |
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

await app.RunAsync();                                           // console host: REPL, or a run/script mode
```

Another front end builds the session instead of running the console host (6.1):

```csharp
var output = app.AddEventOutput();                              // a sink that raises Written
await using var session = await app.BuildSessionAsync();       // runs OnStart work; no console

output.Written += item => outputForm.Append(item);              // e.g. another WinForms form
inputBox.KeyDown += async (_, e) =>
{
    if (e.KeyCode == Keys.Enter) await session.ExecuteAsync(inputBox.Text);
};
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

public class AvailabilityQueryValidator : AbstractValidator<AvailabilityQuery>    // FluentValidation
{
    public AvailabilityQueryValidator()
    {
        RuleFor(q => q.HotelId).NotEmpty().Length(2, 10);
        RuleFor(q => q.RoomType).NotEmpty().Length(2, 10);
        RuleFor(q => q.Period.To).LessThan(q => q.Period.From.AddDays(366)).WithMessage("period: at most a year");
    }
}
```

Validators are found by scanning, like handlers, and may take services from DI (for example to check
that a hotel exists). Every failure comes back in one `Validation` error.

### 3.3 The app's presentation

Small apps write no presentation code: the default renderers (6.7) turn any result into output items,
and every host can show those. An app that wants its own look for a type registers a renderer:

```csharp
public class PeriodsRenderer : IResultRenderer<SearchResponse>
{
    public IEnumerable<OutputItem> Render(SearchResponse search) =>
        [new TextOutput(string.Join(Environment.NewLine, search.Periods.Select(Format)))];
}
```

Renderers know nothing about the host: the same renderer feeds the console, a terminal window and a form.

### 3.4 A test

```csharp
var run = await QuickConsoleTest.RunAsync(["Save()"], services => services.AddSingleton(fakeStore));

Assert.That(run.Outcomes.Single().Result.IsSuccess);     // run.Output holds the output items, run.Transcript the text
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
`Cancelled` to come. An `Error` will also carry optional **details**, a list of `ErrorDetail(Field, Message)`,
so a validation error lists each failing field and a form host can show each message next to its field.
`Message` stays a readable summary; equality includes the details.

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
  | 3 | `ValidationBehavior` | every FluentValidation validator for the request (usually an `AbstractValidator<TRequest>`), sync and async rules; all failures in one `Error.Validation` with one detail per failure. |
  | 4 | `EventBehavior` | commands only: publishes the events the handler raised, after it succeeds. |
  | – | your own | `IPipelineBehavior<TRequest, TResponse>`, ordered by an `Order` property; for example saving after each command. |

  Today the dispatcher runs QuickConsole's own `IValidator<T>` and catches exceptions itself; both move
  into behaviours, and the own `IValidator<T>` is replaced by FluentValidation (C4).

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
  request's constructor is a `Validation` error, not `Unexpected`; once errors have details, its
  parameter name becomes the detail's field.

### 5.2 Startup arguments

The same binder binds `--name value` pairs to a record: `app.Arguments<BookingArgs>()`. Parameter names
match case-insensitively; defaults make an argument optional; a missing or invalid one fails before
startup with a usage line built from the record (`--hotels <file> --bookings <file>`).
`RequiredArgument(name)` stays as a shortcut for a single value.

Rules beyond types use the same validators as commands: an `AbstractValidator<BookingArgs>` (or one for
an options class) runs before startup, and every failure is reported with the usage line; the app does
not start.

Startup arguments are also part of `app.Configuration`, which is registered as `IConfiguration` with
options support: `--Section:Key value` overrides a settings file, and handlers can take `IOptions<T>`
bound with `app.Options<T>(section)`. Settings files are added with `app.AddSettingsFile(path, optional)`,
which keeps them before the command line, so an override applies even to values the app reads before it
runs.

---

## 6. Segment: app

### 6.1 Builder, session and hosts

`QuickConsoleApp` reads startup arguments, collects services, aliases, renderers, sinks and startup work,
registers the handlers and builds a **session**, the host-neutral core:

```csharp
public interface ICommandSession : IAsyncDisposable
{
    IReadOnlyList<CommandInfo> Commands { get; }      // for help, completion, menus
    bool IsClosed { get; }                            // after Exit()
    Task<SessionOutcome> ExecuteAsync(string line, CancellationToken ct = default);
}
```

`ExecuteAsync` parses the line, answers `Help` and `Exit`, sends anything else through the dispatcher,
renders the outcome into output items and passes them to every registered `IOutputSink`. It returns a
`SessionOutcome`: the line, the request, the `Result` and its kind (result, help, exit, blank, parse
error), so a host can also act on it directly. The session never reads input and never writes to a
console.

A **host** owns input and decides where output goes:

| Host | Input | Output | Where |
|---|---|---|---|
| console | `TextReader` prompt loop; run and script modes; Ctrl+C | console text sink | built in: `app.RunAsync()` |
| embedded | the app calls `ExecuteAsync`, for example on a text box's Enter key | sinks the app registers, for example `app.AddEventOutput()` raising `Written` for another form to subscribe to | built in: `app.BuildSessionAsync()`, no UI code |
| terminal window | input line with history in a full-screen terminal UI | output pane | add-on package (6.10) |

**Output items** are plain records every host can show:

| Item | Made from |
|---|---|
| `TextOutput(text)` | a string or scalar |
| `TableOutput(columns, rows)` | a collection of records |
| `RecordOutput(fields)` | one object |
| `SuccessOutput` | `Unit` ("OK") |
| `ErrorOutput(error)` | a failed result or a line that could not be parsed; carries the per-field details |
| `HelpOutput(commands)` | `Help()` or `Help(Name)` |
| `ExitOutput` | `Exit()` or the end of input |

Each item carries the line it answers. **Renderers** (`IResultRenderer<T>`) turn results into items; the
default ones cover every shape (6.7), the app adds its own per type. **Sinks** (`IOutputSink`) receive
the items: the console text sink, an event sink, a recording sink for tests, a JSON sink for scripts.

**Threading.** Sinks are called on the context `ExecuteAsync` was called from, so a WinForms handler can
touch its controls directly. The session does not use `ConfigureAwait(false)` on the way to the sinks.
Long commands run asynchronously; one command runs at a time per session (a second `ExecuteAsync` while
one is running waits).

The session exists (plan slice H1): `RunAsync` builds it and the prompt loop is the console host on top
of it. Until H3 it is built only inside `RunAsync`, and `IAsyncDisposable` waits until the session owns
the service provider. A constructor that rejects a value (F6) gives kind parse error with code
`Validation`: the kind says where the line stopped, the code says why.

`IConsoleShell` is today's single presentation class: the console host passes it each outcome
(`ShowResult`, `ShowError`, `ShowHelp`, `ShowExit`) and it no longer sends requests. It is replaced by
renderers and sinks (plan slice H2). The booking app's formats become renderers.

### 6.2 Built-in commands

`Help`, `Help(Name)` and `Exit` are built-in requests, so they are parsed and aliased like the app's own.

### 6.3 Run modes (console host)

| Mode | Invocation | Behaviour |
|---|---|---|
| Interactive | `app` | prompt loop |
| Single command | `app run "Search(H1, 30, SGL)"`, or `app Search H1 30 SGL` | one command, then exit |
| Script | `app script commands.txt` | lines in order, stop at the first failure unless `--continue` |

Exit codes: 0 success, 1 failed result, 2 parse error, 70 unexpected, taken from each `SessionOutcome`.
With `--output json` the console host uses the JSON sink: every result and error is written as one JSON
object per command, so any app can be used from scripts.

### 6.4 Cancellation

`ExecuteAsync` takes a `CancellationToken`. The console host cancels it on Ctrl+C and returns to the
prompt; a second Ctrl+C at the prompt exits. Other hosts pass their own token, for example from a Cancel
button.

### 6.5 Console text sink

How the console host shows output items:

* `TableOutput` as aligned columns, `RecordOutput` as key/value lines;
* coloured success and error lines, switched off when output is redirected;
* a progress indicator for long commands.

Other hosts show the same items their own way: a grid in a form, a list view in a terminal window.

### 6.6 Interactive line editing (console host)

When the console is interactive: history with the arrow keys, Tab completion of command names and
aliases, and basic line editing. Off when input is redirected.

### 6.7 Default renderers

Default renderers let a new app start with requests and handlers only, in any host:

| Result | Output item |
|---|---|
| a collection of records | `TableOutput`, columns from public properties |
| one object | `RecordOutput` |
| `Unit` | `SuccessOutput` |
| a scalar or string | `TextOutput` |
| an `Error` | `ErrorOutput` with code and message |

An app adjusts single types with `IResultRenderer<T>` registered in DI. With the console host, a new app
needs no presentation code at all.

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
"days (number):", "roomType [SGL|DBL]:") instead of failing. The session asks through an
`IArgumentPrompter` the host provides: the console host reads the next lines, a desktop host may show a
small dialog, and a host without one gets the usage error. Run and script modes still fail with the
usage line.

### 6.10 Other hosts

* **Embedded** (built in): `app.BuildSessionAsync()` gives the session without any console. The host
  calls `ExecuteAsync` with each line and registers sinks. A WinForms sample (`samples/BookingWinForms`,
  Windows only) shows a text box as input and the output in a second form subscribed to an event sink.
* **Terminal window** (add-on, optional): `QuickConsole.Terminal` runs the session in a full-screen
  terminal UI with an output pane, an input line with history and completion from `Commands`, and a
  status line. Built on a terminal UI library (open question 7).
* **Anything else** (a chat bot, a web page with a command box, a test) uses the same session and sinks.

---

## 7. Cross-cutting

* **Testing (`QuickConsole.Testing`):** runs lines through the real session with test services and a
  recording sink, and returns the outcomes, the output items and the text transcript, so a test is about
  five lines. Handlers and validators stay
  plain classes for unit tests.
* **Getting started:** `samples/HelloQuickConsole` (about 30 lines) and `dotnet new quickconsole`.
* **Scaffolding:** `dotnet quickconsole add query ListOrders` writes the request, handler and test.
* **Snapshot tests:** the testing package compares a run's transcript with a stored file.
* **Packaging:** NuGet packages per project in 2.2.
* **Later, optional:** analyzers (duplicate names, unbindable parameters) and a source generator for the
  registry and invokers (trimming and AOT).
* **Add-on packages, outside the core:** `QuickConsole.Storage.Json` (JSON file store and a
  save-after-command behaviour), `QuickConsole.Spectre` (a console sink on Spectre.Console) and
  `QuickConsole.Terminal` (the terminal window host, 6.10).

---

## 8. Current state

| Segment | Done | Open |
|---|---|---|
| cqrs | contracts, dispatcher with scope per request, `SendAsync(object)`, `IValidator<T>`, `Result` | behaviours, extra error codes and error details, FluentValidation, events |
| params | line parser, registry, positional binder, aliases, case-insensitive names, struct requests, "did you mean", constructor rejections as validation, `DateRange`, `RequiredArgument` | own project, startup-argument records, quoted/named/rest, converters, descriptions |
| app | `QuickConsoleApp`, `IConsoleShell`, session API with the console host on top, `Help`, `Exit`, `OnStart`, handler check at startup, blank line keeps the session | output items and sinks, embedding, default renderers, WinForms sample, terminal window host, configuration in DI, inline handlers, `Help(Name)`, cancellation, run modes, JSON output, prompting, console text sink, line editing |
| cross-cutting | tests for each segment | testing package with snapshots, sample, template, scaffolding, packaging, add-ons |

The review of December 2026 found gaps that became the fixes track in the plan; it is closed. F1 and F3–F7
are done, and configuration in DI (F2) moved to the params track as P8.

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
| D8 | Who writes output | **Hosts, through sinks**; results become output items through default renderers and the app's own | Apps differ in what they show and where: the same commands must work in a console, a terminal window and a desktop form, and a new app should need no presentation code. |
| D9 | Segment boundaries | **Namespaces first, packages when needed alone** | Avoids splitting before the boundaries settle. |
| D10 | Startup arguments and command arguments | **One binder for both** | Same conversion rules and error messages everywhere. |
| D11 | Persistence and saving | **Left to the app** | Stores differ too much; an app-level behaviour covers saving after commands. |
| D12 | Handler failures | **`Result` for expected, exceptions for faults** | One catch in the pipeline; handlers stay free of `try/catch`, and signatures say how they fail. |
| D13 | Front ends | **A host-neutral session**; the console loop is one host | Lets the same app run in a console, a terminal window or a WinForms form; the console-only features (run modes, line editing, Ctrl+C) sit in the console host. |
| D14 | Validation rules | **FluentValidation, built into cqrs**; QuickConsole's own `IValidator<T>` is removed | A rich, well-known rule set (lengths, ranges, regex, conditions, async rules, custom messages) for free; validators stay plain app classes behind one behaviour. Abstractions keeps no dependency, so domain projects do not need it. |

### Open questions for the owner

1. Named arguments as `key=value` or `--key value`? (Recommendation: `key=value`, because it stays
   inside the `Name(...)` syntax.)
2. Are single-command and script modes wanted in the first release?
3. Console text sink: own formatting, or a thin adapter over Spectre.Console?
4. Own line editing (history, completion), or leave it to the terminal?
5. Inline handlers (6.8): wanted, or does one way (records and handler classes) keep things simpler?
6. Add-on packages: in this repository, or separate ones?
7. Terminal window host: on an existing terminal UI library (Terminal.Gui), or a small own one?
   (Recommendation: Terminal.Gui in an add-on package, so the core keeps no third-party dependency.)
8. Output delivery for embedded hosts: `IOutputSink` plus an event sink (planned), or also
   `IObservable<OutputItem>`? (Recommendation: sinks and the event sink; an observable adapter is a few
   lines in the app.)
