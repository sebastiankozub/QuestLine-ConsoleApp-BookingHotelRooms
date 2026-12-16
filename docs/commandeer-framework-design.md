# Commandeer: target design

Commandeer gives **text and attach access to your CQRS handlers**: typed commands in, typed results out,
from a prompt, a script, a text box, or a terminal attached to a running app. It is made of three segments
that work together: **cqrs**, **params** and **app**.

### Positioning: where the value is

**The CQRS core makes things easier; the value is in the layers above it.** The core (`Commandeer.Cqrs.Abstractions`,
`Commandeer.Cqrs`) is what the layers rely on, and it is not where Commandeer competes. It gives every
operation one shape: a typed request record, one dispatcher for every handler, failures as `Result` values
with stable codes, validators before the handler, a DI scope per request, and events after a command. It
stays small and standard, and has no licence risk (D1, D18).

The layers above turn that shape into things no mediator offers. Each is usable on its own, without the
layers above it:

| Layer (packages) | What it gives | For whom |
|---|---|---|
| Structured console tools (`Commandeer.App`, `Commandeer.Console`) | a console app or internal tool with typed startup arguments and typed commands, validation, help and tests, as quickly as a script | developers writing admin consoles, data fixers, internal tools |
| Automation and CI (`Commandeer.Cmd`) | `-p "line"` and `-p --script` run the app's own handlers with exit codes and JSON output, without its UI or web server | CI pipelines, deploy checks, scheduled jobs, seeding and reports that use the app's real code |
| Inspecting and operating live apps (`Commandeer.Cmd`, `Commandeer.Asp`) | `-r` runs a line inside a running console, desktop, worker or ASP.NET app and sees its memory; `-r --watch` shows its events as they happen | developers, support and operations |

Possibly later: AI agents that discover the typed commands and call them through `-p` or `-r`.

**The layers share a few components instead of each doing it its own way:**

* **Text into handlers:** one parser for lines, one binder for values (startup arguments and command
  arguments, D10), one session that sends through the dispatcher. A line behaves the same at the prompt,
  in a text box, in a `-p` script and over `-r`.
* **Outputs:** every outcome reaches every attached sink as the typed C# object (6.1): the console's JSON,
  the app's own formatter, a form or chart, a log, the `-r` client, a watcher (R7).

An app that already uses another mediator may later reach the layers through an adapter; that is not
planned until someone needs it.

The three demo apps show one layer each, as they will look when the MVP is done:
[commandeer-mvp-samples.md](commandeer-mvp-samples.md). Two more samples are outside the MVP: Hello Commandeer,
the smallest app to start from, and Hotel California, a playful test app for long-running hosts (plan 3.5).

### Direction

0. **The value is in the layers above the CQRS core** (Positioning, above). Commandeer does not compete
   as one more mediator. Its own CQRS core is the default and usable on its own, but stays **small and
   close to standard CQRS**: separate command and query dispatch, pipeline behaviours and in-process
   events, and nothing beyond (D1, D18).
1. **A framework, not an app.** Commandeer knows nothing about any business. The hotel-booking app in
   `samples/BookingApp` is only a sample that shows the framework in use.
2. **Text commands into handlers, wherever the app runs.** A console app is built on it directly. Any
   other app (a desktop app, a service, a web app) hosts the same session inside itself, and can be driven
   from a terminal in another window: `-r` runs a line in the running instance, `-p` runs it in a new
   process (6.10).
3. **ASP.NET is a first-class host.** An ASP.NET app adds Commandeer next to its own pipeline and is
   questioned from a shell without starting a second web server (6.11, [commandeer-aspnet.md](commandeer-aspnet.md)).
4. **Output is the handler's C# object until a formatter turns it into text.** JSON is the built-in
   standard and the default; an app injects its own formatters (the booking sample's text is one), and
   several outputs can run at once (6.1).

The plan to get there is in [commandeer-implementation-plan.md](commandeer-implementation-plan.md).
The current state and usage are in [../Commandeer.Console/README.md](../Commandeer.Console/README.md). The cqrs
segment, what it has and what it still needs, is covered in [commandeer-cqrs.md](commandeer-cqrs.md).

## 1. Goal

**Make putting real structure (commands, queries, validation, services, tests) behind text commands as
quick as writing a script, in a console app of its own or inside any other app.**

A developer who has a use case writes:

1. a `record` describing the input,
2. a handler class containing only the logic,
3. a formatter, only if it wants its own text instead of the JSON default.

Commandeer does the rest: reading startup arguments and command lines, converting text into typed
requests, finding the handler, validation, error reporting as values, `Help` and `Exit`, reaching a
running app from another window, and handing every outcome to the output sinks as the typed C# result. Where output goes (console, a file, a
form) and in what format (JSON by default, or text from a formatter the app injects) is the app's
choice, and it may attach several.

### Principles

| Principle | What it means in practice |
|---|---|
| **Convention over registration** | Requests and handlers are found by scanning; names and usage come from the types. |
| **One concept, one place** | Parsing, validation, logic and display are separate and each lives in exactly one place. |
| **Failures are values** | Expected failures are returned as `Result`; only bugs throw. |
| **Output is data, the sinks show it** | The flow ends in the handler's C# object. Sinks receive it; a text sink turns it into text with a formatter (JSON built in and the default, or the app's own), a form binds it to a grid. Commandeer never writes to a console unless the console host's default JSON output does. |
| **Any host** | The session takes a line and returns an outcome. The console loop is one host; a WinForms form, an ASP.NET app or a worker is another, and any of them can be reached from a second terminal (`-r`). |
| **Samples are not the framework** | Nothing in the framework knows a sample's types; examples in these docs use a neutral orders app. |
| **Persistence is the app's business** | Commandeer never references a database, ORM or file layout. |
| **Segments, not a monolith** | Each segment has one job and can be used without the others below it. |
| **Small surface** | Few public types, each with one job. No dependency on third-party mediator libraries. |
| **Proven libraries where they fit** | Rules use FluentValidation (`RuleFor(x => x.CustomerId).NotEmpty().Length(2, 10)`) instead of a home-grown rule set. |

### Non-goals

* Not a general mediator library: no request/response streaming, no out-of-process messaging, no
  plugin model for dispatch. The CQRS core stays small (Direction 0); behaviours and events are its limit.
* Not a general command-line parser for one-shot tools with many flags (use `System.CommandLine`
  for that). Commandeer is built for interactive and scripted *sessions* of typed commands.
* Not event sourcing, not a distributed system, no message broker. Commands run in the process that owns
  the services; the attach pipe (6.10) only carries lines to that process and outcomes back.
* Not a UI framework: no widgets, layouts or themes. Front ends other than the console are thin adapters
  over the session, shipped as samples or add-on packages.
* Not a web API framework: an ASP.NET app keeps its own endpoints; Commandeer adds a local operations
  console to it (6.10, 6.13), not HTTP endpoints for its handlers.
* No hosting framework, plugins or background jobs of its own.

---

## 2. The three segments

| Segment | Job | Used alone for |
|---|---|---|
| **cqrs** | requests, handlers, dispatcher, pipeline, `Result`, events | the same handlers behind an API, a worker or tests |
| **params** | text into typed values: command lines (`ListOrders(C42, 30)`) and startup arguments (`--orders file`) | any tool that needs typed input from text |
| **app** | builder, session (`Help`/`Exit`, line → request → result → outcome), sinks and formatters, hosts (console loop, `-p`/`-r` runs, attach pipe, embedding) | – (it puts the other two together) |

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
  formatters show parse errors and handler errors the same way, and `-p`/`-r` runs map codes to exit codes.
* **params and cqrs never reference each other.** Both depend only on the contracts; as packages, App
  (binder, startup arguments) and Cqrs meet only in Console (2.2).

### 2.2 Packages

The framework ships as packages layered in the order a user adopts them: read startup arguments, add text
commands, reach the app from a terminal, then reach an ASP.NET app. Each package depends only on packages
below it. The name Commandeer and its `Commandeer.*` prefix were decided on 2026-12-14 (question 10).

| # | Package | Role | Contains | Depends on |
|---|---|---|---|---|
| 0 | `Commandeer.Cqrs.Abstractions` | contracts | requests, handler contracts, `ICommandDispatcher`, `IQueryDispatcher`, `IDispatcher`, `Result`, `Error`, `Unit`, `DateRange` | nothing |
| 0 | `Commandeer.Cqrs` | cqrs core | dispatcher, handler scanning, behaviours, events | Cqrs.Abstractions, DI abstractions, FluentValidation |
| 1 | `Commandeer.App` | startup | the shared binder (`ValueBinder`, text → typed value, D10), startup-argument records, configuration and options, startup validation, logging setup, the base builder `AppBuilder` (`Services`, `Configuration`, `OnStart`, `BuildAsync`; D50) | Cqrs.Abstractions, Configuration, Options, DI and Logging packages, FluentValidation |
| 2 | `Commandeer.Console` | text commands | command lines, registry, session, `Help`/`Exit`, sinks and formatters (JSON default), the console host, the console app builder, embedding (`AddCommandeer`) | App, Cqrs |
| 3 | `Commandeer.Cmd` | from another window | the `-p` runner and scripts with exit codes, the attach pipe server with mapping, caller identity and audit (6.13), the `-r` client | Console |
| 4 | `Commandeer.Asp` | generic-host apps | `-p` without starting the host, the attach pipe as a hosted service (6.11), ASP.NET authorization policies and tokens for attach (6.13); any generic-host app, ASP.NET and workers alike | Cmd, Microsoft.Extensions.Hosting, Microsoft.AspNetCore.Authorization, Microsoft.IdentityModel |
| – | `Commandeer.Testing` | test helpers | the session with a recording sink, snapshot transcripts | Console |
| – | add-ons (`Commandeer.Console.Terminal`, `Commandeer.Console.Spectre`) | optional | terminal window host, Spectre output | Console |

```mermaid
graph BT
  CA[Cqrs.Abstractions]
  CQ[Cqrs] --> CA
  APP[App] --> CA
  CON[Console] --> APP
  CON --> CQ
  CMD[Cmd] --> CON
  ASP[Asp] --> CMD
  TST[Testing] --> CON
```

Rules:

* **App and Cqrs never reference each other.** Reading startup arguments needs no handlers, and handlers
  need no text. Console is the only place they meet. The params segment is split between packages: the
  binder and startup arguments go into App, command lines into Console.
* **Domain and service projects reference only Cqrs.Abstractions.** A non-text app (an API, a worker) adds
  Cqrs; a console app adds Console; an app reachable from a terminal adds Cmd; a generic-host app adds Asp.
* **One version for all packages**, released together, so the dependency graph never mixes versions.
* A test checks the graph: each assembly references only the assemblies below it
  (`Commandeer.Architecture.Tests`, plan N1). A new package adds its row to that test's table.

---

## 3. What an application looks like

### 3.1 Startup

The examples use a small orders app. The booking sample does the same things with its own types.

```csharp
public record OrdersArgs(string Orders);                        // --orders <file>

var app = CommandeerApp.CreateBuilder(args);
var files = app.Arguments<OrdersArgs>();                        // params; fails with usage when missing

app.Services.AddSingleton<IOrderStore>(_ => new OrderStore(files.Orders));
app.OnStart(services => services.GetRequiredService<IOrderStore>().LoadAsync());

await app.RunAsync();       // console host: the prompt, or -p "line" / -r "line" (6.3, 6.10)
```

Another app hosts the session itself instead of running the console host (6.1, 6.9):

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
[Description("A customer's orders in a period")]
public record ListOrdersQuery(
    [Description("Customer id")] string CustomerId,
    [Description("yyyyMMdd or yyyyMMdd-yyyyMMdd")] DateRange Period) : IQuery<OrderList>;

public class ListOrdersHandler(IOrderStore orders) : IQueryHandler<ListOrdersQuery, OrderList>
{
    public Task<Result<OrderList>> HandleAsync(ListOrdersQuery q, CancellationToken ct)
        => orders.ListAsync(q.CustomerId, q.Period, ct);
}

public record CancelOrderCommand(int OrderId) : ICommand;       // success or failure, no value

public class ListOrdersQueryValidator : AbstractValidator<ListOrdersQuery>    // FluentValidation
{
    public ListOrdersQueryValidator()
    {
        RuleFor(q => q.CustomerId).NotEmpty().Length(2, 10);
        RuleFor(q => q.Period.To).LessThan(q => q.Period.From.AddDays(366)).WithMessage("period: at most a year");
    }
}
```

Validators are found by scanning, like handlers, and may take services from DI (for example to check
that a customer exists). Every failure comes back in one `Validation` error. Validators are the only place for a request's rules
(D23): a request's constructor keeps none.

### 3.3 The app's presentation

Small apps write no presentation code: the console host writes each outcome as JSON, the built-in
standard (plan slice H2b). The result stays a C# object until a sink takes it, so an app chooses where it goes and in
which format, and may attach several sinks:

```csharp
app.AddTextOutput(Console.Out, new OrdersTextFormatter());      // the app's own text on the console
app.AddJsonOutput(File.CreateText("session.jsonl"));            // and built-in JSON to a file
```

A formatter turns an outcome into text and knows nothing about where the text goes:

```csharp
public sealed class OrdersTextFormatter : IOutputFormatter
{
    public string Format(SessionOutcome outcome) => outcome switch
    {
        { Result.IsFailure: true } => $"{outcome.Line}: {outcome.Result.Error}",     // first: a failed exit too
        { Kind: OutcomeKind.Help } => string.Join(Environment.NewLine,
            ((IReadOnlyList<CommandInfo>)outcome.Result.Value).Select(c => c.Usage)),
        { Kind: OutcomeKind.Exit } => "Bye",
        { Result.Value: OrderList list } => string.Join(Environment.NewLine, list.Orders),
        { Result.Value: Unit } => "OK",
        _ => outcome.Result.Value.ToString() ?? "",
    };
}
```

The booking sample's `BookingTextFormatter` is a fuller example. A host that is not text (a form, a
test) attaches its own `IOutputSink` and uses the objects directly.

### 3.4 A test

```csharp
var run = await CommandeerTest.RunAsync(["Save()"], services => services.AddSingleton(fakeStore));

Assert.That(run.Outcomes.Single().Result.IsSuccess);     // run.Transcript holds the text
```

---

## 4. Segment: cqrs

Gap analysis, and the booking sample's path to full CQRS as an example: [commandeer-cqrs.md](commandeer-cqrs.md).

### 4.1 Contracts (`Commandeer.Cqrs.Abstractions`)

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

// what application code depends on: the command/query split shows in its constructor
public interface ICommandDispatcher
{
    Task<Result<Unit>> SendAsync(ICommand command, CancellationToken ct = default);
    Task<Result<TResponse>> SendAsync<TResponse>(ICommand<TResponse> command, CancellationToken ct = default);
}

public interface IQueryDispatcher
{
    Task<Result<TResponse>> QueryAsync<TResponse>(IQuery<TResponse> query, CancellationToken ct = default);
}

// for generic callers that treat every request alike, such as the text layer
public interface IDispatcher
{
    Task<Result<TResponse>> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken ct = default);
    Task<Result<object>> SendAsync(object request, CancellationToken ct = default);   // type known at run time
}
```

All three are one instance with one pipeline, registered by `AddCommandeerCqrs`.

`Error` codes: `Parse`, `Validation`, `NotFound`, `Conflict`, `Forbidden`, `Cancelled` and `Unexpected`. An
`Error` also carries optional **details**, a list of `ErrorDetail(Field, Message)` (an empty field is the
whole request), so a validation error lists each failing field and a form host can show each message next
to its field. `Message` stays a readable summary; `ToString` gives `[Code] Message` and then one indented
line per detail. Errors compare by value, details included in order, and so do `Result` and `Result<T>`
(with their value, by its own `Equals`), which makes `SessionOutcome` records comparable too.

**Errors versus exceptions.** Handlers return expected failures as a failed `Result` and let faults
throw. `ExceptionBehavior` is the single place that turns an exception into `Error.Unexpected`, so
handlers have no `try/catch` unless they translate one specific exception into a meaningful error. See
[commandeer-cqrs.md § 2.3](commandeer-cqrs.md#23-outcomes-as-values).

### 4.2 Dispatcher and pipeline (`Commandeer.Cqrs`)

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

  Since C2 the dispatcher composes the registered behaviours around the handler (an app registers each one
  with `AddCommandeerBehavior`; none is scanned), and the built-ins came in C3–C6. `ExceptionBehavior`
  exists since C3 at -400, registered once by `AddCommandeerCqrs`; the dispatcher has no `try/catch` left.
  `ValidationBehavior` exists since C4 at -200, inside `ExceptionBehavior`: Commandeer's own `IValidator<T>` and
  the dispatcher's validator loop are gone, and a validator that throws is `Unexpected`. `LoggingBehavior` exists
  since C5 at -300, between them: one line per request through the app's `ILoggerFactory`, "BookRoom ended with
  NotFound in 3 ms.", with `RequestName`, `Outcome` and `DurationMs` in the line and its scope and never a field of
  the request; it sees a fault as an exception, logs it as `Unexpected` without the exception and rethrows it.
  `EventBehavior` exists since C6 at -100, inside validation and outside every app behaviour: a command's events
  are published only when the result leaving the app's behaviours is a success.

### 4.3 Events, and what is left to the app

* **Events:** `IEvent`, `IEventHandler<TEvent>` and `IEventCollector` (`events.Raise(new RoomBooked(...))`),
  published in process, in order, after the command succeeds. A failing event handler is reported but
  does not undo the command. Since C6: the collector is scoped per request; events go to handlers of their exact
  type in registration order, in the command's scope, with `CancellationToken.None`; "reported" is one Error
  entry per failing handler call under `Commandeer.Cqrs.EventBehavior`, and the other handlers still run; a
  query's events are never published, and raising from an event handler is refused.
* **Persistence is the app's business.** The framework has no unit of work, repositories or storage
  format. Handlers depend on ports the app defines; when to save is the app's choice, for example in its
  own behaviour.
* **Read side:** query handlers depend on read ports the app defines, which it may keep current with
  event handlers (projections). See the booking sample in [commandeer-cqrs.md](commandeer-cqrs.md).

---

### 4.4 Chaining requests in code

There are two ways to chain, and the core stays small with both (D20):

* **Compose at the call site (first choice).** Whoever starts the work (an endpoint, a service, a form)
  sends each step and chains the results. The first failure stops the chain:

  ```csharp
  Result<BookingDetails> details = await commands.SendAsync(new BookRoomCommand(hotel, stay, type))
      .BindAsync(id => queries.QueryAsync(new BookingQuery(id)));
  ```

* **Nested dispatch (when a handler really needs another request).** A handler can depend on
  `ICommandDispatcher` or `IQueryDispatcher`. A request sent from inside a handler runs in **the caller's
  DI scope**, so both see the same scoped services (a `DbContext`, a unit of work the app keeps). Behaviours
  and validators run for it as for any request. A nested command's events are published together with the
  outer command's, only after the outer one succeeds. A depth limit turns runaway recursion into an
  `Unexpected` failure.

Shared logic belongs in domain services that both handlers use, and reactions ("after X, do Y") belong
in event handlers (4.3). A chain of handlers calling handlers is the last resort, not the pattern.

Since C8: `BindAsync`, `MapAsync` and `Ensure` are extension methods on `Task<Result<T>>` (`ResultTaskExtensions`
in Cqrs.Abstractions). The dispatcher tracks the running request in an `AsyncLocal` frame: a request sent while its
caller's request runs, through the same container's dispatcher, is nested and shares the scope; any other send is
top-level. The depth limit is `CqrsOptions.MaxNestingDepth` (default 16, set with `AddCommandeerCqrs(o => ...,
assemblies)`), and past it the request is refused with `Unexpected` "X is nested more than 16 requests deep (A → …
→ X).". A nested command that fails drops its own events even when the outer handler goes on, and a command sent
from an event handler publishes its own events once it succeeds (D43).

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
  * named arguments: `ListOrders(customerId=C42, period=20240901-20240930)`, which also skip optional ones;
  * rest parameters (`params string[] Tags`);
  * `ICommandArgumentConverter<T>` for types that are not `IParsable<T>`;
  * `[Description]` or XML doc comments on the record and its parameters, exposed through `CommandInfo`
    for help, completion and prompting.
* **Errors** name the parameter, the text and the usage line:
  `'abc' is not a valid whole number for 'orderId'. Usage: CancelOrder(orderId)`.
  An unknown name suggests the closest command (`Did you mean ListOrders?`). An `ArgumentException` from the
  request's constructor is a `Validation` error, not `Unexpected`; once errors have details, its
  parameter name becomes the detail's field.

### 5.2 Startup arguments

The same binder binds `--name value` pairs to a record: `app.Arguments<OrdersArgs>()`. Parameter names
match case-insensitively; defaults make an argument optional; a missing or invalid one fails before
startup with a usage line built from the record (`--orders <file>`).
`RequiredArgument(name)` stays as a shortcut for a single value.

Rules beyond types use the same validators as commands: an `AbstractValidator<OrdersArgs>` (or one for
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

`CommandeerApp` reads startup arguments, collects services, aliases, sinks and startup work,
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
| console | `TextReader` prompt loop; `-p` one-line runs and scripts; Ctrl+C | the sinks the app attached; JSON to the console when none | built in: `app.RunAsync()` |
| embedded | the app calls `ExecuteAsync`, for example on a text box's Enter key | sinks the app attaches, for example `app.AddEventOutput()` raising `Written` for another form to subscribe to | built in: `app.BuildSessionAsync()`, no UI code |
| terminal window | input line with history in a full-screen terminal UI | output pane | add-on package (6.9) |
| attach pipe | lines from an `-r` client in another window, into any of the hosts above | JSON back over the pipe | built in (6.10); as a hosted service in the Asp package (6.11, 2.2) |

**Output** (plan slices H2a and H2b) keeps the result a C# object to the end:

```csharp
public interface IOutputSink   { ValueTask WriteAsync(SessionOutcome outcome, CancellationToken ct); }
public interface IOutputFormatter { string Format(SessionOutcome outcome); }   // for text sinks only
```

| Piece | Job |
|---|---|
| `IOutputSink` | where an outcome goes. The app attaches any number: `app.AddOutput(sink)`; each gets every outcome, in the order attached. |
| `TextSink(writer, formatter)` | writes the formatter's text to a `TextWriter`: `app.AddTextOutput(writer, formatter)`. |
| `JsonFormatter` | built in and **the console default** (`System.Text.Json`): one JSON object per line with line, kind, request, value or error with its details; `app.AddJsonOutput(writer)` for another writer. |
| the app's own formatter | `IOutputFormatter` for its own text, injected with `app.AddTextOutput`; the booking sample's `BookingTextFormatter`. Attaching any console output replaces the JSON default. |
| `PlainTextFormatter` | built in later (6.5), opt-in: readable text without writing a formatter. |
| the app's own sink | a form, an event (`app.AddEventOutput()`, 6.9), a recording sink for tests. |

Help's value is the command list (`Help(Name)`: one `CommandInfo`); `Exit()` and the end of input
(`CloseAsync()`, called by the host) give an exit outcome. A sink that throws gets an `Unexpected`
outcome for that line instead, without the request (D24); the other sinks and the session go on.

**Threading.** Sinks are called on the context `ExecuteAsync` was called from, so a WinForms handler can
touch its controls directly. The session does not use `ConfigureAwait(false)` on the way to the sinks.
Long commands run asynchronously; one command runs at a time per session (a second `ExecuteAsync` while
one is running waits).

The session exists (plan slice H1): `RunAsync` builds it and the prompt loop is the console host on top
of it. A constructor that rejects a value (F6) gives kind parse error with code
`Validation`: the kind says where the line stopped, the code says why.

Embedding exists (plan slice H3): `services.AddCommandeer(assemblies)` registers the commands, the CQRS
pipeline and an `ICommandSessionFactory` in any container and checks that every command has a handler, so
a handler registered by hand comes before it. `CommandeerApp` uses the same registration for `RunAsync`
and `app.BuildSessionAsync()`. `CreateSession(outputs)` takes the session's sinks as arguments; a generic host
(R4, 6.11) takes its `-p` and attach sinks from the container (`IOutputSink` services), and
`AddCommandeer(aliases, assemblies)` gives a container the aliases `app.Aliases` gives a console app. A session gate (`SemaphoreSlim`) runs one line at a
time, `ExecuteAsync`, `CloseAsync` and disposing included; a line that waited finds the session closed if
the line before it was `Exit()`. `ICommandSession` is `IAsyncDisposable`: disposing closes the session without
an exit outcome (a closing form gets no late call) and disposes the service provider only when the session
owns it, as one from `BuildSessionAsync` does.

The outputs exist (plan slice H2a): `IConsoleShell` is gone, the booking sample's shell is its
`BookingTextFormatter`, and the prompt it showed is a console-host option (`app.Console.Prompt`, written to
`app.Console.Output`). The session passes each outcome to the sinks itself; the console host only writes
the prompt, reads lines and calls `CloseAsync()` at the end of input, and no longer catches: whatever the
session throws is a framework fault and ends `RunAsync`.

The JSON standard exists (plan slice H2b). With no output attached, the console host writes it to
`app.Console.Output`, the prompt's writer; `app.AddJsonOutput(writer)` attaches it anywhere. One object per
line, camelCase, in this order:

```json
{"line":"Find(Z)","kind":"result","request":{"name":"Z"},"error":{"code":"NotFound","message":"No item Z.","details":[]}}
{"line":"","kind":"exit","request":null,"value":null}
```

`kind` is `result`, `help`, `exit` or `parseError`; a success has `value` (`Unit` is null), a failure
`error` with `details` always present; enums are names and `DateOnly` is ISO. A value the serializer can't
write makes the JSON sink throw, so it gets that line as `Unexpected` (the rule above). The serializer's
settings are fixed for now.

### 6.2 Built-in commands

`Help`, `Help(Name)` and `Exit` are built-in requests, so they are parsed and aliased like the app's own.

### 6.3 Runs from the command line

One vocabulary for every app, console or not:

| Invocation | Runs | Behaviour |
|---|---|---|
| `app` | this process | the interactive prompt (console apps) or the app's normal start (other apps) |
| `app -p "ListOrders(C42, 30)"` | a new process | the line, then exit; `-p` may repeat, lines run in order |
| `app -p --script commands.txt` | a new process | lines in order, stop at the first failure unless `--continue` |
| `app -r "ListOrders(C42, 30)"` | the running instance, over the attach pipe (6.10) | the line, then exit; `-r` may repeat; `--script` works too |
| `app -r` | the running instance | an interactive prompt in this window, driving the running app |

Long forms are `--process` and `--running`. Exit codes: 0 success, 1 failed result, 2 parse error, 70
unexpected, taken from each `SessionOutcome`, 64 when Commandeer's own switches are misused (D27), and 130 for a
run stopped with Ctrl+C (D37);
one runner serves `-p` and `-r`. Output is the app's attached outputs for `-p`; with `--output json`, or
for `-r`, it is the JSON standard, so any app can be used from scripts (D29). An app turns both on with
two lines, `CommandeerAttach.TryRunClientAsync(args)` first and `app.RunOrProcessAsync(...)` last (D26).

### 6.4 Cancellation

`ExecuteAsync` takes a `CancellationToken`. The console host cancels it on Ctrl+C and returns to the
prompt; a second Ctrl+C at the prompt exits. Other hosts pass their own token, for example from a Cancel
button.

Built in A2 (D37): Ctrl+C reaches the hosts through an internal seam, `IInterruptSource`, whose default registers
SIGINT with `PosixSignalRegistration` only while a host listens. The console host gives each typed line its own
token: the first press cancels it (later presses wait for it to end), and at an idle prompt the first press writes
"Press Ctrl+C again to exit." and a second within 2 s (timed with `TimeProvider`) closes the session. A `-p` run
(console or generic host) stops at the press, even with `--continue`, closes the session and exits 130; the `-r`
client stops waiting and exits 130 while its line runs on. The session words the caller's cancellation with the
command's name ("BookRoom was cancelled."); a handler's own `Cancelled` failure keeps its message.

F29: a press that arrives as the line is read (after `ReadLine` gave it, before it becomes the typed line) cancels
that line before its turn, so it neither runs nor reaches a sink; the reads share one wait on the idle presses. A
dispatcher that lets the caller's `OperationCanceledException` through while the line runs (one without the exception
behaviour) still gives the `Cancelled` outcome, so the prompt, `-p` and embedded sessions all show it.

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
app.Query("Customers", (ICustomerStore store) => store.All());
```

Parameters that are `IParsable<T>` are command arguments; the rest come from DI. Each lambda becomes a
generated request and handler, so the pipeline, help and tests treat it like any other command. A
command that grows moves to a request record and a handler class without changing its name.

### 6.8 Prompting for missing arguments

In interactive mode, `ListOrders()` with required arguments missing asks for each one ("customerId:",
"period (yyyyMMdd-yyyyMMdd):") instead of failing. The session asks through an
`IArgumentPrompter` the host provides: the console host reads the next lines, a desktop host may show a
small dialog, and a host without one gets the usage error. `-p`, `-r` and scripts still fail with the
usage line.

### 6.9 Other hosts

* **Embedded** (built in, H3): `app.BuildSessionAsync()` gives the session without any console and without
  the JSON default; `services.AddCommandeer(...)` and `ICommandSessionFactory` do the same from any
  container. The host calls `ExecuteAsync` with each line and attaches sinks, typically
  `app.AddEventOutput()` (an `EventSink` raising `Written`). The weather desktop sample
  (`samples/Weather/WeatherDesktop`, Windows only, D2) takes a query from a text box and draws the typed
  result as a chart (ScottPlot.WinForms, in the sample only) in another control subscribed to an event
  sink; since D4 a terminal drives the open window with `-r` (`MapAttachAll()`, `TryRunClientAsync` first in
  `Main`).
* **Terminal window** (add-on, optional): `Commandeer.Console.Terminal` runs the session in a full-screen
  terminal UI with an output pane, an input line with history and completion from `Commands`, and a
  status line. Built on a terminal UI library (open question 7).
* **Anything else** (a chat bot, a web page with a command box, a test) uses the same session and sinks.
* **Any of them from another window:** `-r` attaches to the running instance (6.10).
* **ASP.NET and other generic-host apps:** 6.11.

### 6.10 Attaching from another window

Any host can expose its session on a local pipe, so a terminal in another window drives the running app:
a console app with its own prompt open, a WinForms app, a worker or an ASP.NET app.

```powershell
orders -r "ListOrders(C42, 30)"         # runs in the running instance, prints JSON, exits with its code
orders -r                               # an interactive prompt here, driving the running app
orders -p "ListOrders(C42, 30)"         # the same line in a new process instead
```

| | `-r`: the running instance | `-p`: a new process |
|---|---|---|
| sees | everything, memory included (caches, queues, counters, what the form shows) | what the app loads at start: database, configuration, files |
| costs | milliseconds; the client builds nothing | the app's startup (for a host app: services built, host not started) |
| needs | the app running with attach enabled | nothing; works when the app is down |

**The pipe.** A local named pipe (a Unix domain socket on Linux) named after the app and its process
id. Each line runs through the session like a typed one (each request in its own DI scope, 4.2); the
outcome goes back as one JSON line, and the app's own sinks see it too, so a form shows what a remote
line did. The client finds the instance by app name, or by `--pid` when several run; it checks the
arguments before anything is built, so `-r` never starts a second copy of the app. In a container it runs
through `docker exec`.

**Safety.** Attach is off unless the app's code turns it on (`app.EnableAttach()`), and nothing is
reachable until the app maps it (`app.MapAttach<T>()`, each with its own authorization). The pipe admits
the app's own account, plus an operators group when the app names one; every caller is identified, and
every attempt, refused ones included, is audited through `ILogger`. There is no network endpoint.
`Commandeer:Attach:Enabled` can switch attach off, never widen what is reachable. The full model is in
6.13.
Configuration sections are named after the product (`Commandeer:...`), as users type them in
`appsettings.json`.

**Watching events.** `orders -r --watch [EventType ...]` keeps the pipe open and prints each domain event
the running app publishes (4.3) as a JSON line while it happens, for example the `OrderPlaced` events of a
live web app. The core publishes events as usual; watching is one more subscriber, after publication.
Because events can carry data that the app's queries would not show, each event type is mapped for
watching separately (`app.MapWatch<TEvent>()`, with its own authorization, 6.13), and every watch is
logged. A slow watcher drops
events with a notice; it never slows the app (plan R7).

### 6.11 ASP.NET and other generic-host apps

An ASP.NET app keeps its own endpoints, handlers and mediator. It adds a few Commandeer requests (often
queries that investigate the app) and is reached with `-r` and `-p` like any other host:

```csharp
if (await CommandeerAttach.TryRunClientAsync(args)) return;              // -r: thin client, nothing built
var builder = WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args));
builder.Services.AddCommandeer(typeof(PendingOrdersQuery).Assembly)   // only these assemblies
                .AddAttach();                                         // the pipe as a hosted service
var app = builder.Build();
app.MapAttach<PendingOrdersQuery>().RequireAuthorization("Support");   // 6.13: mapped, like an endpoint
...
await app.RunOrProcessAsync(args);                                  // -p: run here, then exit; else RunAsync
```

The pieces live in the Asp package (2.2), which adds only `Microsoft.Extensions.Hosting`, so the same
works for worker services and any generic-host app (built in R4). `RunOrProcessAsync(args)` on the host parses
Commandeer's switches as a console app does: with `-p` it runs the lines in a session over the host's container (its
`IOutputSink` services as outputs, or the JSON default) without starting the host, so no hosted service, Kestrel or
`ApplicationStarted`; it returns the exit code and sets `Environment.ExitCode` (D35). Without `-p` it runs the host.
`AddAttach()` registers the pipe as a hosted service that checks the mapping when it starts, opens the pipe only on
`ApplicationStarted` and stops it with the host (F18); its lines run on the pool in a session of their own as
`RunMode.Embedded`. A pipe that cannot open is logged in `Commandeer.Attach` and stops the host, and
`RunOrProcessAsync` then throws its `IOException`; a running line that outlives the shutdown timeout is logged as a
warning and the stop returns (F19). A mapped type that is not a command throws in `RunOrProcessAsync` before either
branch and in the hosted service's start. `RunMode` is not registered in a host's container. The options considered,
the open points and the spike R0's answers to them (argument parsing, IIS and containers, shutdown, startup order) and
the recommendation are in [commandeer-aspnet.md](commandeer-aspnet.md).

### 6.12 Session variables

On the command line, values pass between lines through session variables. This works at the prompt, in
`-p` scripts and over `-r` (plan slice A11):

```
$b = Book(H1, 20270115-20270117, SGL)        # keeps the value: the booking id
Bookings(H1)
Cancel($b)                                    # the value, as text, bound like any typed argument
Forecast(Oslo, 3)
Plot($_.Hours)                                # $_ is the previous line's value; .Property reads into it
```

* A value is passed by turning it back into text and binding it the normal way, so parameter types,
  validation and error messages are unchanged.
* Assigning a failed result is a failure: a script stops there unless it runs with `--continue`.
* Variables belong to one session. Each `-r` client has its own, so two terminals never see each
  other's. `Vars()` lists them; JSON output carries the variable a line assigned.
* There are no pipes, loops or conditions: the shell around `-p` and `-r` already has them. With
  `--output json` a shell can also chain across processes:
  `$id = (app -p "Book(...)" --output json | ConvertFrom-Json).value`.

### 6.13 Who may attach: authentication and authorization

Attach is secured like a REST API in ASP.NET: requests are mapped, each with its own authorization, and
anything not mapped does not exist. It is a smaller surface than a REST API, because the pipe is local
only. The story for a security review: **attach is an API like your REST API, secured the same way, but
reachable only from the same machine or container.**

**Scope.** This is about `-r` and `--watch`, where lines from outside run inside a live app. The prompt,
an embedded session and `-p` (also in CI) start or are the user's own process and grant nothing a shell
on that machine does not already have; who may run them is decided by the machine or the pipeline (its
editors and secrets), not by the framework.

**Mapping, like minimal APIs.**

```csharp
app.EnableAttach();                                      // the pipe; nothing is reachable yet
app.MapAttach<OrdersQuery>();                            // reachable by any identified caller
app.MapAttach<ClearCache>().RequireAuthorization("Ops"); // an ASP.NET authorization policy (Asp)
app.MapAttach<Reindex>().Require(c => c.IsInRole("ops"));// a plain check, for apps without ASP.NET (Cmd)
app.MapWatch<OrderPlaced>().RequireAuthorization("Ops"); // watching an event type is mapped the same way
```

`MapAttachQueries()` and `MapAttachAll()` map every query or every request in one line (with the same
`Require...` calls), for local tools where that is the point; they are explicit, never the default. In a
generic-host app `MapAttach` is an extension on `IHost`, so it reads the same on a `WebApplication`.

**Who is calling.** Every caller becomes a `ClaimsPrincipal`; an anonymous caller is refused.

| Mode | How the caller is known | When |
|---|---|---|
| Pipe identity (default) | read from the pipe itself, nothing typed: on Windows the caller's `WindowsIdentity` from the named pipe, on Linux the uid and groups of the socket's peer (`SO_PEERCRED`). A pipe ACL or the socket's file group admits an operators group besides the app's own account (this also covers IIS, whose pool identity differs from an administrator's; a member's `-r` client trusts a pipe of another account only when it names that account, `--app-account <account>` or `AttachOptions.AppAccount`, D30, D35) | a machine or VM where people have their own accounts |
| Token (opt-in) | `app -r --login` signs in once (device code) and caches the token, or the token comes from `COMMANDEER_TOKEN`; it is sent with the line and checked against the authority and audience the app's own JWT bearer setup uses | containers and cloud, where every caller has the same OS user |

A shared key is for development only: it names nobody. Tokens and passwords are never accepted as
command-line arguments, which shell history and process lists show.

**What handlers see.** The caller is available through `ICaller` (its `ClaimsPrincipal`), since there is
no `HttpContext`. Handlers rarely need it: authorization happens before the request is dispatched.

**Guarantees.** Each is a test (plan R8, R9):

| Guarantee | Why reviewers accept it |
|---|---|
| Attach is off until the app's code turns it on, and only code maps requests. Configuration can switch attach off, never widen what is reachable | nothing is exposed by accident or by a config change |
| Nothing is reachable until it is mapped | a reviewer reads exactly what is exposed |
| Local only, no network listener; a remote HTTP endpoint stays out of the core (ASP.NET doc, option C) | no new port, nothing for a scanner to find |
| Every caller is identified; anonymous callers are refused | every action has a name |
| Every attempt is audited, refused ones included: a structured event with caller, line, request type, outcome and duration, through the app's `ILogger` | it reaches the log store and SIEM the company already uses |
| Only deployed code runs: no code loading or evaluation of any kind | no remote code execution by design |
| The pipe format is narrow: one line in, one JSON reply out, with a size limit and a read timeout | parsing is small and tested |

**How it is presented.** As an operations console, next to tools security teams already accept: the
Rails console and Django's `manage.py` (operating an app through its own code), `dotnet-counters` and
`dotnet-dump` (a local diagnostics pipe into a running .NET process), and `kubectl exec` (access the
platform already controls). It grants no access: people who can already reach the machine or container
get a typed, validated and audited way to act instead of raw SQL or edited files. The docs never call it
a side door or a way to patch production; the user guide has a security page (threat model, trust
boundary, defaults, a production checklist), and the repository a `SECURITY.md` before the first release.

**Packages.** Mapping, `Require(...)`, the pipe identity, the audit event and the pipe limits are in Cmd,
so console and desktop apps have them. Asp adds `RequireAuthorization(policy)` through
`IAuthorizationService` (the `Microsoft.AspNetCore.Authorization` package, with no ASP.NET Core framework
reference) and the token check (`Microsoft.IdentityModel`), so workers can use both. The CQRS core,
App and Console do not change.

---

## 7. Cross-cutting

* **Testing (`Commandeer.Testing`):** runs lines through the real session with test services and a
  recording sink, and returns the outcomes and the text transcript, which can be compared with a stored
  snapshot file, so a test is about five lines. Handlers and validators stay plain classes for unit tests.
* **Getting started:** `samples/HelloCommandeer` (about 30 lines) and `dotnet new commandeer`.
* **Scaffolding:** `dotnet commandeer add query ListOrders` writes the request, handler and test.
* **Packaging:** NuGet packages per project in 2.2.
* **Later, optional:** analyzers (duplicate names, unbindable parameters) and a source generator for the
  registry and invokers (trimming and AOT).
* **Add-on packages, outside the core:** `Commandeer.Console.Spectre` (a console sink and formatter on
  Spectre.Console) and `Commandeer.Console.Terminal` (the terminal window host, 6.9). Storage stays the app's
  business (D11).

---

## 8. Current state

| Segment | Done |
|---|---|
| cqrs | contracts, `ICommandDispatcher` and `IQueryDispatcher` next to the general `IDispatcher` (one instance), dispatcher with scope per request, `SendAsync(object)`, FluentValidation validators (`AbstractValidator<T>`, found by the scan, run by the built-in `ValidationBehavior` at -200 with all failures in one `Validation` error, C4), pipeline behaviours (`IPipelineBehavior<TRequest, TResponse>` registered with `AddCommandeerBehavior`, run by `Order` around the handler, C2), `Result` and `Error` compared by value, error codes `Parse` … `Cancelled` with per-field details, the built-in `ExceptionBehavior` at -400 (C3): a fault is `Unexpected` "An unexpected error occurred (id …)." with the full exception logged at Error under that id, the caller's cancellation is `Cancelled` "<Name> was cancelled.", and the dispatcher catches nothing itself; the built-in `LoggingBehavior` at -300 (C5): one line per request through an optional `ILoggerFactory`, "BookRoom ended with NotFound in 3 ms." in category `Commandeer.Cqrs.LoggingBehavior`, Information on success, Error for `Unexpected`, Warning for every other code, with the request name, outcome and duration in the line and its scope (which reads "BookRoom NotFound 3 ms" with the console logger's `IncludeScopes`) and never a field of the request or the error's message; a logging provider that throws never changes a request's reply nor adds a line, in `LoggingBehavior` and `ExceptionBehavior` (F26, D46); events (C6): `IEvent`, `IEventHandler<T>` (found by the scan) and `IEventCollector` (scoped per request), published by the built-in `EventBehavior` at -100 in raise order to handlers of the exact type once a command's result leaving the app's behaviours is a success, in the command's scope with `CancellationToken.None`, a throwing event handler logged under `Commandeer.Cqrs.EventBehavior` without undoing the command, a failed attempt of a retrying or swallowing app behaviour dropping its events, events raised from parallel tasks all kept, an app's own `IEventCollector` refused with `Unexpected` (F27, D47); chaining (C8): `BindAsync`, `MapAsync` and `Ensure` on `Task<Result<T>>`, and a request sent from inside a handler running nested in the caller's scope through every behaviour and validator, its events going out with the outer command's after it succeeds (dropped when the nested command fails), refused with `Unexpected` naming the chain past `CqrsOptions.MaxNestingDepth` (default 16), a negative depth refused at registration without changing the options and by the dispatcher's constructor, `CqrsOptions` by factory or type refused, `Raise` outside a request's handler throwing instead of dropping the event, and a captured flow no longer keeping a finished request's scope alive (F28, D48) |
| params | line parser, registry, positional binder, aliases, case-insensitive names, struct requests, "did you mean", constructor rejections as validation, `DateRange`, `RequiredArgument`; since N2 the conversion is App's public `ValueBinder` (`CanBind`, `TryBind`, `TypeName`), which Console's command lines call, and `Commandeer.App`'s `AppBuilder` (`Create`, `Services`, `Configuration`, `Logging`, `RequiredArgument`, `OnStart`, `BuildAsync`) is the startup half that `CommandeerApp` extends; startup-argument records (P2): `app.Arguments<T>()` binds the app's `--name value` arguments to a record through `ValueBinder` and throws the public `StartupException` with every problem and the usage line, which `RunOrProcessAsync` turns into exit 64; configuration in DI (P8): `app.Configuration` holds the command line, `app.AddSettingsFile(path, optional)` adds a JSON file found next to the app before the command line (so `--Section:Key value` overrides it), `app.Options<T>(section)` binds a section for `IOptions<T>`, the build registers `IConfiguration`, and `app.Environment` is `--environment`, else `DOTNET_ENVIRONMENT`, else `Production`; startup validation (P9): FluentValidation's `IValidator<T>` for the record bound with `Arguments<T>()` and for each class bound with `Options<T>(section)`, taken from the app's services (a console app's scan, or registered by hand with App alone), runs in `BuildAsync` before `OnStart`, and every message (an options class's prefixed with its section) comes in one `StartupException` with the usage line, so `-p` exits 64; the validators are resolved in one scope of their own, disposed before `OnStart`, so a scoped validator or one taking a scoped service works with scope validation on (F32); a value that can't be converted for a class bound with `Options<T>` is a problem in the same `StartupException` (`Orders: 'abc' is not a valid whole number for PageSize.`), an abstract argument record is a declaration error and a record constructor's own exception comes out unwrapped, `AddSettingsFile` on the fallback reads its file once into an in-memory source, and `AppBuilder`'s constructor is `internal` (F33) |
| app | `CommandeerApp`, session API with the console host on top, outputs (`IOutputSink`, `TextSink` with the app's `IOutputFormatter`, several at once, a throwing one gets `Unexpected` without the request), the JSON standard (`JsonFormatter`, `AddJsonOutput`) and the default when no output is attached, `app.Console.Prompt`, `Help`, `Exit`, `OnStart`, handler check at startup, blank line keeps the session; embedding (H3): `services.AddCommandeer(...)` and `ICommandSessionFactory` in any container, `app.BuildSessionAsync()`, `app.AddEventOutput()` (`EventSink`), one line at a time, outputs on the caller's context, disposable sessions; `-p` runs and scripts (A3): `app.RunOrProcessAsync()` in Cmd with exit codes 0, 1, 2, 70 and 64, `--continue`, `RunMode` in the services; `--output json` (A9): the console text outputs replaced by one JSON line per line, other outputs kept, exit codes unchanged; the attach pipe (R1): `app.EnableAttach()` with `AttachOptions.AppName`, `MapAttach<T>()`, `MapAttachQueries()`, `MapAttachAll()` in Cmd, started through an internal session hook in Console for the prompt and embedded sessions (never `-p`) and stopped with them, Windows pipe with an ACL for the user and a deny for NETWORK, Linux socket 0600 in a 0700 folder, `{"line":"..."}` requests answered with one JSON line, lines through the host's session on its captured context, unmapped ones refused as unknown commands, remote `Exit()` ending that client, an empty line refused (`Validation`, audited `Refused`, the connection kept), a leading UTF-8 BOM on a connection's first request skipped, `AppName` checked when the app is built (before `OnStart`) and a too-long Linux socket path named in an `IOException` (F11), the `Commandeer.Attach` audit event; the `-r` client (R2): `CommandeerAttach.TryRunClientAsync(args)` first in `Main` sends `-r` lines or a `-r --script` to the running instance without building the app, prints each JSON reply on stdout and exits with the codes of `-p` (70 when none listens, 64 when several do and no `--pid` chooses one), and attaches to the parent console in a WinExe app; the `-r` prompt (R3): `app -r` alone (with `--pid` to choose) writes `<app>[<pid>]> ` on stdout, sends each typed line to the running instance and prints its JSON reply, skips blank lines, goes on after failures, ends with 0 on `Exit()` or the end of input while the app keeps running, reconnects quietly to the same pid when the app closed an idle connection, and exits 70 with "The running app closed the connection." when it is gone; a WinExe client reads its lines from the parent console (`CONIN$`), only for the prompt; the prompt's leftovers (F13): an exit line after an idle close (or one still in flight) ends the prompt with 0 at once without reconnecting, and `-r "line"` or `-r --script` in a WinExe app with its output redirected touches no console; the client's leftovers (F12): `--timeout <seconds>` per reply for lines and the prompt (60 s by default, `0` for none, expiry gives 70), its own message and 70 for an instance that is listed but busy (Windows), scripts read whole while the switches are checked (an unreadable one gives 64, for `-p` too), and `--continue` keeping the first failure's code when the connection closes; caller identity and audit (R8): every remote caller read from the pipe (Windows `WindowsPrincipal`, Linux `SO_PEERCRED` with user and group names as claims) and refused when anonymous, `MapAttach*` returning `AttachRequestBuilder` with `Require(...)`, `AttachChecks.SameUser`, `ICaller` for handlers, `Help()` and "did you mean" limited to what the caller may run, `AttachOptions.OperatorsGroup`, `MaxLineLength`, `LineTimeout` and `IdleTimeout`, a `token` field refused, every attempt audited with its caller and outcome (`Succeeded`, `Failed`, `Unmapped`, `Anonymous`, `Refused`, `TooLong`, `TimedOut`), an accept loop that backs off, and a `-r` client that sends nothing to a pipe not owned by the chosen process and the user; the server's leftovers (F14): `MaxLineLength` from 1 byte to 16 MiB, checked at startup, with a read buffer that grows only as bytes arrive, `Require(...)` checks run for each remote line (that line's type only; `Help()` and "did you mean" evaluate the checks of what they would list, at that line), `LineTimeout` also bounding an embedded line's wait for the session (audited `TimedOut`, client 70), the caller's `WindowsIdentity` released with its connection, and a Linux socket folder that a later app never tightens; the runs' leftovers (F16): one of Commandeer's switches written with `=` gives 64 with a hint naming the form to write, in `-p` runs and the `-r` client, nothing built, and is left out of the app's arguments; the shutdown leftover (F18): a remote line still running when the attach server stops keeps its caller until it ends and is audited `Failed`, a waiting one is dropped as `Refused`; the ASP.NET spike (R0): `CommandeerAttach.WithoutOwnArguments(args)` keeps Commandeer's switches, their values and their `=` forms out of a host builder's command-line configuration, and commandeer-aspnet.md section 4 holds the spike's answers and the owner's open manual checks; the generic host (R4, Asp): `services.AddCommandeer(...).AddAttach()`, `host.MapAttach*()` and `host.RunOrProcessAsync(args)`, which runs `-p` with the host's container and configuration without starting it, returns the code and sets `Environment.ExitCode`, and otherwise runs the host; the pipe as a hosted service that listens after `ApplicationStarted` and stops with the host as F18 says, its session's outputs and the `-p` outputs taken from the container's `IOutputSink` services; the host's leftovers (F19): a pipe that cannot listen is logged in `Commandeer.Attach` and stops the host, after which `RunOrProcessAsync` throws its `IOException`, a running line that outlives the shutdown timeout is logged as a warning and the stop returns, a switched-off pipe creates no session, and `ICaller` in a host comes from `AddAttach()` (for `-p` too); authorization policies on a host's pipe (R9, Asp): `host.MapAttach*().RequireAuthorization(policyNames)` runs the app's named policies through `IAuthorizationService` with the caller's `ClaimsPrincipal`, every policy and `Require(...)` check must pass, a refusal or a throwing policy is `Forbidden` (audited `Refused`), no name means the default policy, `AddAttach()` calls `AddAuthorizationCore()`, and a policy name nobody registered stops `RunOrProcessAsync` (both branches) and the pipe's start with D35's message; the authorization leftovers (F20): policies are awaited, so a slow one holds no thread on a remote line or `Help()`, a `RequireAuthorization` after the startup check throws at the call naming its mapping, and the startup message names nested and nested generic request types as written in C#; `-r` against an app under another account (R11): `-r "line" --app-account <account>` or `AttachOptions.AppAccount` (the switch wins) makes the client also trust a pipe owned by that one account (Windows the owner's SID, Linux the peer's uid, and the Linux client also lists `/tmp/commandeer-<uid>/` of that account), the server process must still be the chosen pid and a third account is refused, and misuse, an unknown name or (Windows) a name that is not one user or service account gives 64 before anything is connected, a blank `AttachOptions.AppAccount` counting as none (F21), and the Linux client connects to the socket where the listing found the instance (F21); on Windows the client looks a `--pid` instance's pipe up by name when the listing of `\\.\pipe\` missed it, and joins two listings otherwise, since that listing can skip a pipe while other pipes come and go (F22); the naming and Help leftovers (F23): startup messages name request types as written in C#, arrays and pointers of nested types too, in Asp and in a console app's unknown-type message; a remote `Help()` and "did you mean" start every mapping's checks at once and wait for them at most `LineTimeout`, leaving out a request whose check is still running, and close without a reply when the server stops meanwhile; a host's `MapAttach*()` and `Require(...)` after the startup check throw at the call naming the mapping; the attach policy timing leftovers (F25, D36): a remote line's own checks share its `LineTimeout`, and one still running then refuses the line with `Forbidden` "The check for <Name> did not finish within LineTimeout." (audited `Refused`, the connection kept open, the policy handler not cancelled), a stop meanwhile closing the connection without a reply; a console app's `MapAttach*()` and `Require(...)` after its start throw at the call as a host's do, with "before the app runs" messages; a host's `RequireAuthorization` racing the start adds its names and check in one step under the seal, so it gets its own message and leaves no name; `-r --pid` applies the same-user check to a pipe found by name; Ctrl+C (A2, D37, D44): an internal `IInterruptSource` (SIGINT through `PosixSignalRegistration`, registered only while a host listens), the console host cancelling the running typed line ("BookRoom was cancelled.", the prompt again) and leaving an idle prompt with 0 after two presses within 2 s ("Press Ctrl+C again to exit." after the first), a `-p` run (console or generic host) stopping at the press even with `--continue`, closing the session and exiting 130, the `-r` client (lines and prompt) exiting 130 while its line runs on in the app, and a session wording the caller's cancellation with the command's name (F29: a press that comes with the line read cancels that line, the reads share one wait on the presses, and a dispatcher letting the caller's `OperationCanceledException` through still gives `Cancelled`); logging setup (A5, D45): `app.Logging`, an `ILoggingBuilder` with no providers by default whose levels are also read from `Logging:LogLevel` in `app.Configuration` when the app is built, a bad level (a number such as "2" too, F30) stopping the app, a `-p` run included, before `OnStart`; only Windows and Linux are targets |
| samples | the booking console (polished output, S4; attach on with `MapAttachAll().Require(AttachChecks.SameUser)`, R8; its smoke script `scripts/smoke.cmdr` run as a `-p` script and compared with `smoke.expected.txt` in a test, and `TryRunClientAsync` first in `Main` so `-r` drives a running console, with end-to-end tests over two real processes, S6); the weather sample library (D1) and the weather WinForms app hosting the session and drawing `Forecast` as a ScottPlot chart (D2, Windows only, outside the Linux CI's `Commandeer.Ci.slnf`), driven from a terminal with `WeatherDesktop.exe -r` (attach on with `MapAttachAll()`, the client first in `Main`, tested with the built exe as a real `-r` client, D4; a remote line runs on the form's UI thread under a `WindowsFormsSynchronizationContext`, and the booking console's `-r` prompt, `--pid` with two running consoles and 70 after the app closed run as two-process tests on both CI jobs, F17); the weather web app (W1, `samples/Weather/WeatherWeb`): an ordinary minimal API (its own store, counter, options, health check, `GET /api/cities`) that gains Commandeer in a few lines, `AddCommandeer(...).AddAttach()`, queries mapped openly and `AddReading` behind its own `Ops` policy (`Weather:OpsRole`), `RunOrProcessAsync(args)`, its handlers using the very singletons the endpoints use, checked with `WebApplicationFactory` tests over HTTP, `IDispatcher` and the attach pipe; its chart page (W2): `GET /api/forecast` through the same `ForecastQuery` handler, failures as problem responses, and `/` a static page drawing the forecast with a vendored Chart.js (no CDN), refreshed every five seconds so a reading added with `-r` shows; and its process tests (W3): the built web app on a free port driven by `-r --pid` and `-p` from a second process, with A3's exit codes, a reading added with `-r` showing in the next `GET /api/forecast`, a role nobody has refused with `Forbidden`, and `-p` starting no web server; its tests add a reading the generator never makes and check the hour before differs, and the in-process ones pin the app's `TimeProvider`, so they fail without the reading and not across local midnight (F24) |
| cross-cutting | tests for each segment; projects named after their packages (`Commandeer.Cqrs.Abstractions`, `Commandeer.Cqrs`, `Commandeer.Console`, `Commandeer.Cmd`: N3, `Commandeer.Asp`: N4) and a test for the package graph, which also keeps pipe code out of Console and the ASP.NET Core shared framework out of every package |

What is open, and in which order, is in the plan's milestones (plan section 4).

---

## 9. Decisions

| # | Decision | Choice | Why |
|---|---|---|---|
| D1 | Own dispatcher or a mediator library | **Own**, kept (reconfirmed 2026-12-13) | **No licence risk:** MediatR is now commercially licensed. **Fit:** the error model (`Result`, faults as `Unexpected`), the cancellation rules and the runtime-typed `SendAsync(object)` the text layer needs are ours. **Speed:** cached invokers today and a source generator later (X5), with no layers we don't use. |
| D2 | Reflection or source generator | **Reflection first**, generator later | Value sooner; the generator only changes how metadata is produced. |
| D3 | Positional or named arguments | **Both** | Positional is fastest to type; named makes long commands readable. |
| D4 | Commands return a value | **Allowed** (`ICommand<TResponse>`) | Strict void commands force a follow-up query to learn an id. |
| D5 | Events | **In process, after the command succeeds** | Lets apps build projections and notifications; kept small. |
| D6 | Where `Result` lives | **`Commandeer.Cqrs.Abstractions`** | Services use it without referencing the console. |
| D7 | Target frameworks | **net8.0 now; net10.0 when the repo moves** | Keeps CI green; nothing newer is needed. |
| D8 | Who writes output | **Sinks the app attaches, given the typed outcome**; text is made by a formatter: **JSON by default**, or one the app injects | Apps differ in what they show and where: the same commands must work in a console, a script reading JSON and a desktop form, and the handler's C# object should reach each without a text step in between. |
| D9 | Segment boundaries | **Namespaces first, packages when needed alone** (superseded by D19 for the package list) | Avoids splitting before the boundaries settle. |
| D10 | Startup arguments and command arguments | **One binder for both** | Same conversion rules and error messages everywhere. |
| D11 | Persistence and saving | **Left to the app** | Stores differ too much; an app-level behaviour covers saving after commands. |
| D12 | Handler failures | **`Result` for expected, exceptions for faults** | One catch in the pipeline; handlers stay free of `try/catch`, and signatures say how they fail. |
| D13 | Front ends | **A host-neutral session**; the console loop is one host | Lets the same app run in a console, a terminal window or a WinForms form; the console-only features (the prompt, line editing, Ctrl+C) sit in the console host, and every host can be attached to (D15). |
| D14 | Validation rules | **FluentValidation, built into cqrs**; Commandeer's own `IValidator<T>` is removed | A rich, well-known rule set (lengths, ranges, regex, conditions, async rules, custom messages) for free; validators stay plain app classes behind one behaviour. Abstractions keeps no dependency, so domain projects do not need it. |
| D15 | Driving an app from another window | **Any host can expose its session on a local pipe (`-r`); `-p` runs the line in a new process** | Starting a second instance (a whole ASP.NET app) to run one line is slow and cannot see live memory; a local pipe limited to the app's own account needs no network exposure, and `-p` still works when the app is down. |
| D16 | Command-line vocabulary | **One for every app: `-p` and `-r`, each with a line, `--script` or nothing (prompt)** | Console apps and host apps are used the same way from a terminal; one runner serves both. |
| D18 | Positioning and the size of the CQRS core | **The value is in the layers above the core** (structured console tools, automation and CI, inspecting live apps), each usable on its own and sharing the text-into-handlers and output components; **the own CQRS core is the default, small and standard**: separate `ICommandDispatcher` and `IQueryDispatcher`, behaviours (C2–C5), in-process events (C6), and no more | Competing as one more mediator adds little; reaching handlers as text, from scripts and from another window, is what no mediator offers. The core is what makes that possible (one shape for every operation), and a small standard core stays quick, fits the layers and is easy to adapt later. |
| D19 | Packages | **`Commandeer.Cqrs.Abstractions` and `Commandeer.Cqrs` at the base, then `Commandeer.App` → `Commandeer.Console` → `Commandeer.Cmd` → `Commandeer.Asp`, one version for all** (2.2; name and prefix decided 2026-12-14, question 10) | Follows the order a user adopts the framework in: each package adds one capability and pulls in only what is below it, so an app that only needs startup arguments, or only the CQRS core, takes no console, pipe or hosting code. |
| D20 | Chaining requests | **Both ways, small:** in code, composition at the call site (`BindAsync`) and nested dispatch in the caller's scope (4.4); on the command line, session variables (6.12). No pipeline or saga engine, and no pipes or loops in the command language | Scripts and CI need "create, then use its id", and handlers sometimes need another request in the same unit of work. Each need gets the smallest mechanism, and the rest stays with tools that already do it (C#, the shell). |
| D21 | Securing attach | **Like a REST API in ASP.NET:** requests are mapped (`MapAttach<T>()`), each with its own authorization (`RequireAuthorization(policy)`, or `Require(...)` without ASP.NET); unmapped means unreachable; every caller identified (pipe identity by default, tokens opt-in); every attempt audited; local only; only deployed code runs (6.13). `-p`, the prompt and CI are out of scope | Attach is the one feature a security review could call unsafe. Reusing the model every ASP.NET developer and reviewer already knows makes it one more API surface, and a smaller one, instead of a new kind of access to argue about. |
| D17 | Samples | **The booking app is a sample only**; framework docs use a neutral example | Keeps the framework free of one business, and shows that an app's text is its own formatter. |
| D22 | The JSON line's shape | **One object per line: `line`, `kind`, `request`, then `value` or `error`; `Unit` is null; `error.details` always present; the default goes to the prompt's writer (`app.Console.Output`)** (H2b, 2026-12-14) | Scripts read `.value` or `.error.code` without checking for missing keys, and tests capture the default by setting one writer. The prompt then shares that writer, so a clean JSON stream needs an empty prompt (the default). |
| D23 | Where a request's rules live | **Only in validators** (`IValidator<T>`, from C4 FluentValidation's `AbstractValidator<T>`); a request's constructor keeps no rules, and F6's mapping of a constructor's `ArgumentException` to `Validation` is a safety net, not a second way (2026-12-14) | One abstraction for app developers. Validators run for every host and return a `Result` with all failures and their fields (C4); a constructor's throw is a `Validation` result only at the prompt and an exception for any caller that builds the request in code, stops at the first failure, and cannot use services. |
| D24 | What a throwing output gets back | **The same line and kind, no request, and `Unexpected` with the exception's message**, for every output (F8, 2026-12-14) | The request may be what the output failed on (a JSON output that can't write it); a failure needs only line, kind and error, so the retry can always be written. A formatter checks `IsFailure` before `Kind`, or a failed exit looks like a normal one. |
| D25 | How an app hosts the session itself | **`services.AddCommandeer(assemblies)` is the one registration (the console app's too) and checks handlers when called; sessions come from `ICommandSessionFactory.CreateSession(outputs)` or `app.BuildSessionAsync()`; outputs are passed in, an event output is `EventSink`; disposing closes without an exit outcome** (H3, 2026-12-14; settles open question 8) | One setup for every host, with bad declarations failing before any session exists. Passing the outputs lets each session choose its own; a generic host (R4) takes its sinks from the container. A closing form must not get a late call, so disposing is quiet, and it disposes the services only when the session owns them. Subscribers of `Written` are called one by one with D24's rule, so one failing control doesn't put a false failure in another. |
| D26 | How an app turns on `-p` and `-r` | **Two explicit lines, the same in every host:** `if (await CommandeerAttach.TryRunClientAsync(args)) return;` first in `Main` (the `-r` client: nothing is built, the exit code goes to `Environment.ExitCode`; a `Main` that returns an `int` writes `if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;`, since returning anything else would replace the client's code), and `return await app.RunOrProcessAsync(assemblies);` at the end (a Cmd extension on `CommandeerApp`: `-p` runs and exits, otherwise the prompt; returns the exit code). Console's `RunAsync` stays the prompt only. Console keeps one internal seam for Cmd (`InternalsVisibleTo`: the raw arguments, starting the pipe with the session, registering `RunMode`) and has no runner or pipe code. Decided before the M3 night run (2026-12-14) | Console cannot reference Cmd, and the booking app's `RequiredArgument("hotels")` would fail before any `-r` check inside `CreateBuilder`. The two names are the ASP.NET ones (6.11), so console, desktop and web apps read alike, with no reflection or second builder. |
| D27 | Switches and exit codes of `-p` and `-r` | **0, 1, 2, 70 from each outcome; 64 for misusing Commandeer's own switches**, with a message on stderr and nothing built: `-p` without a line or `--script`, a bare `-r` next to other `-r` items or with `--continue` (`-r` alone is the prompt, R3), `-p` with `-r`, a missing script file, `--output` other than `json`, `--pid` without `-r`, several instances without `--pid`. Lines stop at the first failure (repeated `-p` too) unless `--continue`; with `--continue` the run exits with the **first** failing line's code. Script files: any extension (the sample's is `.cmdr`), blank lines and lines starting with `#` are skipped, `Exit()` ends the script and adds no failure (a script ending in `Exit()` after a failed line under `--continue` still exits with that failure's code). With `-r`, `--output json` is accepted and changes nothing (the replies are JSON, D29); the client reads its switches left to right and reports the first misuse, so `-p X() -r Y() --output xml` names `-p` with `-r` (R2). Decided before the M3 night run (2026-12-14) | 64 and 70 are both from the sysexits list, so a script tells "called wrong" from "a line failed to parse"; the first failure is what a run without `--continue` would have stopped on. |
| D28 | How an app knows how it was started | **`public enum RunMode { Prompt, Process, Embedded }`** in Console, registered as a singleton by `RunAsync`, `RunOrProcessAsync` and `BuildSessionAsync`; lines arriving over the pipe don't change it. The booking app writes its banner in `OnStart` only when it is `RunMode.Prompt`. Decided before the M3 night run (2026-12-14) | The banner (and anything else meant for a person at the prompt) must stay out of `-p` output and JSON. A value in DI lets an app decide in its own `OnStart` without a console-only option. |
| D29 | Output of a `-p` run | **`--output json` replaces the text outputs that write to the console** (`app.Console.Output` or `Console.Out`) with one JSON output to stdout; the app's other outputs (event sinks, file or audit sinks) keep running; `json` is the only value. At the end of the lines `CloseAsync` runs as at the prompt, so every sink sees the exit outcome, but **JSON written to stdout in a `-p` run leaves exit outcomes out** (with `--output json` and the no-output default alike), so one line in gives one JSON line out. `-r` replies never carry an exit outcome. Decided before the M3 night run (2026-12-14) | Keeps `(app -p "Book(...)" --output json \| ConvertFrom-Json).value` (6.12) working while sinks see the same flow in every host. |
| D30 | The attach pipe on Windows and Linux | **Windows:** a named pipe `commandeer.<app>.<pid>` with an explicit ACL (the app's account, the operators group if set, a deny for NETWORK, S-1-5-2, so SMB never reaches it); the client finds instances by listing `\\.\pipe\` and probing each listed pipe with a connection it leaves at once, so a pipe that refuses this user (another user's instance) is not counted. **Linux:** a `Socket` with `UnixDomainSocketEndPoint` at `$XDG_RUNTIME_DIR/commandeer/<app>.<pid>.sock` (fallback `/tmp/commandeer-<uid>/`), folder 0700 and socket 0600, or 0750 and 0660 with the operators group as their group; the client skips socket files that refuse a connection (their process is gone) and deletes nothing: the server replaces a stale file of its own name when it starts (R1). **Client trust (R8):** before it sends anything the `-r` client checks that the pipe's server process is the pid it chose and that the pipe is owned by (Linux: the peer runs as) the client's own account. So the operators group alone is admitted by the server only: a member running `-r` against an app under another account (IIS) is refused unless the client names that account, `-r "Line()" --app-account <account>` or `AttachOptions.AppAccount` (R11, D35): the client then also trusts a pipe owned by (Linux: a peer running as) that one account, the server process must still be the chosen pid, and on Linux it also lists `/tmp/commandeer-<uid of that account>/`. Trusting the owner of the server process instead would not help: a squatter's pipe is owned by its own process's user too. On Linux an app that admits a group must keep its socket where the group can traverse (no `XDG_RUNTIME_DIR`, whose `/run/user/<uid>` is 0700, or one the group can open). Decided in R8's night run (2026-12-14) after review. `<app>` is `AttachOptions.AppName`, by default the entry assembly's name. The server starts when the session is built (the prompt or `BuildSessionAsync`), never for `-p`, and stops, removing its socket, when the session closes or is disposed. Remote lines run in the host's own session, on the `SynchronizationContext` captured when it was built (a form's UI thread); the console host writes its prompt again after a remote outcome. Decided before the M3 night run (2026-12-14) | .NET's `NamedPipeServerStream` on Linux is a socket in `/tmp` whose group and peer groups can't be controlled, which R8 needs. Capturing the context keeps H3's rule that sinks run where the host expects them. |
| D31 | The attach wire format | **One connection per client run; each request is one JSON line `{"line":"..."}`, each reply one line of the JSON standard.** `AttachOptions` limits, changeable only in code: `MaxLineLength` 64 KiB (1 byte to 16 MiB, D34), `LineTimeout` 10 s from a line's first byte until it starts running (an embedded session's own gate included, D34), `IdleTimeout` 10 min (the `-r` prompt reconnects quietly). A `token` field is reserved and refused until R10. An oversized line gets a `parseError` with code `Validation` and the connection closes (client exit 2); a timeout closes it, audited (client: "The running app closed the connection.", exit 70). Remote `Exit()` ends that client only, never the app; `Help()` lists only mapped commands. Decided before the M3 night run (2026-12-14) | A JSON request leaves room for `--watch` (R7) and tokens (R10) without a second format; one connection per client keeps per-client state (A11) simple. |
| D32 | Caller identity, refusals and audit | **`ICaller { ClaimsPrincipal Principal; bool IsRemote; }` in Cmd**, per request; lines typed at the prompt, in a form or in `-p` get the process's own OS user. Windows: the client's `WindowsIdentity` (a `WindowsPrincipal`, groups as roles such as `DOMAIN\ops`). Linux: `Name`, `NameIdentifier` = uid and a `Role` claim per group name (the primary group from `SO_PEERCRED` via `Socket.GetRawSocketOption`, the others from `getgrouplist`, libc P/Invoke, no package). An anonymous or unreadable caller and a failed `Require` get code `Forbidden` (kind result, exit 1); an unmapped request is refused exactly like an unknown command, with "did you mean" only among mapped ones. `MapAttach<T>()`, `MapAttachQueries()` and `MapAttachAll()` return an `AttachRequestBuilder` (public sealed class, like ASP.NET's `RouteHandlerBuilder`; the owner named it on 2026-12-14 when R8 blocked) that carries `Require(...)`, and R9 adds `RequireAuthorization(...)` to it as an extension. `AttachChecks.SameUser` admits a caller with the app's own SID or uid; the booking sample maps everything with it. `AttachOptions.OperatorsGroup` opens the pipe to a group (D30); a member's `-r` client reaches an app under another account by naming that account, `--app-account <account>` or `AttachOptions.AppAccount` (R11, D35). Options: `app.EnableAttach(o => ...)` with `AttachOptions { AppName, OperatorsGroup, MaxLineLength, LineTimeout, IdleTimeout }`; the client takes `CommandeerAttach.TryRunClientAsync(args, o => o.AppName = ...)`. `Commandeer:Attach:Enabled = false` in `app.Configuration` only switches attach off. One structured audit event per attempt (this is R1's "every line logged"): logger category `Commandeer.Attach`, fields `Caller`, `Line`, `RequestType`, `Outcome` (`Succeeded`, `Failed`, `Refused`, `Unmapped`, `Anonymous`, `TooLong`, `TimedOut`), `DurationMs`. Decided before the M3 night run (2026-12-14) | Keeps the core and Abstractions unchanged (handlers rarely need the caller); group names as roles make `IsInRole` work the same on both systems; a sample check that every developer passes out of the box. |
| D33 | Testing M3 and the desktop client | **OS-specific tests use NUnit's `[Platform("Win")]` / `[Platform("Linux")]`** (skipped by platform, not ignored), and **CI has a `windows-latest` job** that builds and tests the full `Commandeer.sln`, desktop projects included. One end-to-end test per OS runs two real processes: the built booking console with its prompt open (stdin redirected) and a second process with `-r`, checking JSON and exit code; plus `-p --script smoke.cmdr --output json`. The smoke test runs in process through the runner with a fixed clock: all ten lines of plan section 8 with `--continue`, stdout compared with `smoke.expected.txt`, exit 2. A WinExe client: `TryRunClientAsync` attaches to the parent terminal's console (`AttachConsole(ATTACH_PARENT_PROCESS)`) on Windows when the process has none; the README notes `\| Out-Host` to make the shell wait and set the exit code. The desktop maps everything without an extra check (its pipe admits only the app's account). No new NuGet package is expected; a Microsoft `System.*` or `Microsoft.Extensions.*` package is approved if one is needed, anything else blocks. Decided before the M3 night run (2026-12-14) | Windows ACL and identity code must run somewhere automatic; real processes are the only test of argument handling before anything is built; every WinForms or WPF app gets a working `-r`, not only the sample. |
| D34 | Leftovers of the M3 reviews (F12, F14, F16, F17, F18) | **F12:** a script file (`-p` and `-r`) is read whole while the arguments are checked; a read failure is a misuse: "Cannot read script file <path>: <reason>." and 64. A listed instance still busy after the 5 s connect gets "<app> (pid <pid>) is running but did not accept the connection within 5 s. Try again." and 70. With `--continue`, a connection that closes after a failed line keeps the first failure's code (D27); the closed-connection message is still written on stderr. The `-r` client gets **`--timeout <seconds>`**, per reply (also at the `-r` prompt), **default 60 s**, `0` for none (a value above 4294967 s, about 49.7 days, the longest a timer waits, also means none rather than a crash); when it expires the client writes "The running app did not reply within <n> s." on stderr, closes the connection and exits 70 (the prompt ends too); a missing value, one that is not a whole number of 0 or more, or `--timeout` without `-r` give 64 (D27's rules, left to right). **F14:** `AttachOptions.MaxLineLength` must be 1 byte to 16 MiB, checked in `AttachSetup.Check` before any `OnStart` (`ArgumentOutOfRangeException` naming `AttachOptions.MaxLineLength`); the default stays 64 KiB, and the reader grows its buffer as bytes arrive instead of allocating the maximum per connection. `Require(...)` checks run for each line, for that line's request type only (nothing cached per connection, and `MapAttachAll().Require(...)` no longer runs once per type at connect). In an embedded session the wait for the session's own gate counts against `LineTimeout`, like the console host's turn: on expiry the line is audited `TimedOut`, the connection closes and the client gives 70 (D31). Linux: the server creates the socket folder 0700 (0750 with the operators group) but never tightens an existing folder of the user's own; each socket file keeps 0600 or 0660. Linux CI: the operators-group test uses one of the runner user's secondary groups from `getgrouplist` and fails with a clear message when there is none; plan row 16 (another user's socket) stays on the `IsTrusted` seam plus a test of its message and 70 with a fake owner check: no `sudo`, no workflow change. **F16:** one of Commandeer's switches written with `=` gives 64 with a hint and builds nothing: "<switch> takes its value after a space: write '<switch> <value>', not '<switch>=<value>'." for `--script`, `--output`, `--pid`, `--timeout`, `-p` and `-r`, and "--continue takes no value." for `--continue=...`. **F17:** the open manual checks of S6 and R3 that need no window become `TwoProcessTests` on both CI jobs: the `-r` prompt driven through stdin (`Help()`, a line, a failing line, `Exit()`), `--pid` with two booking consoles running (64 without it), and closing the app while the prompt waits (the next line gives "The running app closed the connection." and 70). Still by hand: the chart and log redrawing on the UI thread, the WinExe prompt reading `CONIN$` from PowerShell, and the READMEs' commands as written. **F18:** when the attach server stops while a remote line runs, the connection closes at once without a reply, but the line keeps its connection's caller (`ICaller.Principal`, on Windows a `WindowsIdentity`) until it ends, whether with an outcome, cancelled by the stop's token or faulted, and is audited `Failed`; a line still waiting for its turn is dropped, audited `Refused` and its caller released at once; the server's dispose waits for the connections only up to its stop wait (5 s). Decided before the M3 night run (2026-12-14) | Each settles what the night agents would otherwise guess or block on. A reply timeout by default keeps a hung handler from holding a script for ever, and 60 s leaves room for slow ones; checks per line follow ASP.NET's per-request model and what the docs already promise; a busy instance and an `=` switch each get a message that names the fix. |
| D35 | M4: ASP.NET (R0, N4, R4, R9, R11, W1–W3) | **R0:** runs first in the night. Point 1 (command-line configuration given `-r` and `-p` items, and `WithoutOwnArguments`) is answered by a test in `Commandeer.Cmd.Tests` (no new package), point 5 by R2's and F17's `--pid` tests, points 6 and 7 (a line running while the host stops, listening only after `ApplicationStarted`) by R4's tests. Points 2 (IIS pool identity: `OperatorsGroup` on the server plus R11's `--app-account` on the client), 3 (containers, `docker exec`) and 4 (App Service: `-p` only until checked) are written in commandeer-aspnet.md with their expected answers as open manual checks for the owner. **N4:** `Commandeer.Asp` and `Commandeer.Asp.Tests` (net8.0) in `Commandeer.sln`, `Commandeer.Ci.slnf` and the architecture test's rows; packages `Microsoft.Extensions.Hosting` 9.0.0 (the repo's Extensions line) and, from R9, `Microsoft.AspNetCore.Authorization` 8.0.0 (no higher than a net8 web app's shared framework, so the framework's copy wins); no `Microsoft.IdentityModel` until R10. **R4:** `IHost.RunOrProcessAsync(args)` returns `Task<int>` and also sets `Environment.ExitCode`, so a top-level `await app.RunOrProcessAsync(args);` exits with `-p`'s code (0, 1, 2, 70, 64). **R9:** `AttachRequestBuilder.RequireAuthorization(params string[] policyNames)` (an Asp extension): every named policy must pass, a refusal is D32's `Forbidden` (exit 1, audited `Refused`); `AddAttach()` calls `AddAuthorizationCore()`; a policy name the policy provider does not know throws `InvalidOperationException` "No authorization policy named '<name>' is registered (MapAttach<<Type>>().RequireAuthorization)." in `RunOrProcessAsync` before either branch (so `-p` fails fast too) and before the attach service listens. `MapWatch<TEvent>().RequireAuthorization(...)` moves to R7 (M9), with events (C6). Settled in R9's night run (2026-12-15): for `MapAttachQueries()` and `MapAttachAll()` the message names that call ("(MapAttachQueries().RequireAuthorization)"), and `<Type>` is the C# name without namespace; `RequireAuthorization()` with no name runs the default policy (an authenticated caller), as ASP.NET's `RequireAuthorization()`, and a null or blank name throws `ArgumentException`; on a console app's mapping it throws `InvalidOperationException` (such an app has `.Require(...)`); the check awaits `AuthorizeAsync` through an internal async check on `AttachRequestBuilder` (`RequireAsync`, awaited by the attach map for each line and for a remote `Help()`, F20), so a slow policy holds no thread; `RequireAuthorization` must come before `RunOrProcessAsync` or the host's start, whose check locks the policy names, and a later call throws `InvalidOperationException` naming its mapping (F20), and so do a host's `MapAttach*()` and `Require(...)` after that check (F23); a remote `Help()` and "did you mean" wait for the checks of what they list at most `LineTimeout`, a check still running counting as not passed (F23); `-p` lines are not checked, as with `Require(...)`; tests and worker apps register policies with `AddAuthorizationCore(...)` (`AddAuthorization` is in the ASP.NET Core framework); "the same policy guards an endpoint and an attach request" is tested as the app's own `AuthorizeAsync` and a pipe line giving the same verdict, the real endpoint is W1's and W3's, and the weather web sample's `Ops` mapping is checked in W1. **R11:** `AttachOptions.AppAccount` (a string, set in code through `TryRunClientAsync(args, o => o.AppAccount = ...)`) and the `-r` switch `--app-account <name>`, which wins over the option. The client then also trusts a pipe owned by (Linux: a peer running as) that account; the server process must still be the chosen pid, and a third account is refused either way. Misuse gives 64 under D27's and F16's rules (no value, an empty or blank value, without `-r`, written with `=`); a blank `AttachOptions.AppAccount` (bound from empty configuration) is none; a name that does not resolve gives "Unknown account '<name>' given to --app-account." and 64. The account is one user or service account (F21): on Windows a name that resolves to a group, an alias, a well-known group, a domain or a computer gives "'<name>' given to --app-account is not a user or service account." (or "given to AttachOptions.AppAccount.") and 64; a user and the well-known service accounts are accepted (LocalSystem, LocalService, NetworkService, a service's virtual account `S-1-5-80-*` other than `S-1-5-80-0`, an IIS pool `S-1-5-82-*`). Windows: the pipe owner's SID equals the account's SID, resolved with its kind by `LookupAccountNameW`. Linux: the peer's uid equals the account's uid (`getpwnam`, users only), and the client also lists `/tmp/commandeer-<that uid>/` beside its own folder (never another account's `XDG_RUNTIME_DIR`, so an app there is not found) and connects to the socket path where the listing found the instance (F21); when that folder cannot be opened and no instance is found: "No running <app> found for this user or for <account> (cannot open /tmp/commandeer-<uid>: <reason>)." and 70. **W1–W3:** `samples/Weather/WeatherWeb` (`Microsoft.NET.Sdk.Web`, net8.0) and `samples/Weather/WeatherWebTest`, both in `Commandeer.sln` and `Commandeer.Ci.slnf`; `WeatherWebTest` may use `Microsoft.AspNetCore.Mvc.Testing` 8.0.0 (W1, W2); launchSettings and the README use `http://localhost:5280`. The `Ops` policy is `RequireRole(WeatherOptions.OpsRole)`, from `Weather:OpsRole`, default `ops`. W1 leaves out `MapWatch` and `--watch` until R7. Chart.js 4.x is vendored with `npm pack chart.js@4`: `dist/chart.umd.js` and its licence in `wwwroot/lib/chart.js/`, the exact version in the Weather README, no CDN. W3 takes a free port (a `TcpListener` on port 0, then released), starts the built `WeatherWeb` apphost with `--urls http://127.0.0.1:<port>` and `Weather__OpsRole` set to a group the test account has (Windows `BUILTIN\Users`, Linux the account's primary group name), waits up to 30 s for `GET /health` to return 200, and passes `--pid <child pid>` to every `-r`; `-p "Cities()"` runs with the app stopped, writes no "Now listening" and leaves the port free to bind; a run with a role nobody has refuses `AddReading` with `Forbidden` and 1. **Platforms:** every M4 test runs on both CI jobs and in `nightctl gate -Linux` (WSL has the ASP.NET Core 8.0 runtime). R11's owner checks are `[Platform("Win")]` and `[Platform("Linux")]`, tested with the test user's own account name; the third-account and absent-option cases go through the `IsTrusted` seam on every job; one real `[Platform("Linux")]` test runs the built test app (one query mapped without a check, `OperatorsGroup = commandeer-ops`) as the WSL account `commandeer-app` (groups `commandeer-ops` and `commandeer`; `/etc/sudoers.d/commandeer-app`: `commandeer ALL=(commandeer-app) NOPASSWD: ALL`; set up 2026-12-14) through `sudo -n -u commandeer-app`, and checks that `-r --app-account commandeer-app` reaches it while `-r` alone is refused. It starts with `Assume.That` on `sudo -n -u commandeer-app true` exiting 0, message "needs the commandeer-app account and sudo rule (design D35)", so it is inconclusive where the account is missing (GitHub's jobs), never `[Ignore]`d. **Open manual checks (owner):** R0 points 2–4, an IIS pool driven with `-r --app-account "IIS AppPool\<pool>"` from a shell in the operators group, and the chart page. Decided before the M4 night run (2026-12-14) | Each settles what a night agent would otherwise guess or block on. The packages stay Microsoft's and no newer than the net8 shared framework; a role from configuration lets the same sample run on every CI account; a real second account in WSL tests R11's whole point, and the seam keeps the logic tested where there is none. |
| D36 | M4: attach policy timing (F25) | **F25:** a remote line's own policy check shares the line's `LineTimeout`, counted from the request's first byte as today; a check still running when it runs out refuses the line with `Forbidden` and its own message "The check for <Name> did not finish within LineTimeout." (exit 1, audited `Refused`, the connection stays open), where a check that fails gives "<Name> is not allowed for <caller>." as before; the app's policy handler is not cancelled (`AuthorizeAsync` takes no token), the line only stops waiting. `Help()` and "did you mean" keep F23's rule: an unfinished check leaves its request out. A console app's `MapAttach<T>()`, `MapAttachQueries()`, `MapAttachAll()` and `.Require(...)` after the app starts running throw `InvalidOperationException` "MapAttach must be called before the app runs: the mappings are checked when RunAsync or RunOrProcessAsync begins (MapAttach<NoteCommand>())." ("Require must be called" and "(MapAttach<CountQuery>().Require)" for `Require`) and add nothing; a host keeps F23's "before the host runs" text. `ForAsync` already starts every type's checks before waiting (F23's close): F25 adds only a test. Decided before the M4 night run (2026-12-15) | An operator should get a reply that says the check was slow rather than a dropped connection or a denial that reads as a decision; a console app's message names the calls it makes |
| D37 | M5: a dependable pipeline (C2, C3, C4, C5, C6, C8, A2, A5) | **C2:** `IPipelineBehavior<TRequest, TResponse>` in Cqrs.Abstractions with an `int Order`; the built-ins have `ExceptionBehavior` -400, `LoggingBehavior` -300, `ValidationBehavior` -200, `EventBehavior` -100, and an app behaviour's `Order` defaults to 0, so it runs inside them (it sees only valid requests, exceptions already caught) unless it picks a lower one. App behaviours are registered explicitly, never scanned: `services.AddCommandeerBehavior<TBehavior>()`, or `AddCommandeerBehavior(typeof(MyBehavior<,>))` for an open generic; scoped per request. **C3:** an exception becomes `Error.Unexpected` "An unexpected error occurred (id 3f2a9c1b)." (8 lower-case hex characters), and `ExceptionBehavior` logs the full exception at Error with the same id; the caller's own cancellation becomes `Error.Cancelled` "<Name> was cancelled.", a handler's own timeout stays `Unexpected`. Cqrs takes `Microsoft.Extensions.Logging.Abstractions` 9.0.0. **C4:** `FluentValidation` 12.0.0 (Apache-2.0) in `Commandeer.Cqrs`; `AddCommandeerCqrs` scans the given assemblies for FluentValidation's `IValidator<T>` as it scans handlers (no `FluentValidation.DependencyInjectionExtensions`); `Commandeer.Architecture.Tests` allows the package for Cqrs. **C5:** one line per request: Information on success; Warning for Validation, NotFound, Conflict, Forbidden, Parse and Cancelled; Error for Unexpected (the exception itself is `ExceptionBehavior`'s entry). The scope holds the request name, outcome code and duration; a request's fields are never logged. **C6:** moved from M9 into M5, before C8, so C8 can publish a nested command's events with the outer command's. **C8:** `CqrsOptions.MaxNestingDepth`, set with `AddCommandeerCqrs(o => o.MaxNestingDepth = 16, ...)`, default 16; past it `Error.Unexpected` "BookRoom is nested more than 16 requests deep (BookRoom → Charge → … → BookRoom)." **A2:** in the console host, Ctrl+C while a command runs cancels it, shows "BookRoom was cancelled." (`Error.Cancelled`) and returns to the prompt; at an idle prompt the first Ctrl+C prints "Press Ctrl+C again to exit." and a second within 2 s exits with 0. Ctrl+C in a `-p` run cancels the line and exits 130 (new exit code, SIGINT's convention). In an `-r` client Ctrl+C stops waiting and exits 130; the remote line runs on in the app (a line that runs is never cut off) and its outcome still reaches the app's outputs and audit; cancelling remote lines is not in M5. Tests: an internal seam for Ctrl+C on both CI jobs; a `[Platform("Linux")]` test sends a real SIGINT to a `-p` run (130) and to the prompt twice (0); Windows' real Ctrl+C is an owner's manual check. **A5:** `app.Logging` is an `ILoggingBuilder` with no providers by default that also reads configuration's "Logging" section; `Commandeer.Console` takes `Microsoft.Extensions.Logging` 9.0.0. The booking sample adds `Microsoft.Extensions.Logging.Console` 9.0.0 with `LogToStandardErrorThreshold = Trace`, so logs go to stderr and stdout stays clean JSON, and its config.json sets `Logging:LogLevel:Default` to Warning. Decided before the M5 night run (2026-12-15) | A small core that apps extend on purpose: explicit behaviours, one validation package, no internals leaked to users, logs kept off stdout, and Ctrl+C that never loses the app by accident |
| D38 | C2: the behaviour's shape and composition | `IPipelineBehavior<TRequest, TResponse>.HandleAsync(request, Func<Task<Result<TResponse>>> next, cancellationToken)`, with `Order` a default interface member returning 0; equal orders run in registration order (a stable sort); until C4 Commandeer's own validators run before every behaviour and the dispatcher's existing catch covers a behaviour's exception; `AddCommandeerBehavior` refuses, at registration, a type that implements no `IPipelineBehavior<,>` and an open generic whose two type parameters are not the interface's own, in order. Decided overnight in C2 (2026-12-16) | `HandleAsync` follows the handlers' naming and a plain `Func` avoids a new public delegate type; registration order is what DI gives; D37 promises that a default-`Order` behaviour sees only valid requests; C3 owns exception handling; bad declarations fail at startup |
| D39 | C3: the exception behaviour's details | `ExceptionBehavior<TRequest, TResponse>` is internal, at `Order` -400, and `AddCommandeerCqrs` adds it with `TryAddEnumerable`, so calling it twice (Console's `AddCommandeer` calls it too) logs a fault once. It takes an optional `ILoggerFactory` (none registered: no entry, the reply keeps its id), category `Commandeer.Cqrs.ExceptionBehavior`, and logs "{RequestName} failed with an unexpected error (id {ErrorId})." at Error with the exception. The id is `RandomNumberGenerator.GetHexString(8, lowercase: true)`: short enough to read out, not guaranteed unique. "<Name> was cancelled." uses `typeof(TRequest).Name`, as "No handler is registered for <Name>." does. Until C4 Commandeer's validators and a behaviour's constructor run before the chain, so their exceptions reach the caller (the session's guard still makes them `Unexpected` in the console, `-p` and `-r`); a behaviour with `Order` below -400 runs outside and its own throw reaches the caller. Decided overnight in C3 (2026-12-16) | D37 fixes the reply, the level and the order but not the log text; a named `ErrorId` lets a structured log be searched by the id a user reports; registering a `NullLoggerFactory` would block an app's later `AddLogging` (`TryAdd`); cqrs never sees console names (params and cqrs do not reference each other); moving validation in C3 would take C4's work and change D38 |
| D40 | C4: the validation behaviour's details | `ValidationBehavior<TRequest, TResponse>` is internal, at `Order` -200, added with `TryAddEnumerable`; it takes `IServiceProvider` and resolves FluentValidation's `IValidator<TRequest>` inside `HandleAsync`, so a validator's constructor fault is inside `ExceptionBehavior`. Every validator runs, in registration order, and all failures come back in one `Error.Validation` whose message is their texts joined by one space and whose details are `(field, text)`, the field being `PropertyName` with the first letter of each dot-separated segment lower-cased (empty for a model-level rule); a rule's `Severity` is ignored. Scanned validators are transient and added with `TryAddEnumerable` (an app's later hand registration of the same class is a second descriptor); a handler already registered with the same class is skipped. Only the exact closed `IValidator<TRequest>` is resolved, so a validator for a base type does not run for a derived request. F6's constructor failure gets `ArgumentBinder.DisplayName(ParamName)` as its detail field, its message unchanged. The weather sample's validators moved too (`WeatherSample` takes FluentValidation 12.0.0); `AddReadingValidator`'s message is now the joined field sentences instead of "The reading is not valid.". Decided overnight in C4 (2026-12-16) | FluentValidation's messages are self-contained sentences and its own `ValidationResult.ToString()` joins them, so a one-rule validator keeps today's message (the web sample's problem text, the booking prompt); camelCase matches the console's parameters and the JSON output; resolving inside the call keeps C3's promise that a validator's exception is `Unexpected`; `AddCommandeer` calls `AddCommandeerCqrs`, so a second call must not double every failure; the framework never sets FluentValidation's global options |
| D41 | C5: the logging behaviour's details | `LoggingBehavior<TRequest, TResponse>` is internal, at `Order` -300, added with `TryAddEnumerable` (scoped) and taking an optional `ILoggerFactory` (none registered: no line), category `Commandeer.Cqrs.LoggingBehavior`. Its one line per request is "{RequestName} ended with {Outcome} in {DurationMs} ms.", `Outcome` being "Succeeded" or the error's code and `DurationMs` whole milliseconds from `Stopwatch`, written inside a scope with the same three values. The level follows `IsSuccess`: Information on success, Error for `Unexpected`, Warning for every other code, an app's own codes too. Only the code is logged, never the error's message. A fault or the caller's cancellation reaches it as an exception: it logs `Unexpected` or `Cancelled` with `ExceptionBehavior`'s filter, attaches no exception and rethrows with `throw;`; the line does not carry the reply's error id. `Commandeer.Asp.TestHost` sends its console logs to stderr; the WeatherWeb sample keeps the default console logger. Decided overnight in C5 (2026-12-16) | D37 fixes the levels and the scope's contents but not the text; the attach audit (D32) already says "Succeeded" and `DurationMs`; D12 makes every failed `Result` an expected failure; a message may quote a request's field (a validator's `{PropertyValue}`); an app's registered `TimeProvider` should not time the framework; the same registration reasons as D39 |
| D42 | C6: the events' details | `IEventHandler<in TEvent>` has `Task HandleAsync(TEvent @event, CancellationToken cancellationToken = default)` and `IEventCollector` has `void Raise(IEvent @event)` (null is `ArgumentNullException`). The collector is internal, scoped per request; `EventBehavior<TRequest, TResponse>` is internal at `Order` -100, added with `TryAddEnumerable`, and publishes only for commands and only when the result leaving the app's behaviours (`Order` >= -99) and the handler is a success. Events go out in raise order to the handlers of their exact runtime type in registration order, in the command's scope, with `CancellationToken.None`. A failing handler call is one Error entry, category `Commandeer.Cqrs.EventBehavior`, "{EventHandler} failed handling {EventName} raised by {RequestName}." with the exception, and the other handlers and events still run; handlers that cannot be resolved are reported the same way, with the generic interface's name, and that event's handlers are skipped. Raising from an event handler throws `InvalidOperationException` "B was raised while events were being published; raise events from a command handler.", logged as that handler's failure. The weather sample's `AddReading` raises `ReadingAdded`. Decided overnight in C6 (2026-12-16) | design 4.3 names the three types and `events.Raise(...)` and says a failing event handler "is reported but does not undo the command"; D37 puts `EventBehavior` at -100 outside the app's behaviours; design 4.2 says commands only; C4 chose exact types for validators; once a command has succeeded its change has happened, so a late Ctrl+C must not leave a projection behind; a queue of chained reactions risks endless loops and a silent drop hides a bug (C8 may revisit it for a nested command sent from an event handler) |
| D43 | C8: chaining's details | The three call-site methods live in the public static `ResultTaskExtensions` (Cqrs.Abstractions), one overload each: `BindAsync` takes `Func<T, Task<Result<TOut>>>`, `MapAsync` `Func<T, TOut>`, `Ensure` `Func<T, bool>` and an `Error`; null arguments throw at the call. `CqrsOptions` is one plain singleton instance (no `Microsoft.Extensions.Options`), configured in place by each `AddCommandeerCqrs(Action<CqrsOptions>, assemblies)` call; a negative `MaxNestingDepth` throws `ArgumentOutOfRangeException` there. The top-level request is not nested: with depth N it and N nested requests run and the next is refused before any behaviour runs, with `Unexpected` "X is nested more than N requests deep (A → B → … → X)." naming every request from the top-level one to the refused one; 0 refuses every nested request. A send whose caller's request has ended (left on a background task) or that goes through another container's dispatcher is top-level. Only the outermost command publishes: a command nested in a command (directly or through a query) hands its events to it, a nested command that fails (a failed result or an exception) drops its own even when the outer handler goes on, a query's events are never published, and a command sent from an event handler runs nested and publishes its own events once it succeeds (raising directly from an event handler stays refused). The collector keeps one segment per running request. Decided overnight in C8 (2026-12-16) | design 4.4 ("the caller's DI scope", events "together with the outer command's"); D20 (small); D37 (`MaxNestingDepth`, its default and message, the M5 packages); D42 (a failed command's and a query's events are not published, and the depth limit answers its worry about chained reactions); F27's rollback for the swallowed nested failure |
| D44 | A2: cancellation's details | The session (`CommandSession`) re-words a `Cancelled` outcome to "<command name> was cancelled." only when the caller's token is cancelled, so every host shows the command's name and a handler's own `Cancelled` failure keeps its message. `IInterruptSource` and `ConsoleInterruptSource` are internal, in Console; the source registers SIGINT and cancels the default termination only while a handler listens, so startup, embedded sessions and WinForms apps end on Ctrl+C as before. In the console host, presses while an already cancelled line runs are ignored (a handler that ignores its token is ended by closing the window); the 2 s window starts at the first idle press and a typed line resets it; two presses before the message is written leave without it; a new line is written before leaving. A `-p` run that a press reached exits 130 even if its line ended without honouring the token; a generic host's `-p` run does the same; the `-r` prompt exits 130 at the first press, with no two-press rule. On Windows a console `ReadLine` that returns null within 100 ms of a press is not the end of input. Real-signal tests use the test app `Commandeer.Cmd.TestApp`. Decided overnight in A2 (2026-12-16) | D37 (the prompt's and `-p`'s behaviour, 130, "never loses the app by accident"); plan row A2 ("Left by C3", "Ctrl+C reaches the console host through an internal seam"); D33 (Linux signal tests) |
| D45 | A5: logging setup's details | (Since N2 in App's `AppBuilder`, which `CommandeerApp` inherits, with the same behaviour, D50; `LoggingConfiguration` is internal to App.) `CommandeerApp.Logging` is a public `ILoggingBuilder` over `Services`; the constructor calls `Services.AddLogging()`, so every console app has an `ILoggerFactory`, with no provider until the app adds one, and an app's own `Services.AddLogging(...)` adds to the same factory (`TryAdd`). `Logging:LogLevel` in `app.Configuration` is read by Console itself (internal `LoggingConfiguration`, an `IConfigureOptions<LoggerFilterOptions>`) instead of taking `Microsoft.Extensions.Logging.Configuration`, which D37 does not list: `Default` is the rule without a category, other keys category prefixes, the longest prefix wins, level names compare ignoring case and the spaces around them, numbers are not levels (a config.json copied from a generic-host app that writes "2" fails at startup; decided by the owner 2026-12-16, F30: keep names only). The section is read when the options are built, so configuration added later counts; it is registered before the app's own filters, so `AddFilter` in code wins at the same category, as in a generic host. A value that is not a level throws `InvalidOperationException` ("Logging:LogLevel:Default is 'Loud', which is not a log level (...)", quoting the trimmed value, F30) when the app is built, in a `-p` run too, before the hooks' checks and `OnStart`. Provider sections (`Logging:Console:...`) are not read; an app sets provider options in code. Decided overnight (A5); the owner may prefer the configuration package, which would also read provider sections. |
| D46 | F26: a throwing logging provider | `LoggingBehavior` runs `next()` in its `try` and only records the outcome there, then writes the one line once, after the `try` for a result and before `throw;` in its two catches, through a guarded write in which `BeginScope`, the log call and the scope's disposal each sit in their own `try { } catch (Exception) { }`; `ExceptionBehavior`'s `LogError` for a fault is guarded the same way and the `Unexpected` reply with its id is returned either way. A provider's exception is swallowed: no retry, no fallback entry, no other channel, and the reply is what the pipeline produced without it; a provider whose `BeginScope` throws still gets the line. The scope's state is the internal sealed `RequestLogScope`, an `IReadOnlyList<KeyValuePair<string, object?>>` of `RequestName`, `Outcome`, `DurationMs` in that order, whose `ToString()` is "{RequestName} {Outcome} {DurationMs} ms" ("BookRoom NotFound 3 ms"). The line's text, levels, category and the scope's keys stay as D41 says. The guide names `Commandeer.Cqrs.LoggingBehavior`, not `Commandeer.Cqrs`, as the category to raise to Warning. Microsoft's `Logger.BeginScope` leaks the scopes it already opened on other providers when one provider throws; that is outside Commandeer. F27 applies the same rule to `EventBehavior`'s failure entry. Decided overnight in F26 (2026-12-16) | the plan row requires a provider throwing on the success line to leave the success reply; C3 and D37 make a fault's reply `Unexpected` with an id, which an exception escaping `ExceptionBehavior`'s catch would break; a broken logger has nowhere else to be reported; the simple console formatter prints a scope through `ToString()`, and a bare array prints its type name; raising the bare `Commandeer.Cqrs` category would also hide later Information entries of other `Commandeer.Cqrs.*` categories |
| D47 | F27: events across attempts, threads and registrations | Each call of the `next` a behaviour with `Order` above `BehaviorOrder.Event` receives is an attempt: the dispatcher's invoker wraps it in the internal `EventCollector.AttemptAsync`, which opens an attempt segment taking its kind (command or query) from the segment below; on a success the attempt's events move to the segment directly below it, on a failure or an exception they are dropped. `Complete` treats an attempt of a command as a collecting command, so a nested command's events in a failed attempt are dropped with it. A successful attempt followed by another call of `next()` keeps both attempts' events. The collector takes a lock around every member, so events raised from parallel tasks started in the handler's flow are all kept. `EventBehavior` checks per request, inside the pipeline, that the scope's `IEventCollector` is its own collector and otherwise throws `InvalidOperationException` "IEventCollector is registered by the app as MyCollector, so its events would never be published; remove that registration: AddCommandeerCqrs registers the collector.", which `ExceptionBehavior` turns into `Unexpected`. Its failure entry is guarded as D46 says and names the handler with C# generic syntax (`IEventHandler<A>`); D42's text, level and category stay. Costs and limits: every behaviour above -100 adds one attempt segment, one closure and a few uncontended lock calls per request even when nothing retries; the hand-over to the segment directly below assumes nothing else pushed a segment in between, so a concurrent send or a behaviour calling `next()` concurrently (hedging) is F28's. Decided overnight in F27 (2026-12-16) | the plan row asks that a retrying behaviour publish the successful attempt's events once, and D43 already drops a failed nested command's events; wrapping only the handler call would miss an attempt failed by an inner behaviour; a silent drop hides a bug (D42), and an app may register its collector after `AddCommandeerCqrs`, so the check cannot sit at registration or in a constructor (which would throw past `ExceptionBehavior`); a lock costs one uncontended monitor per call |
| D48 | F28: chaining's options, stray events and captured flows | `CqrsOptions.DefaultMaxNestingDepth` is `internal`, so `MaxNestingDepth` is the class's only public member. `AddCommandeerCqrs(configure, ...)` runs `configure` on a copy, checks it and only then copies `MaxNestingDepth` into the registered instance, so a caught `ArgumentOutOfRangeException` leaves the options as they were. The dispatcher's constructor throws `ArgumentOutOfRangeException` "CqrsOptions.MaxNestingDepth must be 0 or more." (parameter `options`) for a negative depth, covering an instance the app registered or changed itself; its `options` parameter stays optional (null means the defaults). A `CqrsOptions` registered by factory or type before `AddCommandeerCqrs` is refused there with `InvalidOperationException`. `EventCollector.Raise` with no open segment throws `InvalidOperationException` "A was raised outside a request's handler, where it would never be published; raise events from a command handler.": in an app behaviour outside `EventBehavior` of a top-level request `ExceptionBehavior` turns it into `Unexpected`, also when the behaviour raises after `next()` returned, so the reply is `Unexpected` though the command succeeded and its events went out (before F28 the event was dropped and the reply a success); in a nested request the caller's segment is still open, so the event goes out with the caller's. The dispatcher's root frame drops its provider when the top-level request ends, so a captured `ExecutionContext` keeps only the dispatcher, and a send from it is top-level. A send started on another task while the caller's request runs and a behaviour calling `next()` concurrently (hedging) are nested and documented as not supported, not detected; a send that reads the provider just before the root ends can still run against a scope being disposed (the old `Ended` race, unchanged). Decided overnight in F28 (2026-12-16) | the plan row ("refuse it or document it", "drop the reference when the root ends", "check in the dispatcher's constructor", "say in dispatcher-only.md that this is nested and not supported"); a silent drop hides a bug (D42); bad declarations fail at startup; D43 (nested requests share the caller's scope, `Task.WhenAll` not supported); D47 (attempts hand events to the segment directly below) |
| D49 | F29: a press that comes with the line, and a dispatcher letting cancellation through | In the console host an unanswered Ctrl+C press that arrives after `ReadLine` returned and before the line becomes the typed line cancels that line before its turn: it neither runs nor reaches a sink, no "Press Ctrl+C again to exit." is written for it and the prompt comes back (as for a press while a typed line waits); an answered idle press does not cancel the next line. The reads share one `WaitToReadAsync` task on the idle-press channel. `CommandSession` turns an `OperationCanceledException` from the dispatcher while the caller's token is cancelled into `Cancelled` "<Name> was cancelled." for every sink, so the prompt, `-p` (its JSON line before 130) and embedded sessions all show it; only a line cancelled before its request started still throws. A handler's own timeout stays `Unexpected`. Decided overnight in F29 (2026-12-16) | plan row F29; D44; `ICommandSession.ExecuteAsync`'s docs and embedding.md (`Cancelled` for a line cancelled while it runs) |
| D50 | M6: startup configuration (N2, P2, P8, P9) | **N2:** projects `Commandeer.App` and `Commandeer.App.Tests` (net8.0) in `Commandeer.sln` and `Commandeer.Ci.slnf`. The base builder is the public, unsealed `Commandeer.App.AppBuilder` (designed for inheritance): `Services`, `Configuration`, `Logging`, `Environment`, `Arguments<T>()`, `RequiredArgument(name)`, `AddSettingsFile(path, optional)`, `Options<T>(section)`, `OnStart(...)`, created alone with `AppBuilder.Create(args)`; Console's builder becomes `public sealed class CommandeerApp : AppBuilder` and `CommandeerApp.CreateBuilder(args)` is unchanged. An App-only tool ends with `await app.BuildAsync()`, which registers `IConfiguration` and options, runs P9's validators, then `OnStart`, and returns the `ServiceProvider`; `RunAsync`, `BuildSessionAsync` and `RunOrProcessAsync` take the same steps through it. `app.Logging` (A5, D45) moves into `AppBuilder` with the same behaviour. The binder's public part is `public static class Commandeer.App.ValueBinder` with `bool CanBind(Type type)`, `bool TryBind(string text, Type type, out object? value)` and `string TypeName(Type type)` ("whole number", "date or date range"); Console's internal `ArgumentBinder` keeps the command-line part (counts, usage) and calls it; P6 adds converters later, for example as an overload taking them. Packages of App: FluentValidation 12.0.0 (the version Cqrs has) and `Microsoft.Extensions.Configuration`, `.Configuration.CommandLine`, `.Configuration.Json`, `.Configuration.Binder`, `.Options`, `.Options.ConfigurationExtensions`, `.DependencyInjection` and `.Logging` 9.0.0; nothing else. `Commandeer.Architecture.Tests`: App's row allows only `Commandeer.Cqrs.Abstractions`; the Console, Cmd and Asp rows add `Commandeer.App`; a test that App does not reference Cqrs; `Only_cqrs_references_fluentvalidation` becomes "only Cqrs and App reference FluentValidation". **P2:** `Arguments<T>()` may be called once per builder. A parameter `BookingsFile` is `--bookingsFile`, matched ignoring case (no kebab-case). A key with `:` is configuration (P8), never an argument; Commandeer's own switches (`-p`, `-r`, `--script`, `--output`, ...) and `--environment` are left out as today; any other key the record lacks is unknown. A `bool` needs a value (`--verbose true`); no bare flags. A failure throws the public `Commandeer.App.StartupException` (`Problems`: every message; `Usage`: the usage line; `Message`: both), with every problem at once, as: `Startup arguments are not valid:` then one indented line each (`  --hotels is missing.`, `  'abc' is not a valid whole number for --nights.`, `  --colour is not an argument of this app.`), then `Usage: ConsoleBookingApp --hotels <hotels> --bookings <bookings> [--nights <nights>]` (the entry assembly's name; the parameter names as placeholders; optional ones in brackets). `RunOrProcessAsync` catches a `StartupException`, writes its message to stderr and returns 64; the booking `Main` catches one from `Arguments<T>()` the same way (stderr, 64). **P8:** `AppBuilder.Environment` (string) is `--environment`, else `DOTNET_ENVIRONMENT`, else `Production`. `AddSettingsFile(path, optional = false)` adds a JSON file (no reload on change) before the command line; a relative path resolves against `AppContext.BaseDirectory`, an absolute one is used as is; it returns the builder for chaining. `Options<T>(section)` returns Microsoft's `OptionsBuilder<T>` bound to the section; a missing section binds defaults and is not an error. The booking sample binds `UserInterfaceOptions` with `Options<T>`, its formatter takes `IOptions<UserInterfaceOptions>`, it loads `config.{app.Environment}.json` as optional, and `MyFirstClass`, `SecondOptions` and their config.json sections are removed. **P9:** validators are `IValidator<TArgs>` and `IValidator<TOptions>` from `Services` (the console app's assembly scan, or registered by hand with App alone), run in `BuildAsync` before `OnStart`; their messages are FluentValidation's, an options class's prefixed with its section (`UserInterface: ...`), and every failure throws the same `StartupException` with the usage line, so a `-p` run exits 64 whether arguments or settings are wrong. Settled in N2 (2026-12-16, overnight): N2 builds `Services`, `Configuration`, `Logging`, `RequiredArgument`, `OnStart`, `Create` and `BuildAsync`; the rest of the list above comes with P2, P8 and P9. `AppBuilder.OnStart` returns `AppBuilder` and `CommandeerApp` hides it with `new CommandeerApp OnStart(...)`. The internal `CommandeerSwitches` moves into App, so `AppBuilder.Create(args)` leaves Commandeer's switches out as Console did. `CommandeerApp`'s internal raw command line is `CommandLine`, so P2's `Arguments<T>()` does not clash with it. `ValueBinder.TryBind` does not trim and throws `ArgumentException` for a type `CanBind` refuses. `BuildAsync` builds once ("The app was already built: a builder builds once. Create another builder for another app."; `CommandeerApp` keeps its own message) and disposes the provider when a bad level or an `OnStart` action fails it. Console and Cmd build through an internal core of `AppBuilder`; a console app does not call `BuildAsync` itself, which would build without the commands and use up the one build. Settled in P2 (2026-12-16, overnight): problems are listed missing first, then badly typed, both in the record's parameter order, then unknown ones in command-line order; a record App cannot bind (not exactly one public constructor, a parameter `ValueBinder.CanBind` refuses) and a second `Arguments<T>()` call throw `InvalidOperationException` (declaration errors, not `StartupException`); an empty value counts as not given, as in `RequiredArgument`; keys are read as configuration's command-line source reads them, so a key binds exactly when configuration sees it; the usage line names the process when there is no entry assembly; the bound record is not registered in `Services`, and its usage line is kept in the internal `AppBuilder.ArgumentsUsage` for P9; `RunOrProcessAsync` catches a `StartupException` at the prompt and in a `-p` run (Cmd's only, not Asp's host overload). Because the booking app calls `Arguments<T>()` while it is configured, its startup arguments are checked before `RunOrProcessAsync` checks Commandeer's switches: a command line with both a misused switch and a bad argument exits 64 with the startup-arguments message. Settled in P8 (2026-12-16, overnight): the settings files live in one configuration source of Commandeer's own (the internal `SettingsFilesSource`), placed just before the command-line source when the builder starts; `AddSettingsFile` reads its file into that source's provider instead of inserting a source, because `ConfigurationManager` rebuilds every provider when its sources change and would forget values set through the indexer; a value set in code through `app.Configuration[...]` wins over files and the command line because the indexer writes to every provider and the files' provider takes a file's values only when the file is added, before any later indexer write; a source the app adds directly (`AddJsonFile`) still goes after the command line and wins; when the app removed the settings source, `AddSettingsFile` appends the file last as `AddJsonFile` would, so it wins over the command line and over values set in code before it, and reads it before adding its source, so a refused file leaves `Configuration.Sources` and the indexer's values as they were and a missing optional file adds no source (F31); a missing required file throws `FileNotFoundException` when `AddSettingsFile` is called, and a file with bad JSON throws `InvalidDataException` and adds nothing; files are read once and not reloaded, so their providers are not disposed (turning reload on would need that); `IConfiguration` is registered with `TryAdd`, so an app's own registration stays; an empty `--environment` or `DOTNET_ENVIRONMENT` counts as not set; the booking console reads `UserInterface` at configure time (its prompt, aliases and text output are set before the services are built) and hands its formatter `Options.Create` of it, while `Options<UserInterfaceOptions>` registers the same section for handlers; `config.dev.json` and `config.prod.json` stay as `{}` (with the default environment `Production` the sample looks for `config.Production.json`, so `config.prod.json` is loaded only with `--environment prod`; whether to rename it is the owner's; superseded in F33, which renamed them `config.Development.json` and `config.Production.json`). Settled in P9 (2026-12-16, overnight): `Arguments<T>()` keeps the bound record and `Options<T>` the classes it bound with their sections (once per class, the first section kept, so a class bound twice is validated once) in private fields, for the internal `StartupValidation`; validators are resolved in one scope of the built services, disposed after the checks (F32: a scoped validator or one taking a scoped service lives only for the validation, and a provider that validates scopes accepts it), and run with `ValidateAsync` in registration order after the logging-level check and before the console hooks' checks and `OnStart`, options read through `IOptions<T>.Value`; the record's messages come first and are not prefixed, then each options class's in the order `Options<T>` was called, prefixed with `<section>: `; a validator for a type not bound is not run; settings failures keep the heading `Startup arguments are not valid:` (whether they should get their own, such as `Startup settings are not valid:`, is the owner's: it needs a public change to `StartupException`); an app without a record gets the usage line `Usage: <app>`; a validator that throws is a fault, its exception comes out unchanged and the services are disposed; App resolves the validators itself and does not use Cqrs's `ValidationBehavior`. The booking console's `UserInterfaceOptionsValidator` (`CommandPrompt` not empty) replaces `BookingConsole.Configure`'s own `InvalidOperationException`, which ran while the app was configured and gave exit 1 before any validator. **Settled after the M6 night run (2026-12-16, F33):** a value that can't be converted for a class bound with `Options<T>` is a `StartupException` problem at `BuildAsync` (`Orders: 'abc' is not a valid whole number for PageSize.`), so `-p` exits 64; the booking sample's files are `config.Development.json` and `config.Production.json`; on `AddSettingsFile`'s fallback the values read once go in as an in-memory source; an abstract record is a declaration error at `Arguments<T>()`, a record constructor's own exception comes out unwrapped and an item without a key (`=x`) is reported as written; `AppBuilder`'s constructor is `internal`; only the properties the binder sets from a value (public setters, nested classes) are named, and a conversion failure in a collection or a non-public setter still comes out as Microsoft's `InvalidOperationException`; kept: startup arguments are checked before Commandeer's switches, and settings failures keep the heading `Startup arguments are not valid:`. Decided before the M6 night run (2026-12-16) | One base builder keeps a console app and an App-only tool on the same startup path, as design 2.2 promises; a static binder is enough until converters exist (P6). FluentValidation in App follows design 2.2's App row, so an App-only tool gets rules too. Exit 64 is D27's misuse code: scripts tell a bad start from a failing line or a crash. Settings next to the exe and `Environment` as a generic host reads it let a tool run from any folder and in any environment. |

### Open questions for the owner

1. Named arguments as `key=value` or `--key value`? (Recommendation: `key=value`, because it stays
   inside the `Name(...)` syntax.)
2. ~~Are single-command and script modes wanted in the first release?~~ Decided 2026-12-13: yes, as
   `-p` and `-r` (6.3, D16).
3. Plain-text output (6.5): own formatting, or a thin adapter over Spectre.Console? (Plan: own
   `PlainTextFormatter` in the core, Spectre as an optional add-on.)
4. Own line editing (history, completion), or leave it to the terminal?
5. Inline handlers (6.7): wanted, or does one way (records and handler classes) keep things simpler?
6. Add-on packages: in this repository, or separate ones?
7. Terminal window host: on an existing terminal UI library (Terminal.Gui), or a small own one?
   (Recommendation: Terminal.Gui in an add-on package, so the core keeps no third-party dependency.)
8. ~~Output delivery for embedded hosts: `IOutputSink` plus an event sink, or also
   `IObservable<SessionOutcome>`?~~ Decided 2026-12-14 (H3): sinks and the event sink (`EventSink`,
   `app.AddEventOutput()`); no observable, an adapter is a few lines in the app.
9. ~~One-line runs: one vocabulary for console apps and other apps?~~ Decided 2026-12-13: yes, `-p` and
   `-r` (D16).
10. ~~Product name and package prefix (2.2, D19)?~~ Decided 2026-12-14: **Commandeer**, with packages
    `Commandeer.*`. It replaces QuickConsole and the `Quick.*` prefix chosen the day before. Why: one name
    for the product and its packages; it says what the framework does (take command of an app, from a
    prompt, a script or another window) without tying it to consoles, which matters once ASP.NET and
    desktop apps are first-class hosts; and no package ID on nuget.org starts with it, so the prefix can be
    reserved, while `Quick.*` is used by other publishers (38 or more packages, among them
    `Quick.AspNetCore` and `Quick.Shell`). Known cost, accepted: inside our own code the namespace
    `Commandeer.Console` hides `System.Console`, so framework code writes `System.Console`. Before the first
    release (N6), trademarks, the GitHub organisation and domains are checked.
11. ~~Token sign-in for attach (6.13): in the first release, or after it?~~ Decided before the M3 night run
    (2026-12-14): **after it.** The pipe identity and mapping ship in the first release (R8, R9); tokens
    (R10) stay optional in M11 until a container or cloud user needs them. M3's JSON request only reserves a
    `token` field, refused until R10 (D31).
