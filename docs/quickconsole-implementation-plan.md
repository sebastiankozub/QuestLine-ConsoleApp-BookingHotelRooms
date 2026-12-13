# QuickConsole: implementation plan

Plan for building the framework described in [quickconsole-framework-design.md](quickconsole-framework-design.md).
The work is split into a track of fixes from the December 2026 review (closed), one track per segment
(**cqrs**, **params**, split into startup arguments and command parameters, **app**), a **hosts** track that makes the app segment work with any front end (console,
terminal window, a WinForms form), a cross-cutting track, and a sample track for the booking app, which
shows the framework in use but is not part of it.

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
| app (F1) | `RunAsync` fails at startup when a command has no handler, scanned or registered by the app; one message lists every missing handler with the contract to implement |
| params (F3) | command names and aliases match ignoring case; names or aliases differing only by case clash at startup |
| app (F4) | a blank or whitespace line shows the prompt again; only `Exit()` and end of input leave |
| params (F5) | public structs implementing `IRequest<T>` are commands; a struct without a declared constructor is a command without arguments |
| params (F6) | an `ArgumentException` from a request's constructor is `Error.Validation` naming the parameter and the usage |
| params (F7) | an unknown command is reported by name with "Did you mean ...?" and the usage for a likely typo of a name or alias |
| sample (F5) | `Hotels()`, `RoomTypes(hotelId)`, `Bookings(hotelId, roomType?)` and `AddRoom(hotelId, roomId, roomType)`, all record structs, on the in-memory data |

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
| A1 `Help(Name)` | Built-in `Help(name)` renders a `HelpOutput` for one command with its parameters. The booking renderer prints them. | S | P7, H2 | tests; unknown name gives `UnknownCommand`. |
| A2 Cancellation | The session's `ExecuteAsync` takes a `CancellationToken`. The console host cancels it on Ctrl+C and returns to the prompt; a second Ctrl+C at the prompt exits. Other hosts pass their own token. | S | C3, H1 | test with a cancelled token; manual check. |
| A3 Run modes | Console host: `run "<command>"` and `script <file> [--continue]`; exit codes 0, 1, 2, 70 from each `SessionOutcome`. Shorter form `app Search H1 30 SGL` for one command. | M | A2 | tests per mode and exit code; shell examples in the README. |
| A4 Console text sink | How the console host shows output items: aligned columns for `TableOutput`, key/value lines for `RecordOutput`, coloured lines (off when redirected), progress indicator. | M | H2 | snapshot tests per item. |
| A5 Logging setup | `app.Logging` to configure `ILogger` providers; defaults to none. | S | C5 | logging behaviour writes through it in the sample. |
| A6 Line editing | Console host only: history with arrow keys, Tab completion of names, aliases and enum values, basic editing; only when the console is interactive. | L | H1 | tests for the editing logic against a fake key source; manual check on Windows Terminal. |
| A7 Default renderers | Renderers for every result shape: a collection becomes `TableOutput`, an object `RecordOutput`, `Unit` `SuccessOutput`, a scalar `TextOutput`, an error `ErrorOutput`. `app.RunAsync()` needs no presentation code; the booking renderers stay as the custom example. | M | H2 | a new app needs no shell or renderer; tests per value shape, in the console host and with a recording sink. |
| A8 Inline handlers | `app.Command("Ping", (int n) => ...)` and `app.Query("Hotels", (IHotelStore s) => ...)`: lambda parameters that are `IParsable<T>` become command arguments, the rest come from DI. Each becomes a generated request and handler, so pipeline, help and the startup handler check (F1) work the same. | M | A7 | tests: binding, DI parameters, help, duplicate names. |
| A9 JSON output | A JSON sink: one JSON object per outcome. `--output json` makes the console host use it; any host may register it. | S | A3, A7 | snapshot tests. |
| A10 Prompt for missing arguments | When required arguments are missing in interactive use, the session asks for each one (name, type, enum choices) through an `IArgumentPrompter` the host provides; the console host reads the next lines. Off in run and script modes and in hosts without a prompter. | M | P7, H1 | tests against a fake prompter; console host test with fake input. |

### 3.3a Hosts track

**Goal:** the same app runs in any front end. A host-neutral session turns a line into an outcome and
output items; hosts own input and show output through sinks. The console loop becomes one host. See design
6.1 and 6.10.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| H1 Session API | Extract `ICommandSession` from `ConsoleLoop`: `ExecuteAsync(line, ct)` returns a `SessionOutcome` (line, request, `Result`, kind: result, help, exit, blank, parse error); `Commands`; `IsClosed`. The loop becomes the console host on top of it; `IConsoleShell` still works through it. | M | – | tests drive the session without any console; the loop tests pass through the console host; smoke script unchanged. |
| H2 Output items, renderers, sinks | `OutputItem` records (text, table, record, success, error, help, exit), `IResultRenderer<T>`, `IOutputSink`; the session renders every outcome and passes the items to the sinks; a plain console text sink. `IConsoleShell` is deleted: the booking shell's formats become renderers, its header and prompt become console-host options. | M | H1 | renderer and sink tests; booking output unchanged in the smoke script. |
| H3 Embedding | `app.BuildSessionAsync()` (services and `OnStart`, no console), `app.AddEventOutput()` raising `Written`; sinks are called on the caller's context; one command at a time per session. | S | H2 | tests: a test `SynchronizationContext` sees every sink call; two overlapping `ExecuteAsync` calls run in order. |
| H4 WinForms sample | `samples/BookingWinForms` (net8.0-windows) on the booking handlers: a text box as input, output in a second form subscribed to the event sink, the command list from `Commands`; a Cancel button once A2 is done. Built on Windows only, not in the Linux CI. | M | H3 | manual check on Windows; the session behaviour it relies on is covered by H3's tests. |
| H5 Terminal window host (optional) | `QuickConsole.Terminal` add-on: the session in a full-screen terminal UI with an output pane, an input line with history and completion from `Commands`, and a status line. | L | H2, design open question 7 | manual check; the booking app can start in it with a switch. |

### 3.4 Cross-cutting track

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| X1 Testing package | `QuickConsole.Testing`: run lines through the real session with test services and a recording sink; returns outcomes, output items and the text transcript, which can be compared with a stored snapshot file. Port the booking shell tests. | M | H2 | a command test is 5 lines or fewer. |
| X2 Sample | `samples/HelloQuickConsole`: one query, one command, one test, about 30 lines. | S | X1 | runs in CI. |
| X3 Template | `dotnet new quickconsole` from the sample. | S | X2 | creates a building, passing solution. |
| X4 Packaging | NuGet metadata for Abstractions, Cqrs, Params, QuickConsole, Testing; CI packs; versioning rule. | S | P1 | packages install into a fresh project. |
| X5 Analyzers, generator (optional) | Build-time checks; generated registry and invokers. | L | X4 | metadata equality tests against the reflection version. |
| X6 Scaffolding | `dotnet quickconsole add query ListOrders` (a dotnet tool) writes the request, handler and test files in the project's style. | M | X3 | creates files that build and pass. |
| X7 Add-on packages (optional) | Outside the core: `QuickConsole.Storage.Json` (JSON file store plus a save-after-command behaviour) and `QuickConsole.Spectre` (a console sink on Spectre.Console). Apps take them only if they want them. The terminal window host is H5. | L | X4, A7, C2 | each has its own sample and tests. |

### 3.5 Sample track (booking app)

**Goal:** show real write and read sides built on the framework. Nothing here goes into the framework.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| S1 `BookRoom` | Write port `IBookingStore`; availability check, `Error.Conflict` when full, raises `RoomBooked`. Remove the placeholder `TestCommand` and `QueryAutoAdded`. | M | C6 | book a room, then `Availability` shows one less. |
| S2 Read model | `IAvailabilityReader` built at startup and updated by `RoomBooked`; `Search` and `Availability` read from it, and query handlers no longer take `IDataContext`. | M | S1 | same results as the calculation for the sample data; replaying an event changes nothing. |
| S3 Save after commands (optional) | The sample's own `SaveAfterCommandBehavior`, as an example of an app-level behaviour. | S | C2 | saves only after successful commands; `Save()` still works. |

---

## 4. Suggested order

The order puts first what makes every new app or command quicker to write; later groups can run in
parallel by track.

1. **Review fixes:** done. F1 and F3–F7 closed the review's gaps; F2 moved to the params track as P8.
2. **Session and output:** H1, H2, A7, then H3. The base for every front end: a host-neutral session,
   output as data, and default renderers, so a new app needs no presentation code in any host.
3. **Desktop front end:** H4, the WinForms sample. Proves early that the session works outside a console.
4. **Pipeline:** C1, C2, C3, C4, C5.
5. **Session control:** A2, A3, then A9.
6. **Startup arguments:** P1, P2, P8, then P9 once C4 is done.
7. **Command parameters and help:** P3, P4, P7, A1, A10, then P5, P6.
8. **Testing and getting started:** X1, X2, X3, X4, then A8 and X6.
9. **Events and the sample's write and read sides:** C6, S1, S2, S3.
10. **Polish:** A4, A5, A6, C7, X5, X7, and H5 (terminal window host).

```
fixes   F1 F3 F4 F5 F6 F7 (closed)
hosts                      H1─H2─A7─H3─H4 ··················································· H5
cqrs                                      C1─C2─C3─C4─C5 ············ C6
args                                                     P1─P2─P8─P9
params                                                   P1 ······· P3─P4─P7 ─ P5─P6
app                                                   A2─A3─A9 ─ A1 A10 ── A8 ····· A4 A5 A6
cross                                                         X1─X2─X3─X4 ── X6 ··· X5 X7
sample                                                                     S1─S2 S3
```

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
| Replacing `IConsoleShell` with renderers and sinks (H2) breaks apps | every app's shell needs moving | done before X4 (no compatibility promise yet); the booking app is the check; its formats become renderers one for one |
| Default renderers do not suit an app | apps write many renderers | renderers per type (A7); a host can show items its own way |
| Desktop hosts call into the session from the UI thread | frozen UI or cross-thread exceptions | sinks run on the caller's context and one command runs at a time (H3 tests); long work stays async |
| Terminal UI library changes or is dropped | the terminal window host breaks | kept in an optional add-on (H5); the core has no third-party UI dependency |
| Inline handlers (A8) grow into a second programming model | two ways to do everything | lambdas become ordinary requests and handlers; docs show moving to classes |
| Line editing differs between terminals | broken input on some consoles | only when interactive; fall back to `ReadLine` (A6) |
| Projection drift on files or external stores | stale reads | idempotent projections, rebuild at startup (S2) |

## 7. Tracking checklist

- [x] F1 handler check at startup
- [x] F3 case-insensitive names
- [x] F4 blank line does not exit
- [x] F5 struct requests
- [x] F6 constructor rejection is validation
- [x] F7 "did you mean"
- [ ] H1 session API
- [ ] H2 output items, renderers, sinks
- [ ] H3 embedding
- [ ] H4 WinForms sample
- [ ] H5 terminal window host (optional)
- [ ] C1 error codes and details
- [ ] C2 behaviour infrastructure
- [ ] C3 exception behaviour
- [ ] C4 validation behaviour (FluentValidation)
- [ ] C5 logging behaviour
- [ ] C6 events
- [ ] C7 timing (optional)
- [ ] P1 params project
- [ ] P2 startup-argument records
- [ ] P3 quoted values
- [ ] P4 named arguments
- [ ] P5 rest parameters
- [ ] P6 converters
- [ ] P7 descriptions
- [ ] P8 configuration in DI (was F2)
- [ ] P9 startup-argument validation
- [ ] A1 `Help(Name)`
- [ ] A2 cancellation
- [ ] A3 run modes
- [ ] A4 console text sink
- [ ] A5 logging setup
- [ ] A6 line editing
- [ ] A7 default renderers
- [ ] A8 inline handlers
- [ ] A9 JSON output
- [ ] A10 prompt for missing arguments
- [ ] X1 testing package
- [ ] X2 sample
- [ ] X3 template
- [ ] X4 packaging
- [ ] X5 analyzers, generator (optional)
- [ ] X6 scaffolding
- [ ] X7 add-on packages (optional)
- [ ] S1 `BookRoom` (sample)
- [ ] S2 read model (sample)
- [ ] S3 save after commands (sample, optional)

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
