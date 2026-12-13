# QuickConsole: implementation plan

Plan for building the framework described in [quickconsole-framework-design.md](quickconsole-framework-design.md).
The work is split into one track per segment (**cqrs**, **params**, **app**), a cross-cutting track, and a
sample track for the booking app, which shows the framework in use but is not part of it.

## 1. How the work is organised

* **Tracks** follow the segments, so each slice touches one segment where possible.
* **Slices** are small vertical pieces. Each slice:
  * is deliverable on its own branch or commit,
  * leaves `dotnet build` and `dotnet test` green,
  * keeps the booking sample (`samples/BookingApp`) runnable (checked with the smoke script in section 7),
  * names what it deletes, so no old and new approaches live side by side for long.
* **Sizes** are relative effort for one developer: **S** ≈ half a day, **M** ≈ 1–2 days,
  **L** ≈ 3–5 days. They are for ordering and spotting oversized slices, not commitments.

### Definition of done (every slice)

1. Tests for new behaviour, including failure paths, and every new test seen failing against the old
   behaviour where that makes sense.
2. `dotnet build` has 0 warnings in the touched projects. `dotnet test` is green.
3. The sample app smoke script (section 7) gives the expected output.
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

---

## 3. Tracks

### 3.1 cqrs track

**Goal:** cross-cutting behaviour written once around every request, and events. Persistence stays the
app's business: no unit of work or repositories in the framework.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| C1 Error codes | `Error.Conflict`, `Forbidden`, `Cancelled`. | S | – | tests for the factories. |
| C2 Behaviour infrastructure | `IPipelineBehavior<TRequest, TResponse>`, ordering, composition in the dispatcher. | S | – | tests: order, short-circuit, behaviour sees request and result. |
| C3 Exception behaviour | Move the dispatcher's `try/catch` into a behaviour; `OperationCanceledException` becomes `Error.Cancelled`. | S | C1, C2 | tests, including cancellation; dispatcher has no `try/catch`. |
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
| P4 Named arguments | `key=value`, mixed after positional ones; unknown or duplicate names fail. | M | P3 | table-driven tests. |
| P5 Rest parameters | a last `T[]` parameter takes the remaining values. | S | P3 | tests. |
| P6 Converters | `ICommandArgumentConverter<T>` for types that are not `IParsable<T>`, registered in the app. | S | P1 | tests; registry accepts such parameters. |
| P7 Descriptions | `[Description]` on records and parameters; `CommandInfo` lists parameters with type, default and description. | S | P1 | tests. |

### 3.3 app track

**Goal:** everything around the prompt that every console app needs, without taking output away from
the app.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| A1 `Help(Name)` | Built-in `Help(name)` passes one command to `ShowHelp`. Booking shell prints parameters. | S | P7 | tests; unknown name gives `UnknownCommand`. |
| A2 Cancellation | `ExecuteAsync` takes a `CancellationToken`; Ctrl+C cancels the running command; a second Ctrl+C at the prompt exits. | S | C3 | test with a cancelled token; manual check. |
| A3 Run modes | `run "<command>"` and `script <file> [--continue]`; `ExecuteAsync` returns the `Result`; exit codes 0, 1, 2, 70. | M | A2 | tests per mode and exit code; shell examples in the README. |
| A4 Output helpers | Table writer, coloured lines (off when redirected), progress indicator. The booking shell uses the table writer where it fits. | M | – | snapshot tests for each helper. |
| A5 Logging setup | `app.Logging` to configure `ILogger` providers; defaults to none. | S | C5 | logging behaviour writes through it in the sample. |
| A6 Line editing | History with arrow keys, Tab completion of names and aliases, basic editing; only when the console is interactive. | L | – | tests for the editing logic against a fake key source; manual check on Windows Terminal. |

### 3.4 Cross-cutting track

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| X1 Testing package | `QuickConsole.Testing`: run lines through the real app with test services; returns shell calls and results. Port the booking shell tests. | M | A3 | a command test is 5 lines or fewer. |
| X2 Sample | `samples/HelloQuickConsole`: one query, one command, one test, about 30 lines. | S | X1 | runs in CI. |
| X3 Template | `dotnet new quickconsole` from the sample. | S | X2 | creates a building, passing solution. |
| X4 Packaging | NuGet metadata for Abstractions, Cqrs, Params, QuickConsole, Testing; CI packs; versioning rule. | S | P1 | packages install into a fresh project. |
| X5 Analyzers, generator (optional) | Build-time checks; generated registry and invokers. | L | X4 | metadata equality tests against the reflection version. |

### 3.5 Sample track (booking app)

**Goal:** show real write and read sides built on the framework. Nothing here goes into the framework.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| S1 `BookRoom` | Write port `IBookingStore`; availability check, `Error.Conflict` when full, raises `RoomBooked`. Remove the placeholder `TestCommand` and `QueryAutoAdded`. | M | C6 | book a room, then `Availability` shows one less. |
| S2 Read model | `IAvailabilityReader` built at startup and updated by `RoomBooked`; `Search` and `Availability` read from it, and query handlers no longer take `IDataContext`. | M | S1 | same results as the calculation for the sample data; replaying an event changes nothing. |
| S3 Save after commands (optional) | The sample's own `SaveAfterCommandBehavior`, as an example of an app-level behaviour. | S | C2 | saves only after successful commands; `Save()` still works. |

---

## 4. Suggested order

The first group gives the largest gain for every new command; later groups can run in parallel by track.

1. **Pipeline:** C1, C2, C3, C4, C5.
2. **Params boundary:** P1, P2.
3. **Session control:** A2, A3.
4. **Richer input and help:** P3, P4, P7, A1, then P5, P6.
5. **Testing and getting started:** X1, X2, X3, X4.
6. **Events and the sample's write and read sides:** C6, S1, S2, S3.
7. **Polish:** A4, A5, A6, C7, X5.

```
cqrs    C1─C2─C3─C4─C5 ··········· C6
params            P1─P2 ── P3─P4─P7 ─ P5─P6
app                    A2─A3 ─────── A1 ······ A4 A5 A6
cross                        X1─X2─X3─X4 ······ X5
sample                                       S1─S2 S3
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
| Shell contract changes (A2, A3) break apps | every app's shell needs edits | do both in one release; the booking shell is the check |
| Line editing differs between terminals | broken input on some consoles | only when interactive; fall back to `ReadLine` (A6) |
| Projection drift on files or external stores | stale reads | idempotent projections, rebuild at startup (S2) |

## 7. Tracking checklist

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
- [ ] X1 testing package
- [ ] X2 sample
- [ ] X3 template
- [ ] X4 packaging
- [ ] X5 analyzers, generator (optional)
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
