# QuickConsole: implementation plan

Plan for building the framework described in [quickconsole-framework-design.md](quickconsole-framework-design.md).
The work is split into a track of fixes from the December 2026 review, one track per segment (**cqrs**,
**params**, **app**), a cross-cutting track, and a sample track for the booking app, which shows the
framework in use but is not part of it.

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
| shared | `QuickConsole.Abstractions`: `Result`, `Result<T>`, `Error`, `Unit`, request and handler contracts, `IValidator<T>`, `IDispatcher`, `DateRange` |
| cqrs | `QuickConsole.Cqrs`: dispatcher with a DI scope per request, cached invokers, validators, `SendAsync(object)`, handler scanning |
| params | line parser, command registry with names and aliases, positional binder with `IParsable<T>`, enums, nullable and optional parameters, `RequiredArgument` |
| app | `QuickConsoleApp`, `IConsoleShell`, prompt loop, `Help`, `Exit`, `OnStart`; the booking app's `BookingShell` sends requests and writes all output |
| app (F1) | `RunAsync` fails at startup when a command has no handler, scanned or registered by the app; one message lists every missing handler with the contract to implement |
| params (F3) | command names and aliases match ignoring case; names or aliases differing only by case clash at startup |
| app (F4) | a blank or whitespace line shows the prompt again; only `Exit()` and end of input leave |
| params (F5) | public structs implementing `IRequest<T>` are commands; a struct without a declared constructor is a command without arguments |
| sample (F5) | `Hotels()`, `RoomTypes(hotelId)`, `Bookings(hotelId, roomType?)` and `AddRoom(hotelId, roomId, roomType)`, all record structs, on the in-memory data |

---

## 3. Tracks

### 3.0 Fixes track (review, December 2026)

**Goal:** close gaps in what already exists before building on it. Each slice is small and independent.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| F1 Handler check at startup | `RunAsync` fails when a command type (other than `Help`/`Exit`) has no handler, like duplicate names do today. | S | – | test: a request without a handler stops `RunAsync` with a clear message. |
| F2 Configuration in DI | Command-line arguments become part of `app.Configuration`, which is registered as `IConfiguration`; `AddOptions()`, and `app.Options<T>(section)` binds a section. `--Section:Key value` overrides a file setting. The booking app drops its manual `IConfigurationRoot` registration. | S | – | tests: a handler gets `IOptions<T>`; a command-line value wins over a file. |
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
| C1 Error codes | `Error.Conflict`, `Forbidden`, `Cancelled`. | S | – | tests for the factories. |
| C2 Behaviour infrastructure | `IPipelineBehavior<TRequest, TResponse>`, ordering, composition in the dispatcher. | S | – | tests: order, short-circuit, behaviour sees request and result. |
| C3 Exception behaviour | Move the dispatcher's `try/catch` into a behaviour; `OperationCanceledException` becomes `Error.Cancelled`. The full exception is logged (C5); the user sees a generic message with a short id that matches the log entry, not `ex.Message`. | S | C1, C2 | tests, including cancellation; dispatcher has no `try/catch`. |
| C4 Validation behaviour | Move `IValidator<T>` out of the invoker; add DataAnnotations on record parameters; all violations in one `Error.Validation`. | M | C2 | booking rules expressed as attributes or validators; old tests ported. |
| C5 Logging behaviour | `ILogger` scope with request name, outcome code and duration. | S | C2 | tests with a fake logger. |
| C6 Events | `IEvent`, `IEventHandler<T>`, `IEventCollector`, published after the command succeeds; a failing event handler does not undo the command. | M | C2 | tests for order, failure isolation, events dropped on a failed command. |
| C7 Timing (optional) | Slow-request warning threshold from configuration. | S | C5 | – |

### 3.2 params track

**Goal:** any typed input from text, for command lines and startup arguments alike.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| P1 Own project | Move parser, registry, binder and `ConsoleCommands` into `QuickConsole.Params`, depending only on Abstractions. `Help`/`Exit` stay in app. | S | – | params has no reference to Cqrs or `QuickConsole`; all tests green. |
| P2 Startup-argument records | `app.Arguments<T>()` binds `--name value` to a record with the same binder; usage line built from the record. The booking app uses `BookingArgs`. | M | P1 | tests: missing, invalid, optional, case-insensitive; booking app starts as before. |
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
| A1 `Help(Name)` | Built-in `Help(name)` passes one command to `ShowHelp`. Booking shell prints parameters. | S | P7 | tests; unknown name gives `UnknownCommand`. |
| A2 Cancellation | `ExecuteAsync` takes a `CancellationToken`; Ctrl+C cancels the running command; a second Ctrl+C at the prompt exits. | S | C3 | test with a cancelled token; manual check. |
| A3 Run modes | `run "<command>"` and `script <file> [--continue]`; `ExecuteAsync` returns the `Result`; exit codes 0, 1, 2, 70. Shorter form `app Search H1 30 SGL` for one command. | M | A2 | tests per mode and exit code; shell examples in the README. |
| A4 Output helpers | Table writer, coloured lines (off when redirected), progress indicator. The booking shell uses the table writer where it fits. | M | – | snapshot tests for each helper. |
| A5 Logging setup | `app.Logging` to configure `ILogger` providers; defaults to none. | S | C5 | logging behaviour writes through it in the sample. |
| A6 Line editing | History with arrow keys, Tab completion of names, aliases and enum values, basic editing; only when the console is interactive. | L | – | tests for the editing logic against a fake key source; manual check on Windows Terminal. |
| A7 Default shell | Optional `DefaultShell`: renders any result without app code. A collection of records becomes a table, an object becomes key/value lines, `Unit` becomes "OK", errors are coloured. Per type, the app registers an `IResultRenderer<T>`. `app.RunAsync()` without a shell type uses it. | M | – | a new app needs no shell class; snapshot tests per value shape; the booking shell stays as the custom example. |
| A8 Inline handlers | `app.Command("Ping", (int n) => ...)` and `app.Query("Hotels", (IHotelStore s) => ...)`: lambda parameters that are `IParsable<T>` become command arguments, the rest come from DI. Each becomes a generated request and handler, so pipeline, help and the startup handler check (F1) work the same. | M | A7 | tests: binding, DI parameters, help, duplicate names. |
| A9 JSON output | `--output json` writes every result and error as one JSON object per command, for scripts. Works with the default shell; custom shells may opt in. | S | A3, A7 | snapshot tests. |
| A10 Prompt for missing arguments | When required arguments are missing in interactive mode, ask for each one with its name, type and enum choices instead of failing. | M | P7 | tests against a fake input; off in run and script modes. |

### 3.4 Cross-cutting track

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| X1 Testing package | `QuickConsole.Testing`: run lines through the real app with test services; returns shell calls, results and the written transcript, which can be compared with a stored snapshot file. Port the booking shell tests. | M | A3 | a command test is 5 lines or fewer. |
| X2 Sample | `samples/HelloQuickConsole`: one query, one command, one test, about 30 lines. | S | X1 | runs in CI. |
| X3 Template | `dotnet new quickconsole` from the sample. | S | X2 | creates a building, passing solution. |
| X4 Packaging | NuGet metadata for Abstractions, Cqrs, Params, QuickConsole, Testing; CI packs; versioning rule. | S | P1 | packages install into a fresh project. |
| X5 Analyzers, generator (optional) | Build-time checks; generated registry and invokers. | L | X4 | metadata equality tests against the reflection version. |
| X6 Scaffolding | `dotnet quickconsole add query ListOrders` (a dotnet tool) writes the request, handler and test files in the project's style. | M | X3 | creates files that build and pass. |
| X7 Add-on packages (optional) | Outside the core: `QuickConsole.Storage.Json` (JSON file store plus a save-after-command behaviour) and `QuickConsole.Spectre` (renderers on Spectre.Console). Apps take them only if they want them. | L | X4, A7, C2 | each has its own sample and tests. |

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

1. **Review fixes:** F1, F2, F3, F4, then F5, F6, F7. F1, F3, F4 and F5 are done; F2 was postponed. Small, independent, and they remove surprises
   before anything is built on top.
2. **Default shell:** A7. The largest saving per new app: no shell class needed.
3. **Pipeline:** C1, C2, C3, C4, C5.
4. **Session control:** A2, A3, then A9.
5. **Params boundary:** P1, P2.
6. **Richer input and help:** P3, P4, P7, A1, A10, then P5, P6.
7. **Testing and getting started:** X1, X2, X3, X4, then A8 and X6.
8. **Events and the sample's write and read sides:** C6, S1, S2, S3.
9. **Polish:** A4, A5, A6, C7, X5, X7.

```
fixes   F1─F2─F3─F4─F5─F6─F7
cqrs                         C1─C2─C3─C4─C5 ············ C6
params                                    P1─P2 ── P3─P4─P7 ─ P5─P6
app                     A7 ············ A2─A3─A9 ─ A1 A10 ── A8 ····· A4 A5 A6
cross                                            X1─X2─X3─X4 ── X6 ··· X5 X7
sample                                                        S1─S2 S3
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
| Validation attributes cannot express a rule | logic leaks into handlers | `IValidator<T>` with DI as the escape hatch (C4) |
| Shell contract changes (A2, A3) break apps | every app's shell needs edits | do both in one release; the booking shell and the default shell (A7) are the checks |
| Default shell output does not suit an app | apps fall back to writing a whole shell | renderers per type (A7); the shell stays replaceable |
| Inline handlers (A8) grow into a second programming model | two ways to do everything | lambdas become ordinary requests and handlers; docs show moving to classes |
| Line editing differs between terminals | broken input on some consoles | only when interactive; fall back to `ReadLine` (A6) |
| Projection drift on files or external stores | stale reads | idempotent projections, rebuild at startup (S2) |

## 7. Tracking checklist

- [x] F1 handler check at startup
- [ ] F2 configuration in DI
- [x] F3 case-insensitive names
- [x] F4 blank line does not exit
- [x] F5 struct requests
- [ ] F6 constructor rejection is validation
- [ ] F7 "did you mean"
- [ ] C1 error codes
- [ ] C2 behaviour infrastructure
- [ ] C3 exception behaviour
- [ ] C4 validation behaviour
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
- [ ] A1 `Help(Name)`
- [ ] A2 cancellation
- [ ] A3 run modes
- [ ] A4 output helpers
- [ ] A5 logging setup
- [ ] A6 line editing
- [ ] A7 default shell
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
Exit()
```
