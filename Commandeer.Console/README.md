# Commandeer

Commandeer gives text and attach access to CQRS handlers: the CQRS core underneath only makes things
easier, and the value is in the layers above it (structured console tools, automation with `-p`,
inspecting live apps with `-r`; see the design's
[positioning](../docs/commandeer-framework-design.md#positioning-where-the-value-is)). Today it is a
small framework for triggering CQRS handlers with text commands. It reads the startup
arguments and the command lines, turns `ListOrders(C42)` into a request object, handles `Help` and
`Exit`, and sends the request through the dispatcher. **The application decides what the user sees:**
today it displays each outcome in one class called the shell.

This README describes the framework **as it is today**. Where it is going (text commands inside any app,
driven from another window with `-r` and `-p`, ASP.NET as a host, JSON or your own formatters) is in the
[design](../docs/commandeer-framework-design.md#direction) and the
[implementation plan](../docs/commandeer-implementation-plan.md).

[samples/BookingApp](../samples/BookingApp) and [samples/Weather](../samples/Weather) are only samples that use the
framework.

> **Building an app?** The [user guide](../docs/user-guide/README.md) is the step-by-step version of
> section 2, with a page for each topic.

---

## 1. Approach

```
 Commandeer.Console   startup arguments → services → console host (prompt loop)
     │                 line  "Name(a, b, c)"  →  session  →  request record   (Help/Exit answered here)
     ▼
 Commandeer.Cqrs      new DI scope → behaviours: exceptions (-400), logging (-300), validation (-200), events (-100) → your handler → Result
     │
     ▼
 your outputs         the session passes each SessionOutcome (the C# result) to every attached IOutputSink;
                      AddTextOutput writes your IOutputFormatter's text
```

Commandeer has three segments that work together: **cqrs** (requests, handlers, dispatcher),
**params** (text into typed values) and **app** (builder, session, console host, outputs). See
[the design](../docs/commandeer-framework-design.md#2-the-three-segments); the state of the cqrs
segment is in [commandeer-cqrs.md](../docs/commandeer-cqrs.md).

| Project | Segment | Contains |
|---|---|---|
| `Commandeer.Cqrs.Abstractions` | shared | request and handler contracts, `IPipelineBehavior<TRequest, TResponse>`, `IEvent`, `IEventHandler<T>`, `IEventCollector`, `IDispatcher`, `Result`, `Error`, `Unit`, `DateRange`; no third-party dependency |
| `Commandeer.Cqrs` | cqrs | the dispatcher behind `ICommandDispatcher`, `IQueryDispatcher` and `IDispatcher`, handler, event handler and validator registration, `AddCommandeerBehavior`, the built-in exception, logging, validation and event behaviours; takes FluentValidation 12 for `AbstractValidator<T>`; nothing about consoles, usable on its own |
| `Commandeer.App` | app, params | startup without text commands (N2): `AppBuilder` (`Create(args)`, `Services`, `Configuration` with the command line, `Environment`, `AddSettingsFile`, `Options<T>` (P8), `Logging`, `Arguments<T>()` (P2), `RequiredArgument`, `OnStart`, `BuildAsync()`, which runs the startup validators (P9)), `StartupException` (P2, P9) and `ValueBinder`, text to a typed value; references Cqrs.Abstractions only, never Cqrs; never writes to the console |
| `Commandeer.Console` | app, params | `CommandeerApp` (an `AppBuilder` with text commands on top), `ICommandSession` (line in, `SessionOutcome` out), the console host (prompt loop), `IOutputSink`, `IOutputFormatter`, `TextSink`; the line parser, and the argument binder that converts through App's `ValueBinder`; never writes to the console |
| `Commandeer.Cmd` | app | running from another window, on top of Console: `app.RunOrProcessAsync()` with the `-p` runner, scripts and exit codes (plan A3); the attach pipe, `app.EnableAttach()` and `app.MapAttach<T>()` (R1); the `-r` client, `CommandeerAttach.TryRunClientAsync(args)` (R2), and its prompt with `-r` alone (R3); `CommandeerAttach.WithoutOwnArguments(args)` for an app that hands `args` to a host builder (R0). An app that never runs from another window takes no pipe or runner code |
| `Commandeer.Asp` | app | generic-host and ASP.NET hosting on top of Cmd and `Microsoft.Extensions.Hosting`, with no ASP.NET Core framework reference so workers can use it too (N4); `services.AddAttach()`, `host.MapAttach<T>()` and `host.RunOrProcessAsync(args)` for `-p` and the hosted attach pipe (R4); `host.MapAttach<T>().RequireAuthorization("Ops")` running the app's named policies through `Microsoft.AspNetCore.Authorization` (R9) |

Key design ideas:

* **Command/query split in the types.** A request is an `ICommand`, `ICommand<T>` or `IQuery<T>`.
* **Handlers contain only logic.** Parsing is the binder's job, rules belong to validators (FluentValidation's
  `AbstractValidator<T>`, every failure at once),
  display belongs to the app's formatter or output.
* **Commands come from types.** Names and aliases match ignoring case. Duplicate names, clashing
  aliases (also when they differ only by case), parameters that cannot be bound and requests without a
  handler fail at startup.
* **Failures are values.** Expected failures are a failed `Result` with an `Error`: a code, a message and
  optional per-field details (`ErrorDetail(Field, Message)`). Errors and results compare by value.
  Faults simply throw: the dispatcher turns them into an `Unexpected` error, and the session goes on.
  Handlers need no `try/catch`.

---

## 2. How to use it

### 2.1 Build the app

```csharp
var app = CommandeerApp.CreateBuilder(args);

var file = app.RequiredArgument("orders");          // --orders <file>; throws when missing

app.Services.AddSingleton<IOrderService>(_ => new OrderService(file));
app.Aliases["ListOrders"] = "lo";                   // optional

app.AddTextOutput(Console.Out, new OrderTextFormatter());   // what the user sees, see 2.3

await app.RunAsync();                               // requests and handlers come from the entry assembly
```

`app.Configuration` takes the app's own settings files, and `app.OnStart(...)` runs work such as
loading data before the first prompt.

### 2.2 Write a query and a command

```csharp
// ListOrders(customerId): the name is the type name without "Query" or "Command"
public record ListOrdersQuery(string CustomerId) : IQuery<OrderList>;

public class ListOrdersQueryHandler(IOrderService orders) : IQueryHandler<ListOrdersQuery, OrderList>
{
    public Task<Result<OrderList>> HandleAsync(ListOrdersQuery query, CancellationToken ct = default)
        => orders.GetByCustomerAsync(query.CustomerId, ct);
}

[ConsoleCommand(Aliases = ["cancel"])]
public record CancelOrderCommand(int OrderId) : ICommand;

public sealed class CancelOrderValidator : AbstractValidator<CancelOrderCommand>   // using FluentValidation;
{
    public CancelOrderValidator()
        => RuleFor(c => c.OrderId).GreaterThan(0).WithMessage("orderId must be positive.");
}

public class CancelOrderCommandHandler(IOrderService orders) : ICommandHandler<CancelOrderCommand>
{
    public async Task<Result<Unit>> HandleAsync(CancelOrderCommand command, CancellationToken ct = default)
        => await orders.TryCancelAsync(command.OrderId, ct)
            ? Unit.Value
            : Error.NotFound("No such order");
}
```

Command parameters can be `string`, enums, any `IParsable<T>` type (`int`, `decimal`, `DateOnly`,
`Guid`, `DateRange`, your own), their nullable forms, and may have default values.
`[ConsoleCommand]` can set the name, aliases and usage text.

A handler **returns** expected failures (`Error.NotFound`, `Error.Validation`, ...) and lets anything
else **throw**; the dispatcher catches it and returns `Error.Unexpected`. Catch inside a handler only to
turn one specific exception into a meaningful error.

### 2.3 Attach outputs

Each line's result stays a C# object until an output takes it: the session passes every
`SessionOutcome` (line, kind, request, `Result<object>` with the handler's value) to each output the app
attached, in order. Text is one choice: a `TextSink` writes what the app's `IOutputFormatter` makes of an
outcome.

```csharp
app.AddTextOutput(Console.Out, new OrderTextFormatter());   // the app's own text on the console
app.AddOutput(new AuditSink());                             // any IOutputSink: a form, a log, a test
app.Console.Prompt = "> ";                                  // written before each line is read

sealed class OrderTextFormatter : IOutputFormatter
{
    public string Format(SessionOutcome outcome) => outcome.Kind switch
    {
        OutcomeKind.Exit => "Bye",
        _ when outcome.Result.IsFailure => outcome.Result.Error.ToString(),
        OutcomeKind.Help => string.Join(Environment.NewLine,
            ((IReadOnlyList<CommandInfo>)outcome.Result.Value).Select(c => c.Usage)),
        _ => (outcome.Request, outcome.Result.Value) switch
        {
            (_, OrderList list)     => string.Join(Environment.NewLine, list.Orders),
            (CancelOrderCommand, _) => "Cancelled",
            (_, var value)          => value.ToString() ?? "",
        },
    };
}
```

A `ParseError` outcome is a line that did not become a request: `ConsoleCommands.InvalidFormatCode`,
`ConsoleCommands.UnknownCommandCode` (names the command and, for a likely typo, suggests the closest name
or alias with its usage: `Command 'Serch' not found. Did you mean Search? Usage: Search(hotelId,
daysAhead, roomType)`), `Error.ParseCode` (wrong arguments, with the usage line) or
`Error.ValidationCode` when the request's constructor throws an `ArgumentException` (the parameter and the
usage line are named, and the parameter is the error's one detail field). `Help()`'s value is the command
list; `Exit()` and the end of input give an exit outcome. An output that throws gets the outcome again as
`Unexpected`, without the request; the others go on. An app with no output attached writes each outcome as one
JSON line (`JsonFormatter`) to `app.Console.Output`;
`app.AddJsonOutput(writer)` writes the same JSON anywhere, next to other outputs.

**Adding a request** is a record (a `record` class or a `record struct`) and a handler, plus a line
in the formatter if the default text is not enough.

### 2.4 At the prompt

| Input | Meaning |
|---|---|
| `ListOrders(C42)` | parameters are split on `,` and trimmed |
| `CancelOrder( 7 )` | spaces around the name and parameters are allowed |
| `Ping()` | parentheses are required even without parameters |
| `listorders(C42)` | names and aliases match ignoring case |
| `Help()` | an outcome whose value is the command list |
| `Exit()` or the end of input | leaves the app (`Exit()` also closes the session) |
| Ctrl+C while a line runs | cancels it: "ListOrders was cancelled." and the prompt again |
| Ctrl+C twice within 2 s at an idle prompt | leaves the app with 0; the first press writes "Press Ctrl+C again to exit." |
| an empty or blank line | shows the prompt again; no output gets it |

### 2.5 Testing

Handlers and validators are plain classes. To test what the user sees, set `app.Input` to a
`StringReader` and attach the formatter to a `StringWriter` (`app.AddTextOutput(writer, formatter)`), as in
`samples/BookingApp/ConsoleBookingAppTest/BookingTextFormatterTests.cs`; or attach a sink that keeps the
outcomes. To run lines one by one, build the session without a prompt (2.6).

### 2.6 Inside your own app

A form, a service or a test hosts the session itself instead of the prompt loop:

```csharp
var output = app.AddEventOutput();                              // an EventSink: Written for every outcome
output.Written += outcome => log.Items.Add(outcome.Line);       // called on the caller's (UI) thread
await using var session = await app.BuildSessionAsync();       // services and OnStart; no console

if (!session.IsClosed) await session.ExecuteAsync(input.Text);
```

An app with its own container registers the same setup with `services.AddCommandeer(assemblies)` and
creates sessions with `ICommandSessionFactory.CreateSession(outputs)`. One line runs at a time per session;
outputs run on the context `ExecuteAsync` was called from. Disposing a session closes it without an exit
outcome; one from `BuildSessionAsync` also disposes its services. See
[the user guide](../docs/user-guide/embedding.md).

### 2.7 From the command line (`-p`)

With `Commandeer.Cmd` referenced, end `Main` with `return await app.RunOrProcessAsync();` instead of
`await app.RunAsync();`. Without `-p` the prompt opens as before; with it, the lines run in this process
and the app exits with a code:

```powershell
app --orders o.json -p "ListOrders(C42)"
echo $LASTEXITCODE        # 0 success, 1 failed result, 2 parse error, 70 unexpected, 130 stopped with Ctrl+C
app --orders o.json -p "ListOrders(C42)" -p "CancelOrder(1001)"     # in order, stop at the first failure
app --orders o.json -p --script orders.cmdr --continue                # every line; the first failure's code
(app --orders o.json -p "ListOrders(C42)" --output json | ConvertFrom-Json).value   # JSON in place of the app's text
app --orders o.json -p
echo $LASTEXITCODE        # 64: misused switches, message on stderr, nothing built
app --orders o.json --script=orders.cmdr   # 64: "--script takes its value after a space: write '--script ...'"
```

Scripts skip blank lines and lines starting with `#`; `Exit()` ends the whole run, later `-p` items included. The
outcomes go to the attached outputs without a prompt; with none attached, one JSON line per line other than `Exit()`,
and no exit outcome. `--output json` puts those same JSON lines in place of the app's text outputs on the console
(`app.Console.Output` or `Console.Out`, matched by writer), keeps its other outputs (files, `Console.Error`, custom
sinks) and leaves the exit codes as they are. Commandeer's switches take their value after a space: one written with `=`
(`--output=json`) is misuse (64) with a hint that shows the form to write. `RunMode` (`Prompt`, `Process`, `Embedded`)
in the services tells `OnStart` how the app was started, so a banner stays out of `-p` runs.
See [the user guide](../docs/user-guide/runs-and-scripts.md).

### 2.8 Attaching from another window

```csharp
app.EnableAttach();                       // a local pipe commandeer.<app>.<pid> (a socket on Linux), own account only
app.MapAttach<ListOrdersQuery>();         // nothing is reachable until mapped; or MapAttachQueries(), MapAttachAll()
app.MapAttach<ReindexCommand>().Require(c => c.IsInRole("ops"));   // a check of the caller read from the pipe
```

While the prompt is open or a session from `BuildSessionAsync` lives, a process of the same user sends
`{"line":"ListOrders(C42)"}` and gets one JSON line back. The line runs through the app's own session (one at a time, on
the context the session was built on, the app's outputs see it); an unmapped one is refused like an unknown command;
`Exit()` ends that client only. A `-p` run opens no pipe, and `Commandeer:Attach:Enabled = false` in `app.Configuration`
switches it off. Every caller is read from the pipe itself (Windows identity, Linux uid and groups); an anonymous one,
or one failing a mapping's checks (`Require`, `AttachChecks.SameUser`), gets `Forbidden`, and handlers see the caller
through `ICaller`. Requests are limited in size and time (`AttachOptions.MaxLineLength`, `LineTimeout`, `IdleTimeout`),
and `AttachOptions.OperatorsGroup` admits a group besides the app's account to the pipe (`-r` trusts only its own
account's pipes, so a member names the app's account with `-r "Line()" --app-account <account>` or
`AttachOptions.AppAccount` when the app runs under another one). Every attempt, refused ones included, is audited
through the app's `ILogger` (category `Commandeer.Attach`, with the caller). See [the security
page](../docs/user-guide/security.md).

From a terminal, `app -r "line"` sends lines to the running instance when `Main` starts with the client line:

```csharp
if (await CommandeerAttach.TryRunClientAsync(args)) return;   // -r: send, print the JSON replies, set the exit code
```

```powershell
app -r "ListOrders(C42)" -r "Reload()"    # in order, one connection; the JSON reply of each on stdout
app -r --script checks.cmdr --continue    # as -p: blank and # lines skipped, Exit() ends it
app -r "Help()" --pid 4711                # one of several instances
echo $LASTEXITCODE                        # 0, 1, 2, 70 as for -p; 70 when none listens, 64 when several and no --pid
```

The app is not built a second time. In a `Main` that returns an `int`, return `Environment.ExitCode` there. See [the user guide](../docs/user-guide/attach.md).

An app that hands `args` to another builder (a generic host's or ASP.NET's `CreateBuilder`) passes
`CommandeerAttach.WithoutOwnArguments(args)`: that builder's command-line configuration would read `--pid 42` as a
stray key, let `--continue` swallow the next argument and throw for `-p=A()` (R0).

A generic-host or ASP.NET app (the `Commandeer.Asp` package) registers Commandeer in its own container and ends with
`RunOrProcessAsync` on the host (R4):

```csharp
var builder = Host.CreateApplicationBuilder(CommandeerAttach.WithoutOwnArguments(args));
builder.Services.AddCommandeer(typeof(PendingOrdersQuery).Assembly).AddAttach();   // the pipe as a hosted service
var host = builder.Build();
host.MapAttach<PendingOrdersQuery>();
await host.RunOrProcessAsync(args);   // -p: runs with the host's services, host not started; else host.RunAsync()
```

`-p` sets `Environment.ExitCode` too, the pipe listens after `ApplicationStarted` and stops with the host, and the
outputs are the `IOutputSink` services of the container. A host's mapping also takes the app's named authorization
policies, `host.MapAttach<PendingOrdersQuery>().RequireAuthorization("Support")` (R9): every policy must pass, a
caller who fails one gets `Forbidden`, a policy name nobody registered stops the app at startup, and a
`RequireAuthorization`, `MapAttach*()` or `Require(...)` made after that startup check throws at the call (F20,
F23). See [the user guide](../docs/user-guide/hosting.md).

---

## 3. Current status (December 2026)

Builds on .NET 8 and all tests pass. The sample app works end to end: its smoke script runs as a `-p` script
in a test (S6), and a second terminal drives the running booking console (S6) and the weather desktop window
(D4) with `-r`.

| Area | State |
|---|---|
| Line parser `Name(a, b)` | ✅ positional arguments only; no quoted values |
| Command registry, argument binder, aliases | ✅ works |
| Requests, handlers, dispatcher, validators | ✅ works; a command without a handler stops `RunAsync`, `BuildSessionAsync` and `AddCommandeer` at startup |
| Command and query dispatch | ✅ `ICommandDispatcher` and `IQueryDispatcher` next to the general `IDispatcher`, one instance |
| API docs | ✅ XML docs on every public member, generated with the build |
| Package graph | ✅ projects named after their packages; `Commandeer.Architecture.Tests` checks that each assembly references only those below it (design 2.2), `Commandeer.App` (N2) only Cqrs.Abstractions (never Cqrs), `Commandeer.Cmd` (N3) only Console and below, `Commandeer.Asp` (N4) only Cmd and below, that no framework package pulls in the ASP.NET Core shared framework, and that Console has no pipe code |
| Errors | ✅ codes `Parse`, `Validation`, `NotFound`, `Conflict`, `Forbidden`, `Cancelled`, `Unexpected`; optional per-field details; errors, results and `SessionOutcome`s compare by value (a result's value with its own `Equals`) |
| Pipeline behaviours, logging, events | ✅ an app's own `IPipelineBehavior<TRequest, TResponse>` around every handler, registered with `AddCommandeerBehavior<T>()` or `AddCommandeerBehavior(typeof(T<,>))` (never scanned), in ascending `Order`, scoped per request (C2); the built-in `ExceptionBehavior` at -400 turns a fault into `Unexpected` "An unexpected error occurred (id …)." and logs the exception under that id, and the caller's cancellation into `Cancelled` (C3); the built-in `ValidationBehavior` at -200 runs every FluentValidation validator found by the scan (sync or async rules, DI services from the request's scope) and returns all failures in one `Validation` error with a camelCase field per detail (C4); the built-in `LoggingBehavior` at -300 logs one line per request through the app's `ILoggerFactory`, "BookRoom ended with NotFound in 3 ms.", at Information on success, Warning for an expected failure and Error for `Unexpected`, never with the request's fields (C5); a command handler raises events through `IEventCollector`, and the built-in `EventBehavior` at -100 publishes them in raise order to every scanned `IEventHandler<T>` of their exact type once the command's result leaving the app's behaviours is a success, in the command's scope with `CancellationToken.None`; a failed command or a query publishes nothing, and a throwing event handler is logged under `Commandeer.Cqrs.EventBehavior` without undoing the command (C6); ✅ chaining in code (C8): `BindAsync`, `MapAsync` and `Ensure` on `Task<Result<T>>`, and a request sent from inside a handler running in the caller's scope through every behaviour, its events waiting for the outer command, refused past `CqrsOptions.MaxNestingDepth` (16) with an `Unexpected` failure naming the chain; ✅ `app.Logging` (A5): an `ILoggingBuilder` with no providers by default, its levels also read from `Logging:LogLevel` in `app.Configuration` when the app is built (a bad level stops it before `OnStart`), a filter in code winning over configuration at the same category |
| Outputs | ✅ any number of `IOutputSink`s get every outcome as the C# object, in order; `AddTextOutput` with the app's own `IOutputFormatter`; a throwing output gets `Unexpected` and the others go on; prompt from `app.Console.Prompt`; built-in JSON (`JsonFormatter`, `AddJsonOutput`), the default when no output is attached |
| Embedding | ✅ `app.BuildSessionAsync()` and `app.AddEventOutput()` for a form or service; `services.AddCommandeer(assemblies)` (and `AddCommandeer(aliases, assemblies)`, R4) and `ICommandSessionFactory` in any container, the same registration `RunAsync` uses; one line at a time, outputs on the caller's context |
| Runs from the command line | ✅ `app.RunOrProcessAsync()` (Cmd): `-p "line"` (repeatable), `-p --script file`, `--continue`, `--output json` (JSON in place of the console text, A9); exit codes 0, 1, 2, 70 from each outcome, 64 for misused switches (`--pid` without `-r` included) and for a `StartupException` while the app starts, its message on stderr (P2); `RunMode` in the services; ✅ `-r "line"` (repeatable), `-r --script file`, `--pid` against the running app (`CommandeerAttach.TryRunClientAsync`, R2); ✅ `--timeout <seconds>` per reply (60 s by default, `0` for none), its own message for a busy instance, scripts read whole while the switches are checked (an unreadable one is 64), `--continue` keeping the first failure's code when the connection closes (F12); ✅ `-r` alone, a prompt `<app>[<pid>]> ` that drives it until `Exit()` or the end of input, reconnecting quietly when the app closed an idle connection (R3); `Exit()` after an idle close ends it with 0 at once, a WinExe app reads the console's input only for the prompt, and misused switches are named left to right (F13); ✅ a switch written with `=` (`--script=f.cmdr`) gives 64 with a hint for `-p` and `-r` (F16); ✅ `--app-account <name>` (or `AttachOptions.AppAccount`) for an app under another account: its pipe is trusted too, the pid check stays, an unknown name is 64, and on Linux that account's `/tmp/commandeer-<uid>/` is listed (R11); a group or a blank switch is 64, a blank option is none (F21) |
| Attach pipe | ✅ `app.EnableAttach()` with `AttachOptions.AppName`, `MapAttach<T>()`, `MapAttachQueries()`, `MapAttachAll()` (Cmd, R1): a named pipe with an ACL for the user on Windows, a 0600 socket on Linux, open with the prompt or an embedded session, never for `-p`; remote lines through the session on its captured context, unmapped ones refused, empty ones refused with the connection kept, a leading UTF-8 BOM skipped, a bad `AppName` stopping the app before `OnStart`, audit through `ILogger`; the `-r` client finds the instance by app name (or `--pid`) without building the app; ✅ caller identity and audit (R8): the caller read from the pipe (`WindowsPrincipal`, Linux uid and group names as roles) and given to handlers as `ICaller`, anonymous callers refused, `MapAttach*().Require(...)` and `AttachChecks.SameUser` (`Forbidden` for a failed check), `AttachOptions.OperatorsGroup` (ACL, socket group), limits of 64 KiB, 10 s per request and 10 min idle, a `token` field refused, every attempt audited with its caller, a failing listener backing off, and the `-r` client sending nothing to a pipe its instance does not hold for this user; ✅ a line still running when the app stops keeps its caller until it ends, audited `Failed` (F18); ✅ `CommandeerAttach.WithoutOwnArguments(args)` keeps Commandeer's switches out of a host builder's configuration (R0); ✅ generic-host and ASP.NET apps (Asp, R4): `AddCommandeer(...).AddAttach()`, `host.MapAttach*()`, `host.RunOrProcessAsync(args)` running `-p` with the host's container without starting it (and setting `Environment.ExitCode`), the pipe as a hosted service listening after `ApplicationStarted` and stopping with the host as F18 says, outputs from the container's `IOutputSink`s; ✅ a pipe that cannot listen stops the host and `RunOrProcessAsync` throws its `IOException`, a line outliving the shutdown timeout is logged and the stop returns, and `ICaller` in a host comes from `AddAttach()` (F19); ✅ the app's named authorization policies on a host's mapping, `RequireAuthorization(...)` (Asp, R9): every policy must pass, a refusal is `Forbidden` and audited `Refused`, an unknown policy name stops `RunOrProcessAsync` and the host's start; ✅ policies awaited without holding a thread, a late `RequireAuthorization` throwing at the call, nested request types named as written (F20); ✅ arrays and pointers of nested types named as written in Asp and Cmd, a remote `Help()` bounded by `LineTimeout` when a policy never completes, and a host's late `MapAttach*()` or `Require(...)` throwing at the call (F23); ✅ a remote line's own checks bounded by `LineTimeout` (an unfinished one is `Forbidden`, the connection kept open), a console app's late `MapAttach*()` or `Require(...)` throwing at the call, a host's `RequireAuthorization` racing the start leaving no name, and `-r --pid` skipping another user's pipe found by name (F25); ❌ tokens (R10) not yet |
| Cancellation | ✅ the token reaches the handler and the caller's own cancellation comes back as `Error.Cancelled` (C3), which a session words with the command's name, "BookRoom was cancelled."; Ctrl+C at the prompt cancels the running line and returns to the prompt, and twice within 2 s at an idle prompt leaves with 0; Ctrl+C stops a `-p` run (even with `--continue`) and an `-r` client with exit code 130, while a remote line runs on in the app (A2) |

### Changed (December 2026)

* Startup configuration fixes (F33): a value that can't be converted for a class bound with `app.Options<T>(section)`
  (`--Orders:PageSize abc`) is a problem in the `StartupException` at build time, with or without a validator
  (`Orders: 'abc' is not a valid whole number for PageSize.`), so a `-p` run exits 64; an abstract startup-argument
  record is an `InvalidOperationException` at `Arguments<T>()`, a record constructor's own exception comes out
  unwrapped, and an item such as `=x` is reported as written; `AddSettingsFile` on the fallback reads its file once;
  `AppBuilder`'s constructor is `internal`; the booking sample's settings files are `config.Development.json` and
  `config.Production.json`.

* Startup validators in a scope (F32): the validators run when the app is built are resolved in one scope of their
  own, disposed before any `OnStart` work, as Cqrs's validation behaviour does per request, so a validator may be
  scoped or take a scoped service such as a `DbContext`, and a provider that validates scopes accepts it.

* Settings files on the fallback (F31): when an app removed Commandeer's settings source from
  `app.Configuration.Sources`, `app.AddSettingsFile` still adds the file last, after the command line, as
  `AddJsonFile` would, and now a file refused there (missing or not valid JSON) changes nothing: values set through
  `app.Configuration[...]` stay.

* Startup-argument validation (P9, design D50): an `AbstractValidator<T>` for the record bound with
  `app.Arguments<T>()`, or for an options class bound with `app.Options<T>(section)`, runs when the app is built,
  before any `OnStart` work, in `BuildAsync` and in every console build. Every refused value comes in one
  `StartupException` with the usage line, the record's messages first and then each options class's prefixed with
  its section, so a `-p` run exits 64. A console app's scan registers the validators; with App alone they are
  registered by hand. The booking console's `UserInterfaceOptionsValidator` replaces its own empty-prompt check.
  The console host also no longer answers a Ctrl+C press that a line already took (a race behind F29's flaky
  test, found in P9's gate): an idle prompt's wait that finds no press left goes back to waiting.

* Configuration in DI (P8, design D50): `app.Configuration` holds the command line, so `--Section:Key value` is a
  setting; `app.AddSettingsFile(path, optional)` adds a JSON file found next to the app and keeps it before the
  command line, which overrides it; `app.Options<T>(section)` binds a section for `IOptions<T>` (a missing one keeps
  the defaults); the build registers `IConfiguration`; `app.Environment` is `--environment`, else
  `DOTNET_ENVIRONMENT`, else `Production`. The booking console loads `config.json` and `config.{environment}.json`
  this way, binds `UserInterfaceOptions` with `Options<T>`, and its sample-only option classes are gone.

* Startup-argument records (P2, design D50): `app.Arguments<T>()` on `AppBuilder` (so on `CommandeerApp` too) binds
  `--name value` to a record's constructor parameters with `ValueBinder`, names ignoring case (`BookingsFile` is
  `--bookingsFile`), a parameter with a default optional, a `bool` with a value; `:` keys, `--environment` and
  Commandeer's switches are not unknown. Missing, badly typed and unknown arguments throw one public
  `StartupException` (`Problems`, `Usage`) with every problem and a usage line built from the record;
  `RunOrProcessAsync` turns it into exit code 64 with the message on stderr. The booking console reads
  `BookingArgs` this way and exits 64 when `--hotels` is missing.

* The App package (N2, design D50): `Commandeer.App` holds `AppBuilder`, the startup half of the builder
  (`AppBuilder.Create(args)`, `Services`, `Configuration`, `Logging`, `RequiredArgument`, `OnStart`, and
  `await app.BuildAsync()` for a tool without text commands), and `ValueBinder`, the public text-to-value binder
  (`CanBind`, `TryBind`, `TypeName`) that Console's command lines now convert through. `CommandeerApp` is an
  `AppBuilder` with text commands on top; its API, its messages and what a command line binds are unchanged.
  Logging setup (D45) moved into App with it.

* Logging setup (A5, design D37, D45): `app.Logging` is an `ILoggingBuilder` over `app.Services`, so a console app adds its
  log providers there, `app.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace)` for stderr; with
  none added nothing is written. A `CommandeerApp` now always has an `ILoggerFactory` (`Commandeer.Console` takes
  `Microsoft.Extensions.Logging` 9.0.0), and `Services.AddLogging(...)` configures the same one. Levels come from code
  (`AddFilter`, which wins at the same category) or from `Logging:LogLevel` in `app.Configuration`, read when the app
  is built: `Default` for every category, other keys for the categories they start, names ignoring case. A value that
  is not a level stops `RunAsync`, `BuildSessionAsync` and a `-p` run with an `InvalidOperationException` before `OnStart`.
  Provider sections such as `Logging:Console` are not read. The booking sample logs its warnings to stderr. Since F30
  the message quotes the value without the spaces around it, and a number such as "2", which a generic host accepts,
  is refused on purpose (names only).

* Ctrl+C (A2, design D37): at the prompt it cancels the running line, whose outputs show `Cancelled` "BookRoom was
  cancelled.", and the prompt comes back; at an idle prompt the first press writes "Press Ctrl+C again to exit." and a
  second within 2 s closes the session and leaves with 0. A `-p` run stopped with Ctrl+C runs no further line, even
  with `--continue`, still closes the session and exits with the new code 130, as does a generic host's `-p` run; an
  `-r` client (lines or prompt) stops waiting and exits 130 while its line runs on in the app. A session now words the
  caller's cancellation with the command's name ("Note was cancelled.", not "NoteCommand was cancelled.") for every
  host; a `Cancelled` failure a handler returns itself keeps its message. A handler honours Ctrl+C by passing its
  token on. Since F29 a press that lands as Enter is pressed cancels that line instead of being lost, a dispatcher
  that lets the caller's cancellation through still gives `Cancelled` (so a `-p` JSON run writes the line before
  130), and the guide says that after the first press a handler ignoring its token cannot be ended with Ctrl+C.

* Requests chain in code (C8, design 4.4): `await commands.SendAsync(a).BindAsync(id => queries.QueryAsync(new
  B(id)))` stops at the first failure, with `MapAsync` and `Ensure` beside it. A handler may also send a request
  itself: it runs in the caller's DI scope, so both share scoped services, behaviours and validators run for it, and
  a nested command's events are published with the outer command's once that one succeeds (a nested command that
  fails drops its own). Past `CqrsOptions.MaxNestingDepth` (16 by default, set with
  `AddCommandeerCqrs(o => o.MaxNestingDepth = 8, assemblies)`) a nested request is refused with `Unexpected` "X is
  nested more than 16 requests deep (A → … → X).". A command sent from an event handler now runs and publishes its
  own events; raising directly from an event handler is still refused. Since F28 a negative depth leaves the options
  unchanged and an app's own negative instance stops the dispatcher, `CqrsOptions` registered by factory or type is
  refused, `Raise` outside a request's handler throws instead of dropping the event, and a flow that captured a
  request's context no longer keeps its scope alive; sends on another task while the caller runs, and a behaviour
  calling `next()` concurrently, are documented as not supported.

* Commands can announce what happened (C6, design 4.3, D37): a command handler takes `IEventCollector` and calls
  `events.Raise(new RoomBooked(...))` with a record that implements `IEvent`; once the command has succeeded and its
  result has passed the app's behaviours, the built-in `EventBehavior` at `Order` -100 publishes the events in raise
  order to every `IEventHandler<T>` the scan found for their exact type, in registration order, in the command's DI
  scope and with `CancellationToken.None`. A failed command and a query publish nothing; an event handler that
  throws is logged at Error, category `Commandeer.Cqrs.EventBehavior`, and the command still succeeds; raising from
  an event handler is refused. The weather sample's `AddReading` raises `ReadingAdded`.

* Each request is logged (C5, design D37): with an `ILoggerFactory` registered, the built-in `LoggingBehavior` at
  `Order` -300 writes one line per request, category `Commandeer.Cqrs.LoggingBehavior`, "{RequestName} ended with
  {Outcome} in {DurationMs} ms.", at Information on success, Warning for an expected failure and Error for
  `Unexpected`; never the request's fields or the error's message. A fault now gives two Error entries: this line
  and `ExceptionBehavior`'s, which carries the exception. A generic host's default console logger writes the line
  to stdout, also during `-p`: send it to stderr as the hosting guide shows if a script parses stdout.

* Validators are FluentValidation's (C4, design D14, D37): Commandeer's own `IValidator<T>` is gone; write a
  request's rules as an `AbstractValidator<T>` (`FluentValidation` 12 comes with `Commandeer.Cqrs`). The scan finds
  them as before, and the built-in `ValidationBehavior` at `Order` -200 runs every one of them, so an invalid request
  gives every failure at once: one `Validation` error whose message joins the failures' texts and whose details name
  each field in camelCase (`hotelId`, `stay.to`). Validators may have async rules and take services from the
  request's scope. Validation now runs inside `ExceptionBehavior`, so a validator that throws gives `Unexpected`,
  and an app behaviour below -200 sees invalid requests. A request constructor's `ArgumentException` that names its
  parameter now carries that parameter as the `Validation` error's detail field; the message is unchanged.
  Calling `AddCommandeerCqrs` again with the same assembly no longer throws "Two handlers".

* Faults no longer show their message (C3, design D37): a handler or behaviour that throws gives `Unexpected` "An
  unexpected error occurred (id 3f2a9c1b)." and the built-in `ExceptionBehavior` logs the full exception at Error
  under the same id (`ErrorId`) through the app's `ILoggerFactory`. A request whose caller's token is cancelled
  while it runs comes back as `Cancelled` "<Name> was cancelled." (the request type's name) instead of throwing
  `OperationCanceledException`, so a cancelled `-p`, `-r` or console line gives a `Cancelled` outcome (exit 1 for
  `-p`) that reaches the outputs. A handler's own timeout stays `Unexpected`. An app behaviour with `Order` -401 or
  lower runs outside it and handles its own exceptions.

* A remote line's own checks share its `LineTimeout` (F25, design D36): a `Require(...)`, `RequireAsync(...)` or
  `RequireAuthorization(...)` check still running when the line's `LineTimeout` (from its first byte) runs out refuses
  the line with `Forbidden` "The check for <Name> did not finish within LineTimeout." (exit 1, audited `Refused`), and
  the connection stays open for the next line; the check itself is not cancelled. A console app's `MapAttach*()` or
  `.Require(...)` after it started (the prompt or `BuildSessionAsync`) throws `InvalidOperationException` ("MapAttach
  must be called before the app runs: the mappings are checked when RunAsync or RunOrProcessAsync begins (...).")
  and adds nothing, as a host's already did. `-r --pid` of another user's instance gives "No <app> with pid <pid>
  accepts -r." (70) without connecting to it.

* A host's mappings come before the run (F23): `host.MapAttach*()` or `.Require(...)` after `RunOrProcessAsync` or
  the host's start throws `InvalidOperationException` naming the mapping ("MapAttach must be called before the host
  runs: ...", "Require must be called before the host runs: ...") and nothing is added. A remote `Help()` and an
  unknown line's "did you mean" wait for the checks of what they list at most `LineTimeout`: a policy still running
  then leaves its request out. Startup messages name arrays and pointers of nested request types as written in C#.

* `--app-account` names one user or service account (F21): on Windows a group such as `Administrators` gives
  "'<name>' given to --app-account is not a user or service account." and 64 (a user, LocalSystem, LocalService,
  NetworkService, a service's virtual account or an IIS pool is accepted); `--app-account ""` is misuse (64) and a
  blank `AttachOptions.AppAccount` counts as none. On Linux the client connects where it found the instance, so a
  stale socket of the same pid in the user's own folder no longer hides one in the app account's folder; an app whose
  socket is under `XDG_RUNTIME_DIR` (a systemd user) is not found by `--app-account`.

* The `-r` client can reach an app that runs under another account (R11): `app -r "Line()" --app-account <account>`
  (Windows `DOMAIN\user` or `IIS AppPool\<pool>`, Linux the user name), or `AttachOptions.AppAccount` set through
  `TryRunClientAsync(args, o => o.AppAccount = ...)`, makes it trust a pipe owned by that account besides its own;
  the switch wins over the option. The pipe's server process must still be the chosen instance, and a third account
  is refused as before. An unknown name gives "Unknown account '<name>' given to --app-account." and 64;
  `--app-account` without `-r`, without a name or written with `=` is misuse (64), and `WithoutOwnArguments` and
  `CreateBuilder` leave it out of the app's arguments.

* Commandeer's switches written with `=` (F16): `app --script=f.cmdr`, `-p "A()" --output=json`, `-r "A()" --timeout=5`
  and the like now give 64 with a hint that shows the form to write (`--continue=...`: "--continue takes no value."),
  where `--script=f.cmdr` alone used to open the prompt and `--output=json` reached the app's configuration. Such an
  argument is also left out of the app's arguments, so in an app that calls only `RunAsync` it is dropped and the
  prompt opens. The app's own `--name=value` arguments are unchanged.

* Attach (Cmd) identifies, checks and audits every caller (R8): `MapAttach<T>()`, `MapAttachQueries()` and
  `MapAttachAll()` now return an `AttachRequestBuilder` whose `Require(principal => ...)` adds a check
  (`AttachChecks.SameUser` admits the app's own account); an anonymous caller or one failing a check gets
  `Forbidden` (exit 1 in `-r`); handlers can take `ICaller`; `AttachOptions` gains `OperatorsGroup`,
  `MaxLineLength`, `LineTimeout` and `IdleTimeout`; the audit event gains `Caller` and the outcomes `Anonymous`,
  `TooLong` and `TimedOut`. A remote line waiting longer than `LineTimeout` for its turn is dropped, and the `-r`
  client exits 70 without sending anything when the pipe is not its instance's for this user. Code that ignored
  the `void` result of the `MapAttach` calls compiles unchanged.

* `app -r` without a line (Cmd, through `CommandeerAttach.TryRunClientAsync(args)`) opens a prompt
  `<app>[<pid>]> ` in this window: each line typed runs in the running instance and its JSON reply is printed,
  `Help()` lists what the pipe reaches, a failure does not end it, and `Exit()` or the end of input leaves with 0
  while the app keeps running. A WinExe app reads the lines from the terminal it attached to. A bare `-r` next to
  other `-r` lines, or with `--continue`, is misuse (64).

* The `-r` prompt (Cmd, F13): `Exit()` typed after the app closed an idle connection ends the prompt with 0 at once
  instead of reconnecting (or giving 70 when the app is gone). A WinExe app attaches to its terminal for input only
  for the prompt: `-r "line"` and `-r --script` with output and errors redirected touch no console. The bare `-r`
  and `--continue` misuses are reported where they occur, so `-r -r "A()" --output xml` names the bare `-r`.

* `CommandeerAttach.TryRunClientAsync(args)` (Cmd), first in `Main`, runs `app -r "line"` (repeated, or
  `-r --script file [--continue]`) in the app's running instance and exits with the codes of `-p`, without
  building the app: the JSON reply of each line on stdout, 70 when no instance listens, 64 when several do and
  no `--pid` chooses one. `--pid` without `-r` is now misuse (64) in `RunOrProcessAsync`.

* The attach pipe (Cmd) fails early and cleanly: a bad `AttachOptions.AppName` stops the app when it is built,
  before any `OnStart` action (also when configuration switches attach off); a Linux socket path that is too long
  fails with an `IOException` naming it; a remote `{"line":""}` gets a `Validation` parse error, is audited
  `Refused` and keeps the connection; a UTF-8 BOM before the first request is skipped; a fault of the pipe no
  longer makes disposing the session throw; and at the prompt a remote outcome never lands between a typed line's
  outcome and its prompt.

* `app.EnableAttach()` (Cmd) opens a local pipe while the prompt is open or an embedded session lives, and
  `app.MapAttach<T>()`, `app.MapAttachQueries()` and `app.MapAttachAll()` choose what another process of the same
  user may run there; each request is `{"line":"..."}` and gets one JSON line back, and the app's outputs see it
  too. The console prompt is written again after a remote line. Nothing changes for an app that does not call it.

* `app -p "line" --output json` (Cmd) replaces the app's text outputs on the console with one line of the JSON
  standard per line, without the exit outcome; the other outputs keep running and the exit codes do not change.
  `--output` with any value other than `json`, with no value, or without `-p` exits 64.

* `Commandeer.Cmd` has `app.RunOrProcessAsync(assemblies)`: end `Main` with `return await app.RunOrProcessAsync();`
  and the app runs `-p "line"` and `-p --script file` in a new process with exit codes, or the prompt without
  `-p`. `RunAsync` is unchanged and stays the prompt only. `RequiredArgument` no longer sees Commandeer's own
  switches (`-p`, `--script`, `--continue` and the rest) or their values. The services hold a `RunMode`
  (`Prompt`, `Process`, `Embedded`) for `OnStart` to read; the booking console writes its banner only at the prompt.

* The framework is now called **Commandeer** (it was QuickConsole), and projects, assemblies and
  namespaces carry the package names: `QuickConsole.Abstractions` is now `Commandeer.Cqrs.Abstractions`,
  `QuickConsole.Cqrs` is `Commandeer.Cqrs`, and `QuickConsole` (with `.Core` and `.Commands`) is
  `Commandeer.Console`. Two public names changed with it: `QuickConsoleApp` is `CommandeerApp`, and
  `AddQuickCqrs` is `AddCommandeerCqrs`. Change the `using` lines, project references and those two names;
  nothing else changed. A test checks that each assembly references only the ones below it (design 2.2).
* Application code can depend on `ICommandDispatcher` (`SendAsync`) and `IQueryDispatcher` (`QueryAsync`)
  instead of `IDispatcher`, which stays for generic callers such as the session. All three are one
  instance with one pipeline.
* Access is the narrowest that works: the dispatcher class is internal (depend on the interfaces), and
  `Result` can only be subclassed by `Result<T>`. Every public member has XML docs.

* The app now has one presentation class (`IConsoleShell`) that displays the outcome (it called `Send` itself
  until the session took that over, see below).
  Commandeer keeps the startup arguments, the prompt loop, `Help` and `Exit`, and writes nothing.
* No booking code is left in the library.
* `RunAsync` throws `InvalidOperationException` before startup work runs when a command has no handler,
  naming each command and the handler contract to implement. Handlers the app registers itself count.
* Command names and aliases match ignoring case; names or aliases that differ only by case clash at
  startup.
* A request may be a `record struct` as well as a class; one declared without parentheses is a command
  without arguments.
* An `ArgumentException` from a request's constructor is a `Validation` error naming the parameter, not
  `Unexpected`.
* An unknown command is reported by name, with "Did you mean ...?" and the usage when it looks like a
  typo of a name or alias.
* A blank line no longer ends the session: it shows the prompt again. `Exit()` or the end of input
  leaves.
* A host-neutral session (`ICommandSession`) turns each line into a `SessionOutcome`: the line, the
  request, the `Result` and its kind (result, help, exit, blank, parse error). The prompt loop is now
  the console host on top of it. The session sends the request, so the shell's `ExecuteAsync(line,
  request)` became `ShowResult(line, request, result)`: a shell no longer needs `IDispatcher`. Apps get
  a session of their own in a later slice (`BuildSessionAsync`).
* Only the caller's own cancellation passes through the dispatcher and the session. A handler whose own
  timeout throws `OperationCanceledException` (an `HttpClient` timeout, for example) gets
  `Error.Unexpected` with that exception's message, like any other fault.
* Failures on the way to the screen got a message too (then `ShowError`, replaced by outputs in H2a): an
  output that throws gets the outcome again as `Unexpected` with the exception's own message (`ex.Message`),
  and a fault in the session itself ends `RunAsync`.
* `Error.Conflict`, `Error.Forbidden` and `Error.Cancelled` are built in, and every error factory takes
  optional details: `Error.Validation("Dates are wrong.", new ErrorDetail("from", "must be before to"))`.
  `Error.ToString()` lists each detail on its own line under `[Code] Message`. Nothing in the framework
  fills in details yet (validation does from C4).
* `Result` and `Result<T>` compare by value (they compared by reference), so two `SessionOutcome`s for
  the same line and outcome are equal, as long as the handler's value compares by value itself (a record,
  a string, a number); a list compares by reference.
* To wrap every request (logging, auditing, saving), write an `IPipelineBehavior<TRequest, TResponse>` and
  register it with `services.AddCommandeerBehavior<T>()`, or `AddCommandeerBehavior(typeof(T<,>))` for an
  open generic one (C2): outputs only see outcomes, and `AddCommandeerCqrs` replaces an `IDispatcher` the app
  registered itself.
* **`IConsoleShell` is gone (H2a).** Output goes to the outputs the app attaches: `app.AddTextOutput(writer,
  formatter)` with its own `IOutputFormatter` (one `Format(SessionOutcome)` instead of `ShowResult`,
  `ShowError`, `ShowHelp` and `ShowExit`), or any `IOutputSink` with `app.AddOutput(sink)`; several at once,
  each gets every outcome in the order attached. `ShowPrompt` became `app.Console.Prompt`, written to
  `app.Console.Output`. `RunAsync<TShell>()` is `RunAsync(assemblies)`, scanning the entry assembly when
  none are given. `Help()`'s value is the command list. The end of input gives an exit outcome with an
  empty line (`ICommandSession.CloseAsync`). An output that throws gets the outcome again as `Unexpected`;
  once a line has run, its outcome reaches every output even if the caller cancels meanwhile. The host
  no longer catches, so a fault in the session itself ends `RunAsync`.
* **JSON is the default (H2b).** An app with no output attached no longer fails at startup: it writes each
  outcome as one JSON line (`line`, `kind`, `request`, then `value` or `error` with code, message and
  details) to `app.Console.Output`. `app.AddJsonOutput(writer)` attaches the same JSON to any writer;
  attaching any output replaces the default.
* **Review leftovers (F8).** An output that throws gets its `Unexpected` retry without the request (the request
  may be what it failed on), so a JSON output still writes a line with `"request":null`; a lone surrogate in
  JSON text is written as `\uFFFD`. `app.Console.Output` reads `Console.Out` when the prompt is written, so a
  `Console.SetOut` after `CreateBuilder` counts. The prompt goes to the same writer as the JSON default:
  leave it empty when a program reads the JSON.
* **Embedding (H3).** `app.BuildSessionAsync(assemblies)` builds the services, runs `OnStart` and returns the
  session without a console (no prompt, no JSON default); `app.AddEventOutput()` attaches an `EventSink` whose
  `Written` event gets every outcome. `services.AddCommandeer(assemblies)` registers commands, dispatcher,
  handlers and an `ICommandSessionFactory` in any container, and `RunAsync` uses the same registration; the
  missing-handler check runs there. `ICommandSession` is `IAsyncDisposable`: disposing closes without an exit
  outcome. One line runs at a time: a second `ExecuteAsync` waits, and a line that waited throws
  `InvalidOperationException` when the line before it closed the session; a blank line neither waits nor is
  cancelled. Each `Written` subscriber is called on its own, and only one that throws gets the `Unexpected`
  retry. A builder makes one session (`BuildSessionAsync` or `RunAsync`), and `AddCommandeer` is called once
  per container; a second call says so. An `ICommandSession` you implement yourself (a test fake) needs a
  `DisposeAsync`.

---

## 4. What comes next

See [the implementation plan](../docs/commandeer-implementation-plan.md), milestone by milestone. Each
of the first four ends in a sample you can run:

1. **Output as data (M1):** results reach any number of outputs as C# objects; JSON is the built-in
   default and apps inject their own formatters (done: outputs and formatters, H2a; JSON, H2b). The booking console
   has polished output (done, S4), and the projects carry the `Commandeer.*` package names (done, N1).
2. **Inside other apps (M2):** the session hosted in another app (done: `BuildSessionAsync`,
   `AddEventOutput`, `AddCommandeer`, H3; the weather sample library, D1; the weather WinForms sample, which
   draws a typed query result as a chart, D2).
3. **From another window (M3):** `app -p "line"` and scripts with exit codes (done, A3), `--output json` (done,
   A9), the attach pipe in the running app (done, R1), and `app -r "line"` (done, R2) and the `app -r` prompt (done, R3)
   to drive it from a second terminal; the booking console's smoke script as a `-p` script in CI and the console
   driven from another window (done, S6); the weather desktop window driven from a terminal (done, D4).
4. **ASP.NET (M4):** the `Commandeer.Asp` package added to an existing DI stack, questioned with `-r` and `-p`
   (done for any generic host, R4), with the app's authorization policies on the pipe (done, R9); the weather web
   sample, an ordinary minimal API that gains Commandeer in a few lines and shares its singletons with the handlers
   (done, W1), with a chart page fed by `GET /api/forecast` through the same handler (done, W2), and driven by `-r`
   and `-p` from real processes in tests (done, W3).
5. Then the pipeline behaviours (done, M5), startup configuration in `Commandeer.App` (M6; N2,
   P2 and P8 done), richer command parameters
   (M7), NuGet packages and a template (M8), events with `-r --watch` (M9), and a polished booking console
   (M10). Optional: live views that redraw the console (`Watch`, `Tail`, an app's own view, A12).
6. Outside the milestones: Hotel California, a second console sample in docker compose where a background
   service keeps extending your stay (S4b), and its own live view (S4c).
