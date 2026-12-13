# QuickConsole: target design

QuickConsole is a framework for building command-driven apps quickly on CQRS: typed commands in, results
out. It is made of three segments that work together: **cqrs**, **params** and **app**.

The console is the first front end, not the only one. The same session of commands can run inside a
full-screen terminal window app, or inside a desktop app, for example with a WinForms text box as input
and the output shown in another form that subscribes to it (6.1, 6.9). An existing app built on
something else, such as an ASP.NET app, can add a few queries and be questioned from a shell (6.10).

The plan to get there is in [quickconsole-implementation-plan.md](quickconsole-implementation-plan.md).
The current state and usage are in [../QuickConsole/README.md](../QuickConsole/README.md). The cqrs
segment, what it has and what it still needs, is covered in [quickconsole-cqrs.md](quickconsole-cqrs.md).

## 1. Goal

**Make building a console application with real structure (commands, queries, validation, services,
tests) as quick as writing a script, without giving up the structure.**

A developer who has a use case writes:

1. a `record` describing the input,
2. a handler class containing only the logic,
3. a line in the app's text formatter, if it wants human-readable text instead of the JSON default.

QuickConsole does the rest: reading startup arguments and command lines, converting text into typed
requests, finding the handler, validation, error reporting as values, `Help` and `Exit`, and turning
every outcome over to the output sinks as the typed C# result. Where output goes (console, a file, a
form) and in what format (JSON by default, or text from a formatter the app injects) is the app's
choice, and it may attach several.

### Principles

| Principle | What it means in practice |
|---|---|
| **Convention over registration** | Requests and handlers are found by scanning; names and usage come from the types. |
| **One concept, one place** | Parsing, validation, logic and display are separate and each lives in exactly one place. |
| **Failures are values** | Expected failures are returned as `Result`; only bugs throw. |
| **Output is data, the sinks show it** | The flow ends in the handler's C# object. Sinks receive it; a text sink turns it into text with a formatter (JSON built in and the default, or the app's own), a form binds it to a grid. QuickConsole never writes to a console unless the console host's default JSON output does. |
| **Any front end** | The session takes a line and returns an outcome. The console loop is one host; a terminal window or a WinForms form is another. |
| **Persistence is the app's business** | QuickConsole never references a database, ORM or file layout. |
| **Segments, not a monolith** | Each segment has one job and can be used without the others below it. |
| **Small surface** | Few public types, each with one job. No dependency on third-party mediator libraries. |
| **Proven libraries where they fit** | Rules use FluentValidation (`RuleFor(x => x.HotelId).NotEmpty().Length(2, 10)`) instead of a home-grown rule set. |

### Non-goals

* Not a general command-line parser for one-shot tools with many flags (use `System.CommandLine`
  for that). QuickConsole is built for interactive and scripted *sessions* of typed commands.
* Not event sourcing, not a distributed system, no message broker. Commands run in the process that owns
  the services; the inspection pipe (6.10) only carries lines to that process and outcomes back.
* Not a UI framework: no widgets, layouts or themes. Front ends other than the console are thin adapters
  over the session, shipped as samples or add-on packages.
* No hosting framework, plugins or background jobs of its own.

---

## 2. The three segments

| Segment | Job | Used alone for |
|---|---|---|
| **cqrs** | requests, handlers, dispatcher, pipeline, `Result`, events | the same handlers behind an API, a worker or tests |
| **params** | text into typed values: command lines (`Search(H1, 30, SGL)`) and startup arguments (`--hotels file`) | any tool that needs typed input from text |
| **app** | builder, session (`Help`/`Exit`, line → request → result → outcome), sinks and formatters, hosts (console loop, run modes, embedding) | – (it puts the other two together) |

```
                ┌─────────────────────────────── app ───────────────────────────────┐
 startup args ─▶│ builder ── params: args → record ── services                       │
                │                                                                    │
 host input ───▶│ session ── params: line → request ── result ── typed outcome ───────┼─▶ sinks ─▶ text (formatter:
 (console,      │               │                                                    │   JSON or yours),
  text box, …)  └───────────────┼────────────────────────────────────────────────────┘   a form, a test, …
                                │ SendAsync(request)
                                ▼
                 cqrs: scope → behaviours → handler → Result
```

### 2.1 How they cooperate

* **app → params:** the session asks params to turn a line into a request; the builder asks params to bind
  the startup arguments.
* **app → cqrs:** the builder registers the handlers; the session sends each request.
* **params → app:** command names, usage and parameter descriptions feed `Help` and `Help(Name)`.
* **cqrs and params share one error model:** both return `Result` with an `Error(Code, Message)`, so sinks and
  formatters show parse errors and handler errors the same way, and run modes map codes to exit codes.
* **params and cqrs never reference each other.** Both depend only on `QuickConsole.Abstractions`.

### 2.2 Projects

| Project | Segment | Depends on |
|---|---|---|
| `QuickConsole.Abstractions` | shared: request and handler contracts, `IDispatcher`, `Result`, `Error`, `Unit`, `DateRange` | nothing |
| `QuickConsole.Cqrs` | cqrs | Abstractions, FluentValidation |
| `QuickConsole.Params` | params | Abstractions |
| `QuickConsole` | app | Cqrs, Params |
| `QuickConsole.Testing` | test helpers | QuickConsole |
| `QuickConsole.Hosting` | inspecting a generic-host app (`-r`, `-p`, the pipe), 6.10 | QuickConsole, Microsoft.Extensions.Hosting |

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

output.Written += outcome => outputForm.Show(outcome);          // e.g. another WinForms form, binds the value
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

Small apps write no presentation code: the console host writes each outcome as JSON. The result stays a
C# object until a sink takes it, so an app chooses where it goes and in which format, and may attach
several sinks:

```csharp
app.AddTextOutput(Console.Out, new BookingTextFormatter());     // the booking app's own text
app.AddJsonOutput(File.CreateText("session.jsonl"));            // built-in JSON, one object per line
```

A formatter turns an outcome into text and knows nothing about where the text goes:

```csharp
public sealed class BookingTextFormatter : IOutputFormatter
{
    public string Format(SessionOutcome outcome) => outcome.Result switch
    {
        { IsFailure: true } failed => $"Failed to execute given command  [{outcome.Line}]...",
        { Value: SearchResponse search } => Periods(search.Periods),
        ...
    };
}
```

A host that is not text (a form, a test) attaches its own `IOutputSink` and uses the objects directly.

### 3.4 A test

```csharp
var run = await QuickConsoleTest.RunAsync(["Save()"], services => services.AddSingleton(fakeStore));

Assert.That(run.Outcomes.Single().Result.IsSuccess);     // run.Transcript holds the text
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

`QuickConsoleApp` reads startup arguments, collects services, aliases, sinks and startup work,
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
passes the outcome to every attached `IOutputSink` and returns it. A `SessionOutcome` is the line, the
request, the `Result` with the handler's C# value and its kind (result, help, exit, blank, parse error),
so a host can also act on it directly. Blank lines go to no sink. The session never reads input and never writes to a
console.

A **host** owns input and decides where output goes:

| Host | Input | Output | Where |
|---|---|---|---|
| console | `TextReader` prompt loop; run and script modes; Ctrl+C | the sinks the app attached; JSON to the console when none | built in: `app.RunAsync()` |
| embedded | the app calls `ExecuteAsync`, for example on a text box's Enter key | sinks the app attaches, for example `app.AddEventOutput()` raising `Written` for another form to subscribe to | built in: `app.BuildSessionAsync()`, no UI code |
| terminal window | input line with history in a full-screen terminal UI | output pane | add-on package (6.9) |
| inspection pipe | lines from the `-r` client over a local pipe | JSON back over the pipe | `QuickConsole.Hosting` (6.10) |

**Output** (plan slice H2) keeps the result a C# object to the end:

```csharp
public interface IOutputSink   { ValueTask WriteAsync(SessionOutcome outcome, CancellationToken ct); }
public interface IOutputFormatter { string Format(SessionOutcome outcome); }   // for text sinks only
```

| Piece | Job |
|---|---|
| `IOutputSink` | where an outcome goes. The app attaches any number: `app.AddOutput(sink)`; each gets every outcome, in the order attached. |
| `TextSink(writer, formatter)` | writes the formatter's text to a `TextWriter`: `app.AddTextOutput(writer, formatter)`. |
| `JsonFormatter` | built in and **the console default** (`System.Text.Json`): one JSON object per line with line, kind, request, value or error with its details; `app.AddJsonOutput(writer)` for another writer. |
| the app's own formatter | `IOutputFormatter` for its own text, injected with `app.AddTextOutput`; the booking app's `BookingTextFormatter`. Attaching any console output replaces the JSON default. |
| `PlainTextFormatter` | built in later (6.5), opt-in: readable text without writing a formatter. |
| the app's own sink | a form, an event (`app.AddEventOutput()`, 6.9), a recording sink for tests. |

Help's value is the command list (`Help(Name)`: one `CommandInfo`); `Exit()` and the end of input
(`CloseAsync()`, called by the host) give an exit outcome. A sink that throws gets an `Unexpected`
outcome for that line instead; the other sinks and the session go on.

**Threading.** Sinks are called on the context `ExecuteAsync` was called from, so a WinForms handler can
touch its controls directly. The session does not use `ConfigureAwait(false)` on the way to the sinks.
Long commands run asynchronously; one command runs at a time per session (a second `ExecuteAsync` while
one is running waits).

The session exists (plan slice H1): `RunAsync` builds it and the prompt loop is the console host on top
of it. Until H3 (`services.AddQuickConsole(...)`, a session from any `IServiceProvider`) it is built only
inside `RunAsync`, and `IAsyncDisposable` waits until the session owns
the service provider. A constructor that rejects a value (F6) gives kind parse error with code
`Validation`: the kind says where the line stopped, the code says why.

`IConsoleShell` is today's single presentation class: the console host passes it each outcome
(`ShowResult`, `ShowError`, `ShowHelp`, `ShowExit`) and it no longer sends requests. H2 deletes it: the
booking shell becomes its `BookingTextFormatter`, and the prompt it showed becomes a console-host option
(`app.Console.Prompt`).

### 6.2 Built-in commands

`Help`, `Help(Name)` and `Exit` are built-in requests, so they are parsed and aliased like the app's own.

### 6.3 Run modes (console host)

| Mode | Invocation | Behaviour |
|---|---|---|
| Interactive | `app` | prompt loop |
| Single command | `app run "Search(H1, 30, SGL)"`, or `app Search H1 30 SGL` | one command, then exit |
| Script | `app script commands.txt` | lines in order, stop at the first failure unless `--continue` |

Exit codes: 0 success, 1 failed result, 2 parse error, 70 unexpected, taken from each `SessionOutcome`.
The same runner serves inspection's one-line runs (6.10).
With `--output json` the console host uses the JSON default even when the app attached its own text
formatter, so any app can be used from scripts.

### 6.4 Cancellation

`ExecuteAsync` takes a `CancellationToken`. The console host cancels it on Ctrl+C and returns to the
prompt; a second Ctrl+C at the prompt exits. Other hosts pass their own token, for example from a Cancel
button.

### 6.5 Plain-text output (opt-in)

JSON is the default; an app that wants readable text without writing a formatter opts in with
`app.AddTextOutput(Console.Out, new PlainTextFormatter())`:

| Result | Text |
|---|---|
| a collection of records | aligned columns, from public properties |
| one object | key/value lines |
| `Unit` | "OK" |
| a scalar or string | itself |
| an `Error` | code, message and per-field details |

An app adjusts single types with `IValueFormatter<T>` registered in DI, or writes its whole formatter.
On an interactive console, success and error lines are coloured (off when output is redirected) and long
commands show a progress indicator. Other hosts show the same outcomes their own way: a grid in a form,
a list view in a terminal window.

### 6.6 Interactive line editing (console host)

When the console is interactive: history with the arrow keys, Tab completion of command names and
aliases, and basic line editing. Off when input is redirected.

### 6.7 Inline handlers

For small tools a command can be a lambda:

```csharp
app.Command("Ping", (int n) => n * 2);
app.Query("Hotels", (IHotelStore store) => store.All());
```

Parameters that are `IParsable<T>` are command arguments; the rest come from DI. Each lambda becomes a
generated request and handler, so the pipeline, help and tests treat it like any other command. A
command that grows moves to a request record and a handler class without changing its name.

### 6.8 Prompting for missing arguments

In interactive mode, `Search()` with required arguments missing asks for each one ("hotelId:",
"days (number):", "roomType [SGL|DBL]:") instead of failing. The session asks through an
`IArgumentPrompter` the host provides: the console host reads the next lines, a desktop host may show a
small dialog, and a host without one gets the usage error. Run and script modes still fail with the
usage line.

### 6.9 Other hosts

* **Embedded** (built in): `app.BuildSessionAsync()` gives the session without any console. The host
  calls `ExecuteAsync` with each line and registers sinks. A WinForms sample (`samples/BookingWinForms`,
  Windows only) shows a text box as input and the output in a second form subscribed to an event sink.
* **Terminal window** (add-on, optional): `QuickConsole.Terminal` runs the session in a full-screen
  terminal UI with an output pane, an input line with history and completion from `Commands`, and a
  status line. Built on a terminal UI library (open question 7).
* **Anything else** (a chat bot, a web page with a command box, a test) uses the same session and sinks.
* **An existing app** (ASP.NET, a worker) questioned from a shell: 6.10.

### 6.10 Inspecting an existing app

An app whose main flow is not QuickConsole (an ASP.NET app, a worker service) can add a few investigation
queries and ask them from a shell. The app's controllers, handlers and mediator are untouched: only the
named assemblies are scanned, with a dispatcher of their own, and only queries run unless the app allows
commands.

```csharp
if (await QuickInspect.TryRunClientAsync(args)) return;              // -r: thin client, nothing built
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddQuickInspection(typeof(PendingOrdersQuery).Assembly);
var app = builder.Build();
...
await app.RunOrInspectAsync(args);                                  // -p: here, then exit; else RunAsync
```

```csharp
public record PendingOrdersQuery(int Days) : IQuery<IReadOnlyList<OrderRow>>;   // takes the app's services
```

| Flag | Runs | Sees | Cost |
|---|---|---|---|
| `-r "PendingOrders(7)"` | a thin client: connects to the running instance over a local pipe, sends the line, prints the reply | everything, memory included (caches, queues, counters) | milliseconds; no host or DI built |
| `-p "PendingOrders(7)"` | the app in a new process: DI and configuration built, host not started (no Kestrel, no hosted services) | database, configuration, files | the app's startup; works when the app is down |
| `-r` or `-p` alone | the interactive prompt against the instance or the new process | as above | |

Output is the JSON default, one object per line; the exit code comes from the outcome (6.3).

**The pipe.** A hosted service in the running app listens on a local named pipe (a Unix domain socket on
Linux) named after the app and its process id. It runs each line through the session (each request in
its own DI scope, as everywhere, 4.2) and sends back the JSON outcome. The client finds the instance by app name, or by `--pid` when
several run; in a container it runs through `docker exec`.

**Safety.** The pipe exists only when `QuickConsole:Inspection:Enabled` is true; it is created
`CurrentUserOnly`, so only the app's own account on that machine can connect; queries only unless the
app sets `AllowCommands`; every line received is logged through `ILogger`. There is no network endpoint:
an HTTP command endpoint would need its own authorization and is not planned.

The pieces live in `QuickConsole.Hosting`, which depends on `Microsoft.Extensions.Hosting` only, so it
works for ASP.NET, worker services and any generic-host app. It needs the session built from any
`IServiceProvider` (`services.AddQuickConsole(...)`, plan slice H3).

---

## 7. Cross-cutting

* **Testing (`QuickConsole.Testing`):** runs lines through the real session with test services and a
  recording sink, and returns the outcomes and the text transcript, which can be compared with a stored
  snapshot file, so a test is about five lines. Handlers and validators stay plain classes for unit tests.
* **Getting started:** `samples/HelloQuickConsole` (about 30 lines) and `dotnet new quickconsole`.
* **Scaffolding:** `dotnet quickconsole add query ListOrders` writes the request, handler and test.
* **Packaging:** NuGet packages per project in 2.2.
* **Later, optional:** analyzers (duplicate names, unbindable parameters) and a source generator for the
  registry and invokers (trimming and AOT).
* **Add-on packages, outside the core:** `QuickConsole.Spectre` (a console sink and formatter on
  Spectre.Console) and `QuickConsole.Terminal` (the terminal window host, 6.9). Storage stays the app's
  business (D11).

---

## 8. Current state

| Segment | Done |
|---|---|
| cqrs | contracts, dispatcher with scope per request, `SendAsync(object)`, `IValidator<T>`, `Result` |
| params | line parser, registry, positional binder, aliases, case-insensitive names, struct requests, "did you mean", constructor rejections as validation, `DateRange`, `RequiredArgument` |
| app | `QuickConsoleApp`, `IConsoleShell`, session API with the console host on top, `Help`, `Exit`, `OnStart`, handler check at startup, blank line keeps the session |
| cross-cutting | tests for each segment |

What is open, and in which order, is in the plan's milestones (plan section 4).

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
| D8 | Who writes output | **Sinks the app attaches, given the typed outcome**; text is made by a formatter: **JSON by default**, or one the app injects | Apps differ in what they show and where: the same commands must work in a console, a script reading JSON and a desktop form, and the handler's C# object should reach each without a text step in between. |
| D9 | Segment boundaries | **Namespaces first, packages when needed alone** | Avoids splitting before the boundaries settle. |
| D10 | Startup arguments and command arguments | **One binder for both** | Same conversion rules and error messages everywhere. |
| D11 | Persistence and saving | **Left to the app** | Stores differ too much; an app-level behaviour covers saving after commands. |
| D12 | Handler failures | **`Result` for expected, exceptions for faults** | One catch in the pipeline; handlers stay free of `try/catch`, and signatures say how they fail. |
| D13 | Front ends | **A host-neutral session**; the console loop is one host | Lets the same app run in a console, a terminal window or a WinForms form; the console-only features (run modes, line editing, Ctrl+C) sit in the console host. |
| D14 | Validation rules | **FluentValidation, built into cqrs**; QuickConsole's own `IValidator<T>` is removed | A rich, well-known rule set (lengths, ranges, regex, conditions, async rules, custom messages) for free; validators stay plain app classes behind one behaviour. Abstractions keeps no dependency, so domain projects do not need it. |
| D15 | Investigating an app that is not built on QuickConsole | **Inspection queries over a local pipe to the running instance (`-r`), or in a new process (`-p`)** | Starting a whole ASP.NET instance to ask one question is slow and cannot see live memory; a local pipe limited to the app's own account needs no network exposure, and `-p` still works when the app is down. |

### Open questions for the owner

1. Named arguments as `key=value` or `--key value`? (Recommendation: `key=value`, because it stays
   inside the `Name(...)` syntax.)
2. ~~Are single-command and script modes wanted in the first release?~~ Decided 2026-12-13: yes; inspection
   (6.10) shares their runner, so they come in plan milestone M4.
3. Plain-text output (6.5): own formatting, or a thin adapter over Spectre.Console? (Plan: own
   `PlainTextFormatter` in the core, Spectre as an optional add-on.)
4. Own line editing (history, completion), or leave it to the terminal?
5. Inline handlers (6.7): wanted, or does one way (records and handler classes) keep things simpler?
6. Add-on packages: in this repository, or separate ones?
7. Terminal window host: on an existing terminal UI library (Terminal.Gui), or a small own one?
   (Recommendation: Terminal.Gui in an add-on package, so the core keeps no third-party dependency.)
8. Output delivery for embedded hosts: `IOutputSink` plus an event sink (planned), or also
   `IObservable<SessionOutcome>`? (Recommendation: sinks and the event sink; an observable adapter is a few
   lines in the app.)
9. One-line runs: console apps use `run "line"` and `script file`, inspection uses `-p` and `-r`. One
   vocabulary for both, or keep them apart? (Recommendation: keep them apart over one shared runner;
   `-p` and `-r` only mean something when there may be a running instance to tell apart.)
