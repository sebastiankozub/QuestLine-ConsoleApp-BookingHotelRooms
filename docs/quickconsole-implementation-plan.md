# QuickConsole: implementation plan

> **Direction (December 2026):** QuickConsole owns the input side of a console app and the app's shell
> calls `Send` and displays. Slices that put output into the framework (M2.4 formatting, M2.5 help
> text) are dropped.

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
| **M0** Baseline | `Result` model, dispatcher fixes | done | – |
| **M1** Typed requests and dispatcher | `ICommand`/`IQuery` records and handlers run through `IDispatcher` | done | M0 |
| **M2** Text to request | binder, converters, command registry | mostly done | M1 |
| **M3** Pipeline | validation, logging, exception mapping as behaviours | M | M1 |
| **M4** App builder and shell | framework owns input; the app sends and displays | done | M2 |
| **M5** Write/read sides and events | unit of work, events, read-model projection, `BookRoom` | L | M3 |
| **M6** Packaging | template and NuGet packages | S | M4 |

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

## M2 Text to request

**Goal:** a command needs only a record and a handler; arguments are bound and converted.

| Slice | Content | Size | Done when |
|---|---|---|---|
| 2.1 Argument binder | Positional binding using `IParsable<T>`, enums, nullable and optional parameters. | M | done |
| 2.2 `DateRange` | `yyyyMMdd` or `yyyyMMdd-yyyyMMdd`, reversed ends swapped. | S | done |
| 2.3 Parser upgrade | Quoted values with commas; named arguments (`key=value`); rest parameters (`T[]`). | M | parser tests, including the existing cases. |
| 2.4 Parameter descriptions | `[Description]` exposed through `CommandInfo`, so an app can show `Help(Name)`. | S | tests. |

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

## M4 App builder and shell (done)

`QuickConsoleApp` reads startup arguments, registers CQRS and runs the prompt loop with `Help` and
`Exit`. `ConsoleBookingApp` implements `IConsoleShell` in `BookingShell`, which sends the requests and
writes all output. The framework writes nothing and has no booking names.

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

## M6 Packaging

| Slice | Content | Size | Done when |
|---|---|---|---|
| 6.1 Template | `dotnet new quickconsole` with a sample shell, query, command and test. | S | creates a building, passing solution. |
| 6.2 Packaging | NuGet metadata for `Abstractions`, `Cqrs`, `QuickConsole`; CI packs. | S | the packages install into a fresh project. |
| 6.3 Analyzers, source generator (optional) | build-time checks; generated registry. | L | – |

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
| Validation by attributes cannot express a rule | logic leaks into handlers | `IValidator<T>` with DI as the escape hatch (M3.4) |
| Projection drift on files or external stores | stale reads | idempotent projections, and a rebuild-at-startup option (M5.4–5.5) |

## 4. Suggested order of work

1. M3 pipeline.
2. M2.3 and 2.4.
3. M5.
4. M6.

## 5. Tracking checklist

- [x] M0 baseline
- [ ] M1.1 contracts (done except the extra error codes)
- [x] M1.2 dispatcher
- [x] M1.3 command registry
- [x] M1.5 alias resolution
- [x] M2.1 argument binder
- [x] M2.2 `DateRange`
- [ ] M2.3 parser upgrade
- [ ] M2.4 parameter descriptions
- [ ] M3.1 behaviour infrastructure
- [ ] M3.2 exception behaviour
- [ ] M3.3 logging behaviour
- [ ] M3.4 validation behaviour (the dispatcher already runs `IValidator<T>`; DataAnnotations open)
- [ ] M3.5 timing (optional)
- [x] M4 app builder and shell
- [ ] M5.1 unit of work
- [ ] M5.2 events
- [ ] M5.3 `BookRoom`
- [ ] M5.4 read model
- [ ] M5.5 consistency notes
- [ ] M6.1 template
- [ ] M6.2 packaging
- [ ] M6.3 analyzers, source generator (optional)

## 6. Smoke script for the sample app

Run from `ConsoleBookingApp` after every slice. Expected output is unchanged unless the slice says
otherwise .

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
