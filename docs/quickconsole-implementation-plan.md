# QuickConsole: implementation plan

Plan for building the framework described in [quickconsole-framework-design.md](quickconsole-framework-design.md).
The work is split into a track of fixes from the December 2026 review (closed), one track per segment
(**cqrs**, **params**, split into startup arguments and command parameters, **app**), a **hosts** track that makes the app segment work with any front end (console,
terminal window, a WinForms form), an **inspection** track that lets an existing app such as an ASP.NET
app be questioned from a shell, a cross-cutting track, and a sample track for the booking app, which
shows the framework in use but is not part of it. Tracks say *what* a slice belongs to; the milestones in
section 4 say *when*, each ending in something a user can do that they could not do before.

## 1. How the work is organised

* **Tracks** follow the segments, so each slice touches one segment where possible.
* **Slices** are small vertical pieces. Each slice:
  * is deliverable on its own branch or commit,
  * leaves `dotnet build` and `dotnet test` green,
  * keeps the booking sample (`samples/BookingApp`) runnable (checked with the smoke script in section 8),
  * names what it deletes, so no old and new approaches live side by side for long.
* **Sizes** are relative effort for one developer: **S** ≈ half a day, **M** ≈ 1–2 days,
  **L** ≈ 3–5 days. They are for ordering and spotting oversized slices, not commitments.

### Definition of done (every slice)

1. Tests for new behaviour, including failure paths, and every new test seen failing against the old
   behaviour where that makes sense.
2. `dotnet build` has 0 warnings in the touched projects. `dotnet test` is green.
3. The sample app smoke script (section 8) gives the expected output.
4. `QuickConsole/README.md` and the design doc are updated if behaviour or public API changed.
5. One commit (or a small series) with a message that says what and why.

---

## 2. Done so far

| Area | What |
|---|---|
| shared | `QuickConsole.Abstractions`: `Result`, `Result<T>`, `Error`, `Unit`, request and handler contracts, `IValidator<T>` (to be replaced by FluentValidation in C4), `IDispatcher`, `DateRange` |
| cqrs | `QuickConsole.Cqrs`: dispatcher with a DI scope per request, cached invokers, validators, `SendAsync(object)`, handler scanning |
| params | line parser, command registry with names and aliases, positional binder with `IParsable<T>`, enums, nullable and optional parameters, `RequiredArgument` |
| app | `QuickConsoleApp`, `IConsoleShell`, prompt loop, `Help`, `Exit`, `OnStart`; the booking app's `BookingShell` sends requests and writes all output |
| sample | `Hotels()`, `RoomTypes(hotelId)`, `Bookings(hotelId, roomType?)` and `AddRoom(hotelId, roomId, roomType)`, all record structs, on the in-memory data |

Plus the review fixes F1 and F3–F7 (3.0), and the session API (H1, in progress).

---

## 3. Tracks

### 3.0 Fixes track (review, December 2026): closed

**Goal:** close gaps in what already exists before building on it. Each slice is small and independent.

**Closed on 2026-12-13.** F1 and F3–F7 are done. F2 (configuration in DI) moved to the params track as
P8, next to the other startup-argument work.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| F1 Handler check at startup | `RunAsync` fails when a command type (other than `Help`/`Exit`) has no handler, like duplicate names do today. | S | – | test: a request without a handler stops `RunAsync` with a clear message. |
| F3 Case-insensitive names | Command names and aliases match ignoring case; clash checks too. | S | – | tests: `exit()`, `SEARCH(...)`; names differing only by case clash at startup. |
| F4 Blank line does not exit | A blank or whitespace line shows the prompt again; only `Exit()` and end of input leave. | S | – | loop tests; smoke script unchanged. |
| F5 Struct requests | A public `record struct` request becomes a command, like a class. | S | – | registry test. |
| F6 Constructor rejection is validation | An `ArgumentException` thrown by a request's constructor becomes `Error.Validation`; anything else stays `Unexpected`. | S | – | tests for both. |
| F7 "Did you mean" | Unknown command reports the name, not the whole line, and suggests the closest name or alias by edit distance, with its usage. | S | – | tests: typo, no close match. |

Two review findings are covered by existing slices: lost exception details go into C3 and C5, and
cancellation is A2. Arguments containing `,` or `)` are P3; skipping an optional middle argument is P4.

### 3.1 cqrs track

**Goal:** cross-cutting behaviour written once around every request, and events. Persistence stays the
app's business: no unit of work or repositories in the framework.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| C1 Error codes and details | `Error.Conflict`, `Forbidden`, `Cancelled`; optional `Details` on `Error`, a list of `ErrorDetail(Field, Message)`; equality stays by value, details included; `ToString` lists them. | S | – | tests for the factories, details and equality. |
| C2 Behaviour infrastructure | `IPipelineBehavior<TRequest, TResponse>`, ordering, composition in the dispatcher. | S | – | tests: order, short-circuit, behaviour sees request and result. |
| C3 Exception behaviour | Move the dispatcher's `try/catch` into a behaviour; `OperationCanceledException` becomes `Error.Cancelled`. The full exception is logged (C5); the user sees a generic message with a short id that matches the log entry, not `ex.Message`. | S | C1, C2 | tests, including cancellation; dispatcher has no `try/catch`. |
| C4 Validation behaviour (FluentValidation) | `QuickConsole.Cqrs` takes FluentValidation. `ValidationBehavior` runs every validator for the request found by scanning (usually `AbstractValidator<T>`, may take DI services, sync or async rules) and returns all failures in one `Error.Validation` with a detail per failure. QuickConsole's own `IValidator<T>` and the dispatcher's validator loop are deleted. The booking validators and `BookingRules` become `AbstractValidator<T>` classes; F6's constructor failures get the parameter as detail field. | M | C1, C2 | tests: all failures at once with field names, async rule, validator using a DI service, no validator; booking rules ported with their tests. |
| C5 Logging behaviour | `ILogger` scope with request name, outcome code and duration. | S | C2 | tests with a fake logger. |
| C6 Events | `IEvent`, `IEventHandler<T>`, `IEventCollector`, published after the command succeeds; a failing event handler does not undo the command. | M | C2 | tests for order, failure isolation, events dropped on a failed command. |
| C7 Timing (optional) | Slow-request warning threshold from configuration. | S | C5 | – |

### 3.2 params track

**Goal:** any typed input from text. Startup arguments and command parameters share one binder (D10) but
are planned as two groups: what the app reads when it starts, and what each command takes.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| P1 Own project | Move parser, registry, binder and `ConsoleCommands` into `QuickConsole.Params`, depending only on Abstractions. `Help`/`Exit` stay in app. Shared by both groups below. | S | – | params has no reference to Cqrs or `QuickConsole`; all tests green. |

#### 3.2.1 Startup arguments: parsing and validation

What the app reads before it starts: `--name value` arguments, settings files and their overrides. A bad
startup argument stops the app with every problem and the usage line, before any startup work runs.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| P2 Startup-argument records | `app.Arguments<T>()` binds `--name value` to a record with the same binder; usage line built from the record. Missing, unknown and badly typed arguments fail before startup. The booking app uses `BookingArgs`. | M | P1 | tests: missing, invalid, optional, case-insensitive; booking app starts as before. |
| P8 Configuration in DI (was F2) | Command-line arguments become part of `app.Configuration`, which is registered as `IConfiguration`; `AddOptions()`, and `app.Options<T>(section)` binds a section. `--Section:Key value` overrides a file setting: settings files are added with `app.AddSettingsFile(path, optional)`, which keeps them before the command line, so overrides apply to values read at any time (decided 2026-12-13). The booking app drops its manual `IConfigurationRoot` registration. | S | – | tests: a handler gets `IOptions<T>`; a command-line value wins over a file. |
| P9 Startup-argument validation | Rules beyond types: an `AbstractValidator<T>` for the startup-argument record, or for an options class bound with `app.Options<T>`, runs before startup (in app, where params and cqrs meet). Every failure is reported with the usage line, and the app does not start. | S | P2, P8, C4 | tests: invalid arguments and options stop startup with all messages; valid ones start; no validator means no check. |

#### 3.2.2 Command parameters

What each command takes at the prompt. Type errors are the binder's (done), constructor rejections are
validation errors (F6, done), and rules on the values are FluentValidation validators in cqrs (C4).

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| P3 Quoted values | `"Doe, John"` stays one argument; `\"` inside quotes. | S | P1 | parser tests, including the existing cases. |
| P4 Named arguments | `key=value`, mixed after positional ones; unknown or duplicate names fail. An optional middle parameter can be skipped by naming the later ones. | M | P3 | table-driven tests. |
| P5 Rest parameters | a last `T[]` parameter takes the remaining values. | S | P3 | tests. |
| P6 Converters | `ICommandArgumentConverter<T>` for types that are not `IParsable<T>`, registered in the app. | S | P1 | tests; registry accepts such parameters. |
| P7 Descriptions | `[Description]` on records and parameters, or XML doc comments (`<summary>`, `<param>`) when the documentation file is generated; `CommandInfo` lists parameters with type, default, allowed enum values and description. | S | P1 | tests for both sources. |

### 3.3 app track

**Goal:** everything around the prompt that every console app needs, without taking output away from
the app.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| A1 `Help(Name)` | Built-in `Help(name)`: the outcome's value is the `CommandInfo` of one command with its parameters. The booking formatter prints them. | S | P7, H2 | tests; unknown name gives `UnknownCommand`. |
| A2 Cancellation | The session's `ExecuteAsync` takes a `CancellationToken`. The console host cancels it on Ctrl+C and returns to the prompt; a second Ctrl+C at the prompt exits. A cancelled command is shown as cancelled, not as `Unexpected` (the session already lets `OperationCanceledException` through; the host shows it as `Unexpected` until then). Other hosts pass their own token. | S | C3, H1 | test with a cancelled token; manual check. |
| A3 Run modes | Console host: `run "<command>"` and `script <file> [--continue]`; exit codes 0, 1, 2, 70 from each `SessionOutcome`. Shorter form `app Search H1 30 SGL` for one command. The runner (lines in, outcomes to the sinks, exit code out) is shared with inspection (I1). Ctrl+C in these modes comes with A2. | M | H2 | tests per mode and exit code; shell examples in the README. |
| A4 Coloured console output | For apps that chose plain text (A7): coloured success and error lines (off when redirected), a progress indicator for long commands. | M | A7 | snapshot tests per outcome kind. |
| A5 Logging setup | `app.Logging` to configure `ILogger` providers; defaults to none. | S | C5 | logging behaviour writes through it in the sample. |
| A6 Line editing | Console host only: history with arrow keys, Tab completion of names, aliases and enum values, basic editing; only when the console is interactive. | L | H1 | tests for the editing logic against a fake key source; manual check on Windows Terminal. |
| A7 Plain-text formatter (opt-in) | A built-in human-readable alternative to the JSON default, chosen with `app.AddTextOutput(Console.Out, new PlainTextFormatter())`: a collection of records as aligned columns (from public properties), one object as key/value lines, `Unit` as "OK", a scalar as itself, an error with code, message and field details. An app changes one type with `IValueFormatter<T>` in DI, without writing a whole formatter. The booking formatter stays the example of a fully custom one. | M | H2 | tests per value shape. |
| A8 Inline handlers | `app.Command("Ping", (int n) => ...)` and `app.Query("Hotels", (IHotelStore s) => ...)`: lambda parameters that are `IParsable<T>` become command arguments, the rest come from DI. Each becomes a generated request and handler, so pipeline, help and the startup handler check (F1) work the same. | M | H2 | tests: binding, DI parameters, help, duplicate names. |
| A9 `--output json` | The console host switch: `--output json` replaces the app's own console text output (such as the booking formatter) with the JSON default, so any app can be scripted. | S | A3 | tests: the switch, exit codes unchanged. |
| A10 Prompt for missing arguments | When required arguments are missing in interactive use, the session asks for each one (name, type, enum choices) through an `IArgumentPrompter` the host provides; the console host reads the next lines. Off in run and script modes and in hosts without a prompter. | M | P7, H1 | tests against a fake prompter; console host test with fake input. |

### 3.3a Hosts track

**Goal:** the same app runs in any front end. A host-neutral session turns a line into a typed outcome;
hosts own input, and output goes to every attached sink, which decides the format. The console loop
becomes one host. See design 6.1 and 6.9.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| H1 Session API | Extract `ICommandSession` from `ConsoleLoop`: `ExecuteAsync(line, ct)` returns a `SessionOutcome` (line, request, `Result`, kind: result, help, exit, blank, parse error); `Commands`; `IsClosed`. The loop becomes the console host on top of it; `IConsoleShell` still works through it. | M | – | tests drive the session without any console; the loop tests pass through the console host; smoke script unchanged. |
| H2 Output sinks and formatters | The end of the flow stays the C# object: the session passes each `SessionOutcome` (line, kind, request, `Result<object>` with the handler's value) to every attached `IOutputSink`, in the order attached. Text is one choice: `TextSink(TextWriter, IOutputFormatter)` writes what a formatter makes of the outcome; built in is `JsonFormatter` (`System.Text.Json`, one JSON object per line: line, kind, request, value or error with details). `app.AddOutput(sink)`, `app.AddTextOutput(writer, formatter)`, `app.AddJsonOutput(writer)`; several at once. **JSON is the default:** with no output attached the console host writes JSON to the console. Human-readable text is the app's choice: it injects its own formatter (or, from A7, the built-in plain-text one). Help's value is the command list; `CloseAsync()` sends the exit outcome at end of input. A throwing sink gets an `Unexpected` outcome for that line; the other sinks and the session go on. `IConsoleShell` is deleted: the booking shell becomes the sample's own `BookingTextFormatter`, injected with `app.AddTextOutput`, its header and prompt a console-host option (`app.Console.Prompt`). | M | H1, C1 | tests: an app with no output attached writes JSON per kind to the console; two sinks see the same outcomes in order; a throwing sink; booking output unchanged in the smoke script. |
| H3 Embedding | `services.AddQuickConsole(assemblies)` registers the command registry, dispatcher and session factory in any container, and `QuickConsoleApp` uses the same registration, so every host has one setup; a session can be built from any `IServiceProvider`. On top of it `app.BuildSessionAsync()` (services and `OnStart`, no console) and `app.AddEventOutput()` raising `Written`; sinks are called on the caller's context; one command at a time per session. | M | H2 | tests: a session from a plain `ServiceCollection`; a test `SynchronizationContext` sees every sink call; two overlapping `ExecuteAsync` calls run in order; the console app's tests pass unchanged. |
| H4 WinForms sample | `samples/BookingWinForms` (net8.0-windows) on the booking handlers: a text box as input, output in a second form subscribed to the event sink, the command list from `Commands`; a Cancel button once A2 is done. Built on Windows only, not in the Linux CI. | M | H3 | manual check on Windows; the session behaviour it relies on is covered by H3's tests. |
| H5 Terminal window host (optional) | `QuickConsole.Terminal` add-on: the session in a full-screen terminal UI with an output pane, an input line with history and completion from `Commands`, and a status line. | L | H2, design open question 7 | manual check; the booking app can start in it with a switch. |

### 3.3b Inspection track

**Goal:** an existing app whose main flow is not QuickConsole (an ASP.NET app, a worker) can be
questioned from a shell with a few investigation queries that use its real services. `-r` connects to the
running instance and sees its memory; `-p` starts a new process when the app is not running. The app's own
flow, handlers and mediator stay untouched. One-line runs use the same runner and exit codes as the
console host's run modes (A3). See design 6.10.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| I1 New process (`-p`) | `QuickConsole.Hosting` package (adds only `Microsoft.Extensions.Hosting`): `services.AddQuickInspection(assemblies)` scans only the named assemblies, with a dispatcher of its own; `app.RunOrInspectAsync(args)`: `-p "line"` (repeatable, in order) runs in this process with the app's DI and configuration, without starting the host (no Kestrel, no hosted services), writes JSON to stdout and exits with the outcome's code (A3's runner); without `-p` it is `app.RunAsync()`. Queries only; commands are refused unless `AllowCommands`. `-p` and `-r` do not disturb the host's own command-line configuration. | M | H3, A3 | tests on a generic host: a query runs, a command is refused, no hosted service starts, exit codes; the app's own arguments still bind. |
| I2 Running instance (`-r`) | The app hosts a pipe server (a hosted service) on a local named pipe (a Unix domain socket on Linux) named after the app and its process id, created `CurrentUserOnly`, only when `QuickConsole:Inspection:Enabled` is true. Each request gets its own DI scope from the dispatcher, as everywhere; one JSON line back per line; every received line logged through `ILogger`. Client: `QuickInspect.TryRunClientAsync(args)` called before the host is built, so `-r "line"` connects, prints the reply and exits without building ASP.NET or DI; finds the instance by app name, or `--pid` when several run; a clear error when none is listening. | M | I1 | tests: client and server in one test process over a real pipe; disabled means no pipe; a command is refused; two instances need `--pid`; the client never builds the host. |
| I3 Interactive inspection | `-r` or `-p` without a line opens the prompt: over the pipe against the running instance, or locally in the new process. JSON by default, like any console host. | S | I2 | tests with fake input over a pipe; manual check. |
| I4 ASP.NET sample | `samples/BookingWeb`: a minimal API on the booking services with a few investigation queries (configuration section, loaded hotels, in-memory counters) that show the difference between `-r` and `-p`. | S | I2 | manual check: `-r` sees a counter changed by an HTTP call, `-p` does not; smoke lines in its README. |
| I5 Connect tool (optional) | `dotnet quickconsole connect <app> "line"` (the X6 dotnet tool) does what `-r` does without the app's binaries. | S | I2, X6 | tests against a test pipe server. |

### 3.4 Cross-cutting track

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| X1 Testing package | `QuickConsole.Testing`: run lines through the real session with test services and a recording sink; returns the outcomes and the text transcript, which can be compared with a stored snapshot file. Port the booking shell tests. | M | H2 | a command test is 5 lines or fewer. |
| X2 Sample | `samples/HelloQuickConsole`: one query, one command, one test, about 30 lines. | S | X1 | runs in CI. |
| X3 Template | `dotnet new quickconsole` from the sample. | S | X2 | creates a building, passing solution. |
| X4 Packaging | NuGet metadata for Abstractions, Cqrs, Params, QuickConsole, Testing, Hosting; CI packs; versioning rule. | S | P1, I1 | packages install into a fresh project. |
| X5 Analyzers, generator (optional) | Build-time checks; generated registry and invokers. | L | X4 | metadata equality tests against the reflection version. |
| X6 Scaffolding | `dotnet quickconsole add query ListOrders` (a dotnet tool) writes the request, handler and test files in the project's style. | M | X3 | creates files that build and pass. |
| X7 Spectre add-on (optional) | Outside the core: `QuickConsole.Spectre`, a console sink and formatter on Spectre.Console (tables, colours). Apps take it only if they want it. The terminal window host is H5; saving stays the app's business (D11, sample S3). | M | X4, A7 | each has its own sample and tests. |

### 3.5 Sample track (booking app)

**Goal:** show real write and read sides built on the framework. Nothing here goes into the framework.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| S1 `BookRoom` | Write port `IBookingStore`; availability check, `Error.Conflict` when full, raises `RoomBooked`. Remove the placeholder `TestCommand` and `QueryAutoAdded`. | M | C6 | book a room, then `Availability` shows one less. |
| S2 Read model | `IAvailabilityReader` built at startup and updated by `RoomBooked`; `Search` and `Availability` read from it, and query handlers no longer take `IDataContext`. | M | S1 | same results as the calculation for the sample data; replaying an event changes nothing. |
| S3 Save after commands (optional) | The sample's own `SaveAfterCommandBehavior`, as an example of an app-level behaviour. | S | C2 | saves only after successful commands; `Save()` still works. |

---

## 4. Milestones

Each milestone has a direction: what someone can do at its end that they could not do before. Slices run
in the order given; a milestone is done when every slice in it is and its check passes. Optional slices
are collected in M9 and can be picked up at any time once their dependencies are met.

| # | Milestone | Direction: at the end you can… | Slices, in order | Check |
|---|---|---|---|---|
| M0 | Review fixes (done) | rely on what exists: handler check, case-insensitive names, structs, "did you mean" | F1, F3–F7 | closed 2026-12-13 |
| M1 | Output as data | get every result as the handler's C# object in any number of sinks; JSON by default; errors with per-field details; the booking app keeps its text through its own formatter | H1 (in progress), C1, H2 | smoke script unchanged; an app with no output attached prints JSON |
| M2 | Any front end | run the same handlers inside a desktop form, with one DI setup for every host | H3, H4 | the WinForms sample books and searches like the console |
| M3 | A dependable pipeline | trust every request to be validated, logged, cancellable and safe from exceptions, written once | C2, C3, C4, C5, A2, A5 | booking validators on FluentValidation; Ctrl+C cancels a long command; a log line per request |
| M4 | Scripts and inspection | script any QuickConsole app with exit codes, and question a running ASP.NET app from a shell | A3, A9, I1, I2, I4, I3 | `run`/`script` exit codes; in the ASP.NET sample `-r` sees live memory, `-p` works with the app down |
| M5 | Startup configuration | declare startup arguments and options as records, validated before the app starts | P1, P2, P8, P9 | the booking app starts from `BookingArgs`; bad arguments list every problem with the usage |
| M6 | Comfortable commands | type quoted, named and rest arguments, read per-command help, be asked for what is missing | P3, P4, P7, A1, A10, P5, P6 | `Help(Search)` shows described parameters; `Search()` prompts for its arguments |
| M7 | A new app in minutes | start from `dotnet new`, test a command in five lines, read results as plain text without a formatter, install from NuGet | X1, A7, X2, X3, X4, A8, X6, I5 | a fresh template app with one query and one test builds and passes in CI |
| M8 | Full CQRS sample | see a write side with events and a read model kept current by them | C6, S1, S2, S3 | book a room, then `Availability` shows one less, from the read model |
| M9 | Optional polish | – | A4, A6, C7, X5, X7, H5 | per slice |

Why this order: M1 changes the public shape of output, so it goes before anything else builds on it; M2
proves early that the session works outside a console; M3 hardens what M4 exposes to scripts and to live
apps; params work (M5, M6) is independent and can also run in parallel with M3 and M4; M7 needs a stable
surface to package and template.

---

## 5. Cross-cutting rules

* **Branching:** one branch per group of slices, one commit per slice, merged to `master` when green.
* **Boundaries:** params and cqrs never reference each other; app is the only place they meet. New
  areas start as namespaces and become packages only when needed alone.
* **Naming:** `QuickConsole` is the framework name; packages are `QuickConsole.*`.
* **Breaking changes:** signatures may change freely until X4. After that, semantic versioning.

## 6. Risks

| Risk | Impact | Mitigation |
|---|---|---|
| Reflection invoker bugs | handlers not found or called wrongly | thorough dispatcher tests; the generator (X5) reuses them |
| FluentValidation changes its API or licence | validators need edits | validators are plain app classes behind one behaviour (C4); only the behaviour talks to the library |
| Replacing `IConsoleShell` with sinks and formatters (H2) breaks apps | every app's shell needs moving | done before X4 (no compatibility promise yet); the booking app is the check; its shell becomes a text formatter one for one |
| JSON by default is not friendly at an interactive prompt | new apps look raw until they add a formatter | the opt-in plain-text formatter with `IValueFormatter<T>` per type (A7); the booking app shows a full custom formatter |
| Desktop hosts call into the session from the UI thread | frozen UI or cross-thread exceptions | sinks run on the caller's context and one command runs at a time (H3 tests); long work stays async |
| Terminal UI library changes or is dropped | the terminal window host breaks | kept in an optional add-on (H5); the core has no third-party UI dependency |
| Inline handlers (A8) grow into a second programming model | two ways to do everything | lambdas become ordinary requests and handlers; docs show moving to classes |
| Line editing differs between terminals | broken input on some consoles | only when interactive; fall back to `ReadLine` (A6) |
| An inspection pipe opens a way into a production process | someone runs queries, or commands, against live state | off unless configured; `CurrentUserOnly`, so only the app's own account on that machine; queries only unless the app allows commands; every line logged (I2) |
| `-p` runs the app's startup code without the host | services that expect a started host fail, or startup work is missing | the host's services are built but not started; the app registers the startup work inspection needs; `-r` is the main mode (I1) |
| Projection drift on files or external stores | stale reads | idempotent projections, rebuild at startup (S2) |

## 7. Tracking checklist

By milestone, in order.

M0 Review fixes (closed)

- [x] F1 handler check at startup
- [x] F3 case-insensitive names
- [x] F4 blank line does not exit
- [x] F5 struct requests
- [x] F6 constructor rejection is validation
- [x] F7 "did you mean"

M1 Output as data

- [ ] H1 session API (in progress)
- [ ] C1 error codes and details
- [ ] H2 output sinks and formatters

M2 Any front end

- [ ] H3 embedding and DI-first registration
- [ ] H4 WinForms sample

M3 A dependable pipeline

- [ ] C2 behaviour infrastructure
- [ ] C3 exception behaviour
- [ ] C4 validation behaviour (FluentValidation)
- [ ] C5 logging behaviour
- [ ] A2 cancellation
- [ ] A5 logging setup

M4 Scripts and inspection

- [ ] A3 run modes
- [ ] A9 `--output json`
- [ ] I1 new process (`-p`)
- [ ] I2 running instance (`-r`)
- [ ] I4 ASP.NET sample
- [ ] I3 interactive inspection

M5 Startup configuration

- [ ] P1 params project
- [ ] P2 startup-argument records
- [ ] P8 configuration in DI (was F2)
- [ ] P9 startup-argument validation

M6 Comfortable commands

- [ ] P3 quoted values
- [ ] P4 named arguments
- [ ] P7 descriptions
- [ ] A1 `Help(Name)`
- [ ] A10 prompt for missing arguments
- [ ] P5 rest parameters
- [ ] P6 converters

M7 A new app in minutes

- [ ] X1 testing package
- [ ] A7 plain-text formatter (opt-in)
- [ ] X2 sample
- [ ] X3 template
- [ ] X4 packaging
- [ ] A8 inline handlers
- [ ] X6 scaffolding
- [ ] I5 connect tool (optional)

M8 Full CQRS sample

- [ ] C6 events
- [ ] S1 `BookRoom` (sample)
- [ ] S2 read model (sample)
- [ ] S3 save after commands (sample, optional)

M9 Optional polish

- [ ] A4 coloured console output
- [ ] A6 line editing
- [ ] C7 timing (optional)
- [ ] X5 analyzers, generator (optional)
- [ ] X7 Spectre add-on (optional)
- [ ] H5 terminal window host (optional)

## 8. Smoke script for the sample app

Run after every slice. Expected output is unchanged unless the slice says otherwise.

```powershell
cd E:\repos\Guestline
dotnet build
dotnet test
```

```powershell
cd E:\repos\Guestline\samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```

Commands to type:

```
Help()
Search(H1, 30, SGL)                          -> (<tomorrow> - <+29 days>,2),
Availability(H1, 20270115, SGL)              -> 20270115 - 2
Availa(H1, 20240901-20240903, DBL)           -> three lines, 3 free each
Availability(H1, 2027, SGL)                  -> failed, Parse error with usage
Search(ZZ, 5, SGL)                           -> failed, NotFound: hotel not found
NoSuchCommand()                              -> not found
Serch(H1, 30, SGL)                           -> not found, Did you mean Search? with its usage
Exit()
```
