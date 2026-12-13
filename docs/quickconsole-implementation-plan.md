# QuickConsole: implementation plan

Plan for building the framework described in [quickconsole-framework-design.md](quickconsole-framework-design.md).

## 1. How the work is organised

* **Milestones** (M0–M6) are outcomes that leave the repository in a better, working state.
* **Slices** are vertical, small pieces inside a milestone. Each slice:
  * is deliverable on its own branch or commit,
  * leaves `dotnet build` and `dotnet test` green,
  * keeps `ConsoleBookingApp` runnable (checked with the smoke script in section 6),
  * names what it deletes, so no old and new approaches live side by side for long.
* **Sizes** are relative effort for one developer: **S** ≈ half a day, **M** ≈ 1–2 days,
  **L** ≈ 3–5 days. They are rough and are meant for ordering and spotting oversized slices, not for
  commitments.

### Definition of done (every slice)

1. Tests for new behaviour, including failure paths, and every new test seen failing against the old
   behaviour where that makes sense.
2. `dotnet build` has 0 warnings in the touched projects. `dotnet test` is green.
3. The sample app smoke script (section 6) gives the expected output.
4. `QuickConsole/README.md` and the design doc are updated if behaviour or public API changed.
5. One commit (or a small series) with a message that says what and why.

### Overview

| Milestone | Outcome | Size | Depends on |
|---|---|---|---|
| **M0** Baseline | `Result` model, dispatcher fixes, booking commands on handlers | done | – |
| **M1** Typed requests and dispatcher | `ICommand`/`IQuery` records and handlers run through `IDispatcher` | L | M0 |
| **M2** Binding, formatting, help | write a command with a record + handler only; auto help | L | M1 |
| **M3** Pipeline | validation, logging, exception mapping as behaviours | M | M1 |
| **M4** Host, I/O, modes | Generic Host, `IConsoleIO`, cancellation, single-command and script modes, framework is generic | L | M2 |
| **M5** Write/read sides and events | unit of work, events, read-model projection, `BookRoom` | L | M3 |
| **M6** Developer experience | `QuickConsole.Testing`, template, sample app, packaging | M | M4 (M5 for the full sample) |

M2 and M3 can run in parallel after M1. M5 needs M3 (pipeline). M6 starts after M4 and finishes
last.

```
M0 ─▶ M1 ─┬─▶ M2 ─▶ M4 ─┬─▶ M6
          └─▶ M3 ─▶ M5 ─┘
```

---

## M0 Baseline (done)

On `master` and the `result-type` branch:

* line parser, `CommandLineProcessor` fixes (unknown command, malformed input, exception mapping,
  `Help()`);
* `QuickConsole.Abstractions` with `Error`, `Result`, `Result<T>`, `Unit` and tests;
* handler base classes return `Result`; validators and `RoomAvailabilityService` return `Result`;
* `Search`, `Availability`, `Save` migrated; legacy `IOldCommandHandler` model removed;
* 87 tests.

**Open item before M1:** merge `result-type` into `master`.

---

## M1 Typed requests and dispatcher

**Goal:** a request record and a handler class run through `IDispatcher`, next to the existing
handlers. Nothing user-visible changes yet.

| Slice | Content | Size | Done when |
|---|---|---|---|
| 1.1 Contracts | In `QuickConsole.Abstractions`: `IRequest<T>`, `ICommand`, `ICommand<T>`, `IQuery<T>`, `IRequestHandler`, `ICommandHandler`, `IQueryHandler`, `IDispatcher`. Add `Error.Conflict`, `Forbidden`, `Cancelled`. | S | contracts compile; unit tests for new error codes. |
| 1.2 Dispatcher | New project `QuickConsole.Cqrs`. `Dispatcher` resolves the handler from a new DI scope, caches the invoker per request type, passes `CancellationToken`. `AddQuickCqrs(params Assembly[])` registers handlers by scanning explicit assemblies. | M | tests: handler found, scope per request, missing handler returns a clear failed `Result`, cancellation. |
| 1.3 Command registry | In `QuickConsole`: `[ConsoleCommand]`, `CommandDescriptor`, `CommandRegistry` built from request types (name from type, aliases, description). Duplicate names or aliases fail at startup. | M | tests for naming rules and clash detection. |
| 1.4 Bridge | `CommandLineProcessor` asks the registry first, then the old handlers. New requests take no arguments in this slice (`Save`-style). | S | `TestCommand` rewritten as a record + handler and still works; old handlers unaffected. |
| 1.5 Alias resolution | Replace `IsAlias` with registry aliases plus a configuration dictionary (`UserInterface:CommandsAliases`). Remove `Search`/`Availability` from `UserInterfaceCommandsOptions`. | S | `Availa(...)` still works; options class has no booking names. |

**Risks:** reflection on generic interfaces is easy to get subtly wrong. Mitigate with focused
dispatcher tests for inherited records, handlers with constructor dependencies, and open-generic
registrations.

---

## M2 Binding, formatting, help

**Goal:** a command needs only a record and a handler; arguments are bound and converted, output is
formatted, `Help` is generated.

| Slice | Content | Size | Done when |
|---|---|---|---|
| 2.1 Argument binder | Positional binding to the record constructor using `IParsable<T>`, enums, nullable and optional parameters. `Error.Parse` messages name the parameter and show usage. | M | table-driven tests: valid, too few/many, wrong type, defaults. |
| 2.2 Converters | `ICommandArgumentConverter<T>` plus a `DateRange` type (`yyyyMMdd` or `yyyyMMdd-yyyyMMdd`, reversed ranges swapped). | S | the single-date and range cases from `AvailabilityCommandParserTests` pass against `DateRange`. |
| 2.3 Parser upgrade | Quoted values with commas; named arguments (`key=value`); rest parameters (`T[]`). | M | parser tests, including the existing `LineCommandParser` cases. |
| 2.4 Formatting | `IResultFormatter<T>`; default formatters for scalar, record and collection of records (aligned table); `OK` for `Unit`; failed results as `Failed [Code]: message`. | M | snapshot tests for each default. |
| 2.5 Help | Generated `Help()` and `Help(Name)` from the registry: description, aliases, parameters with types and `[Description]`. | S | tests, and the help text for `Search` reads correctly. |
| 2.6 Migrate booking queries | `SearchQuery`, `AvailabilityQuery` as records with handlers and (if needed) formatters; remove `SearchQueryHandler`, `AvailabilityQueryHandler`, the static validators (validation moves to M3), `CommandInputRules`. | M | smoke script output identical to before except the `Help()` text; old tests ported. |
| 2.7 Remove old base classes | Delete `QueryHandler<T>`, `CommandHandler<T>`, `HandlerPipeline`, `FailureHandlerResult`, `CommandHandlerResult`, `QueryHandlerResult`, `IHandler`. Registry becomes the only path. | S | build green; no references left. |

**Risks:** the default table formatter can balloon. Keep it to property names and `ToString()` per
cell, with column alignment only. Anything fancier is a custom formatter.

---

## M3 Pipeline

**Goal:** cross-cutting behaviour written once, around every request.

| Slice | Content | Size | Done when |
|---|---|---|---|
| 3.1 Behaviour infrastructure | `IPipelineBehavior<TRequest, TResponse>`, ordering, composition in the dispatcher. | S | tests: order, short-circuit, behaviour sees request and result. |
| 3.2 Exception behaviour | Unexpected exceptions become `Error.Unexpected`; `OperationCanceledException` becomes `Error.Cancelled`. Replaces the `try/catch` in the old pipeline. | S | tests, including cancellation. |
| 3.3 Logging behaviour | `ILogger` scope with request name, outcome code, duration. | S | tests with a fake logger. |
| 3.4 Validation behaviour | DataAnnotations on record parameters, and `IValidator<T>` for rules that need services. All violations returned in one `Error.Validation`. | M | the booking rules (id length, past dates, end before start) expressed as attributes or validators; their old tests ported. |
| 3.5 Timing and diagnostics (optional) | slow-request warning threshold from configuration. | S | – |

---

## M4 Host, I/O, modes

**Goal:** a normal .NET host app, generic framework, scriptable.

| Slice | Content | Size | Done when |
|---|---|---|---|
| 4.1 `IConsoleIO` | `ReadLineAsync`, `Write`, `WriteLine`; `SystemConsoleIO` implementation. `ConsoleAppInterface` uses it; banner text comes from options (`Title`). | S | REPL loop covered by tests with a scripted fake. |
| 4.2 Generic Host | `QuickConsoleApp.CreateBuilder(args)`, `AddQuickConsole(...)` registering the REPL as a hosted service; `Exit()` uses `IHostApplicationLifetime`. Options validated on start. | M | the sample app starts through the builder; `Environment.Exit` is gone. |
| 4.3 Cancellation | Ctrl+C cancels the running command and returns to the prompt; a second Ctrl+C exits. | S | manual check plus a test using a cancelled token. |
| 4.4 Single-command and script modes | `run "<command>"` and `script <file>`, with exit codes (0, 1, 2, 70). | M | tests; shell examples documented. |
| 4.5 Make the library generic | Remove `ConsoleBookingAppArgsParser`, `RunCommandArgsManager`, `RunCommandArgsParser`, `QuickRunCommandArgs`, `InternalsVisibleTo ConsoleBookingAppTest`. The sample reads `--hotels`/`--bookings` through configuration. Fix the registration problems from the README (captive dependencies, `Dictionary<string,string>` in DI, double `AddQuickRunCommandArgs`). | M | `QuickConsole` has no reference to bookings, hotels or the sample's names (checked with a grep in CI). |

---

## M5 Write and read sides, events

**Goal:** real CQRS behaviour in the sample app.

| Slice | Content | Size | Done when |
|---|---|---|---|
| 5.1 Unit of work | `IUnitOfWork`; `UnitOfWorkBehavior` for commands only. Sample: `DataContext` implements it; the manual `Save()` command is removed. | S | tests: commits only on success, never for queries, absent registration is fine. |
| 5.2 Events | `IEvent`, `IEventHandler<T>`, `IEventCollector`, publish-after-commit behaviour; a failing event handler is reported and logged without undoing the command. | M | tests for order, failure isolation, events dropped on a failed command. |
| 5.3 `BookRoom` command | New command with availability check, `Error.Conflict` when full, raises `RoomBooked`. | M | tests; manual: book a room, then `Availability` shows one less. |
| 5.4 Read model | `IAvailabilityReader` backed by an in-memory table built at startup and updated by `RoomBooked`. `Search` and `Availability` read from it. | M | results identical to the calculation-based version for the sample data; projection is idempotent (tested by replaying an event). |
| 5.5 Documentation of consistency | Short section on idempotent projections and the file or external-store caveat. | S | – |

---

## M6 Developer experience and packaging

| Slice | Content | Size | Done when |
|---|---|---|---|
| 6.1 `QuickConsole.Testing` | `QuickConsoleTestHost`, `FakeConsoleIO`, assertion helpers. Port the framework's own end-to-end tests to it. | M | a command test is 5 lines or fewer. |
| 6.2 Sample app | `samples/HelloQuickConsole` (about 30 lines: one query, one command, one test) and the booking app as the larger example. | S | both run in CI. |
| 6.3 Template | `dotnet new quickconsole`. | S | creates a building, passing solution. |
| 6.4 Packaging | NuGet metadata for `Abstractions`, `Cqrs`, `QuickConsole`, `Testing`; CI builds and packs; versioning rule. | S | `dotnet pack` output installs into a fresh project. |
| 6.5 Analyzers (optional) | Duplicate command name, handler without request, parameter without converter, reported at build time. | M | – |
| 6.6 Source generator (optional) | Generated registry and invokers matching the reflection metadata; enables trimming. | L | metadata equality tests against the reflection registry. |

---

## 2. Cross-cutting rules

* **Branching:** one branch per milestone, one commit per slice, merged to `master` locally or by
  pull request when the milestone is green.
* **Compatibility inside a milestone:** old and new handler paths may coexist only until the slice that
  deletes the old one (2.7 is the main one). Each milestone lists what it deletes.
* **Naming:** keep `QuickConsole` as the framework name. New packages are `QuickConsole.*`.
* **Breaking changes:** the framework is not released yet, so signatures may change freely until M6.4.
  After that, follow semantic versioning.

## 3. Risks

| Risk | Impact | Mitigation |
|---|---|---|
| Reflection invoker bugs | handlers not found or called wrongly | small dispatcher with thorough tests first (M1.2); source generator later reuses the same tests |
| Scope creep in the default formatter | M2 grows | limit to table, record and scalar; custom formatter for anything else |
| Two handler models coexisting too long | confusion, duplicated tests | M2.6–2.7 are scheduled right after the binder |
| Host migration changes startup order | sample app fails on start | M4.2 is its own slice with a smoke check |
| Validation by attributes cannot express a rule | logic leaks into handlers | `IValidator<T>` with DI as the escape hatch (M3.4) |
| Projection drift on files or external stores | stale reads | idempotent projections, and a rebuild-at-startup option (M5.4–5.5) |

## 4. Suggested order of work

1. Merge `result-type`.
2. M1 slices 1.1 → 1.5.
3. M2 slices 2.1 → 2.7 (M3.1–3.2 can be done in between).
4. M3 remaining slices.
5. M4.
6. M5.
7. M6.

First deliverable that changes day-to-day work: end of **M2.6**, where a new command is a record plus a
handler.

## 5. Tracking checklist

- [x] M0 merge `result-type` into `master`
- [ ] M1.1 contracts (done except the extra error codes)
- [x] M1.2 dispatcher
- [x] M1.3 command registry
- [x] M1.4 bridge (not needed: all handlers moved in one step)
- [x] M1.5 alias resolution
- [x] M2.1 argument binder
- [x] M2.2 converters and `DateRange`
- [ ] M2.3 parser upgrade
- [ ] M2.4 formatting (`IResultFormatter` and plain defaults done; table layout open)
- [ ] M2.5 help
- [x] M2.6 migrate booking queries
- [x] M2.7 remove old base classes
- [ ] M3.1 behaviour infrastructure
- [ ] M3.2 exception behaviour
- [ ] M3.3 logging behaviour
- [ ] M3.4 validation behaviour (the dispatcher already runs `IValidator<T>`; DataAnnotations open)
- [ ] M3.5 timing (optional)
- [ ] M4.1 `IConsoleIO`
- [ ] M4.2 Generic Host
- [ ] M4.3 cancellation
- [ ] M4.4 single-command and script modes
- [ ] M4.5 generic library
- [ ] M5.1 unit of work
- [ ] M5.2 events
- [ ] M5.3 `BookRoom`
- [ ] M5.4 read model
- [ ] M5.5 consistency notes
- [ ] M6.1 testing package
- [ ] M6.2 sample app
- [ ] M6.3 template
- [ ] M6.4 packaging
- [ ] M6.5 analyzers (optional)
- [ ] M6.6 source generator (optional)

## 6. Smoke script for the sample app

Run from `ConsoleBookingApp` after every slice. Expected output is unchanged unless the slice says
otherwise (the `Help()` text changes in M2.5).

```powershell
cd E:\repos\Guestline
dotnet build
dotnet test
```

```powershell
cd E:\repos\Guestline\ConsoleBookingApp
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
