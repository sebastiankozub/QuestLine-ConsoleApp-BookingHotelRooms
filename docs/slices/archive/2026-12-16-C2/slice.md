# C2 Behaviour infrastructure

Status: done
Plan row: | C2 Behaviour infrastructure | `IPipelineBehavior<TRequest, TResponse>`, ordering, composition in the dispatcher. Behaviours are the way to wrap dispatch: since H1 the shell no longer sends, and `AddCommandeerCqrs` replaces an `IDispatcher` the app registered (`AddSingleton`, not `TryAdd`); the README says so. Decided before the M5 night run (design D37): `IPipelineBehavior<TRequest, TResponse>` in Cqrs.Abstractions with `int Order`; built-ins at -400 (Exception), -300 (Logging), -200 (Validation), -100 (Event); an app behaviour's `Order` defaults to 0 (inside the built-ins). App behaviours are registered explicitly, never scanned: `services.AddCommandeerBehavior<TBehavior>()` or `AddCommandeerBehavior(typeof(MyBehavior<,>))`, scoped per request. | S | – | tests: order, short-circuit, behaviour sees request and result; an app behaviour with the default `Order` runs inside the built-ins and a lower one outside; an unregistered behaviour class in a scanned assembly does not run; an open generic behaviour wraps every request. |

## Goal

An app developer wraps every request (or every command) in code written once, such as auditing or saving after
a successful command, by writing an `IPipelineBehavior<TRequest, TResponse>` and registering it with
`services.AddCommandeerBehavior<T>()` or `AddCommandeerBehavior(typeof(MyBehavior<,>))`; the dispatcher runs the
registered behaviours in `Order` around the handler, in the request's DI scope.

## Out of scope

- The built-in behaviours themselves: `ExceptionBehavior` (C3), `ValidationBehavior` on FluentValidation (C4),
  `LoggingBehavior` (C5), `EventBehavior` (C6). C2 only reserves their `Order` values (-400, -300, -200, -100) as
  internal constants.
- Moving the dispatcher's `try/catch` into a behaviour and `Error.Cancelled` for the caller's cancellation: C3.
  The dispatcher's catch stays as it is, and now also covers exceptions thrown by a behaviour.
- Deleting Commandeer's own `IValidator<T>` and the dispatcher's validator loop: C4. The loop stays in C2 (see
  Notes for where it runs).
- Nested dispatch in the caller's scope, the nesting limit and `BindAsync`/`MapAsync`/`Ensure`: C8.
- The booking sample's `SaveAfterCommandBehavior`: S3 (optional). The sample does not change in C2.
- Scanning for behaviours: never (D37); a behaviour class nobody registered does not run.

## Segment and rules

Segment: cqrs (`Commandeer.Cqrs.Abstractions` for the contract, `Commandeer.Cqrs` for composition and
registration). Params, Console, Cmd and Asp are untouched apart from docs.

- params and cqrs never reference each other; Abstractions gains no package (the contract uses only `Result<T>`
  and BCL types).
- The core stays small (D1, D18): behaviours are the one extension point, no new mediator features.
- Handlers return expected failures as a failed `Result` and let faults throw (D12): a behaviour that throws is
  a fault and becomes `Error.Unexpected` through the dispatcher's existing catch (C3 moves it).
- Bad declarations fail at startup: `AddCommandeerBehavior` with a type that is not a behaviour, or an open
  generic that cannot close over `<TRequest, TResponse>`, throws `ArgumentException` when registered.
- Narrowest access: `IPipelineBehavior<,>` and the two `AddCommandeerBehavior` overloads are public; the order
  constants and composition code are internal. Every member gets `///` docs.
- Framework tests do not reference `samples/`. Test request types stay private unless a test needs them as
  commands (lessons: test assemblies are scanned as apps).

## Examples

Tests are in `Commandeer.Console.Tests` (where `DispatcherTests` and `CommandQueryDispatcherTests` live), new
class `PipelineBehaviorTests`. Each row builds a `ServiceCollection` with `AddCommandeerCqrs(...)` and the
behaviours the row names; behaviours append to a shared trace list so order is visible.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | behaviours `A` (`Order` -10), `B` (default `Order`), `C` (default `Order`) registered as `B`, `A`, `C` | `QueryAsync(new Ping(1))` | the trace is `A>`, `B>`, `C>`, `handler`, `<C`, `<B`, `<A`: ascending `Order`, equal orders in registration order | `PipelineBehaviorTests.Behaviours_run_in_ascending_order_around_the_handler` | [x] |
| 2 | a behaviour that records the request it got and the result `next()` returned, then returns that result with a different value | `QueryAsync(new Ping(5))` | it saw `Ping(5)` and the handler's success; the caller gets the behaviour's replaced value | `PipelineBehaviorTests.Behaviour_sees_request_and_result` | [x] |
| 3 | an outer behaviour that returns `Error.Forbidden("no")` without calling `next`, and an inner one | `QueryAsync(new Ping(1))` | the result is that `Forbidden` failure; neither the inner behaviour nor the handler ran | `PipelineBehaviorTests.Behaviour_that_skips_next_short_circuits` | [x] |
| 4 | three behaviours: one at `BehaviorOrder.Exception` (-400, standing in for a built-in), one with the default `Order`, one at -500; registered default first | `QueryAsync(new Ping(1))` | the trace is -500, -400, default, handler: an app behaviour with the default `Order` runs inside the built-ins and a lower one outside them | `PipelineBehaviorTests.Default_order_runs_inside_the_builtins_and_lower_outside` | [x] |
| 5 | a behaviour class in the test assembly that is never registered; `AddCommandeerCqrs(testAssembly)` | `QueryAsync(new Ping(1))` | the handler's result; the class was never constructed or called (its static counter is 0) | `PipelineBehaviorTests.Unregistered_behaviour_in_a_scanned_assembly_does_not_run` | [x] |
| 6 | `AddCommandeerBehavior(typeof(TraceAll<,>))`; a query, a command without value and a command with a value | each is sent typed, and one through `IDispatcher.SendAsync(object)` | the open generic behaviour wrapped all four, with the right request type each time | `PipelineBehaviorTests.Open_generic_behaviour_wraps_every_request` | [x] |
| 7 | `AddCommandeerBehavior(typeof(CommandsOnly<,>))` where `CommandsOnly<TRequest, TResponse>` has `where TRequest : ICommand` | a command and a query are sent | it wrapped the command only; the query reached its handler without it (a behaviour can act on commands only, cqrs doc 3.1) | `PipelineBehaviorTests.Behaviour_constrained_to_commands_skips_queries` | [x] |
| 8 | a behaviour and a handler that both take the scoped `ScopeMarker`; behaviour registered with `AddCommandeerBehavior<T>()` | two requests are sent | within a request the behaviour and the handler see the same marker; the second request gets a new marker and a new behaviour instance | `PipelineBehaviorTests.Behaviour_is_resolved_in_the_request_scope` | [x] |
| 9 | a validator for `Ping` that fails for `Value <= 0`, and a tracing behaviour | `QueryAsync(new Ping(0))` | the validator's `Validation` failure; the behaviour did not run (validators still run before the behaviours until C4, see Notes) | `PipelineBehaviorTests.Failed_validation_does_not_reach_behaviours` | [x] |
| 10 | a behaviour that throws `InvalidOperationException("boom")`; another that awaits `next` with the caller's token already cancelled and the handler calling `ThrowIfCancellationRequested` | each request is sent | the throw becomes `Error.Unexpected` (as a handler's does today); the caller's cancellation is thrown as `OperationCanceledException`, unchanged | `PipelineBehaviorTests.Exception_in_a_behaviour_is_handled_as_a_handlers` | [x] |
| 11 | `AddCommandeerBehavior(typeof(string))`, `AddCommandeerBehavior<NotABehaviour>()` (a class implementing no `IPipelineBehavior<,>`), and `AddCommandeerBehavior(typeof(OneParam<>))` (an open generic with one type parameter) | each is registered | `ArgumentException` naming the type and saying it must implement `IPipelineBehavior<TRequest, TResponse>` (with two type parameters for an open generic) | `PipelineBehaviorTests.Type_that_is_not_a_behaviour_fails_at_registration` | [x] |
| 12 | the app registers its own `IDispatcher` before calling `AddCommandeerCqrs` | `GetRequiredService<IDispatcher>()` | Commandeer's dispatcher (the same instance as `ICommandDispatcher`), not the app's: wrapping dispatch is a behaviour's job | `PipelineBehaviorTests.AddCommandeerCqrs_replaces_an_app_dispatcher` | [x] |

## Approach

1. `Commandeer.Cqrs.Abstractions/PipelineBehavior.cs` (new): public
   `IPipelineBehavior<in TRequest, TResponse> where TRequest : IRequest<TResponse>` with
   `int Order => 0;` (default interface member) and
   `Task<Result<TResponse>> HandleAsync(TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)`.
2. `Commandeer.Cqrs/BehaviorOrder.cs` (new, internal static): `Exception = -400`, `Logging = -300`,
   `Validation = -200`, `Event = -100`, `App = 0`, for C3–C6.
3. `Commandeer.Cqrs/Dispatcher.cs`: in `Invoker<TRequest, TResponse>.InvokeAsync`, after the validator loop,
   resolve `IEnumerable<IPipelineBehavior<TRequest, TResponse>>` from the request's scope, sort them stably by
   `Order` (`OrderBy` is stable, so equal orders keep registration order) and fold them around the handler call,
   outermost first. The missing-handler check stays inside the innermost step. Update the class's docs.
4. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: `AddCommandeerBehavior<TBehavior>()` registers
   `TBehavior` as scoped under every closed `IPipelineBehavior<,>` it implements;
   `AddCommandeerBehavior(Type)` does the same for a closed type, and for an open generic with two type
   parameters registers `services.AddScoped(typeof(IPipelineBehavior<,>), type)`. Anything else throws
   `ArgumentException`. Scanning in `AddCommandeerCqrs` stays as it is (no behaviours). Docs on
   `AddCommandeerCqrs` say it replaces an `IDispatcher` registered before it.
5. Update `///` docs that describe the pipeline: `IRequestHandler.HandleAsync`, `ICommandDispatcher`,
   `IQueryDispatcher`, `IDispatcher` (behaviours wrap the handler).
6. `Commandeer.Console.Tests/PipelineBehaviorTests.cs` (new): rows 1–12, test first.
7. Check `Commandeer.Architecture.Tests`: no new package or reference, so no row changes; run it.

Nothing is deleted in C2.

## Docs

- `docs/user-guide/dispatcher-only.md`: a section "Wrapping every request" with a behaviour example
  (commands only, via a constraint), `AddCommandeerBehavior`, `Order` (default 0, inside the built-ins; lower to
  run outside), scoped per request, never scanned; and that `AddCommandeerCqrs` replaces an app's own
  `IDispatcher`.
- `docs/user-guide/README.md`: the package table's Abstractions and Cqrs rows name `IPipelineBehavior` and
  `AddCommandeerBehavior`; the pipeline sketch shows the behaviours.
- `Commandeer.Console/README.md`: the pipeline line under "how it fits" (line 31), the status row "Pipeline
  behaviours, logging" (behaviours done, built-ins and logging to come), and the note "To wrap every request
  ... wait for pipeline behaviours (C2)" becomes how to do it now, keeping that `AddCommandeerCqrs` replaces an
  `IDispatcher` the app registered.
- `docs/commandeer-framework-design.md` 4.2: the "Today the dispatcher runs ..." sentence says behaviours are
  composed since C2 and the built-ins follow in C3–C6.
- `docs/commandeer-cqrs.md`: row "Cross-cutting behaviour written once" becomes partly done (behaviours since
  C2; validation and exceptions still in the dispatcher until C3/C4); 2.2 mentions behaviours; 3.1 marks C2 done.

## Manual check

- `dotnet build` and `dotnet test` (includes `SmokeScriptTests`; the booking output is unchanged, so
  `smoke.expected.txt` does not change).
- `pwsh scripts/night/nightctl.ps1 gate`.
- The smoke script by hand from `samples/BookingApp/ConsoleBookingApp` (plan section 8): same output as before,
  exit code 2.
- Nothing needs a person: no window or chart is involved.

## Notes

- Decided overnight: the behaviour's method is
  `HandleAsync(TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)` and
  `Order` is a default interface member returning 0, because D37 names the interface and `Order` but not the
  method; `HandleAsync` follows the handlers' own naming (`IRequestHandler.HandleAsync`), and a plain `Func`
  avoids inventing a public delegate type name.
- Decided overnight: until C4, Commandeer's own validators keep running before any behaviour (outside the chain),
  because D37 says an app behaviour with the default `Order` "sees only valid requests"; C4 moves validation into
  `ValidationBehavior` at -200, after which a behaviour below -200 sees invalid requests too.
- Decided overnight: behaviours with the same `Order` run in registration order, because the plan and D37 give
  no tie-break and registration order is what `IEnumerable<T>` from DI gives (a stable sort keeps it).
- Decided overnight: the dispatcher's existing catch (outside every behaviour) also turns a behaviour's exception
  into `Error.Unexpected`, because C3 is the slice that changes exception handling and the lesson "read the
  layer below" says not to add a second catch.
- Decided overnight: `AddCommandeerBehavior` with a type that is not a behaviour throws `ArgumentException` at
  registration, because the slice rules say bad declarations fail at startup.
- Row 7 relies on Microsoft.Extensions.DependencyInjection skipping an open generic whose constraints the
  closed service type does not meet when resolving `IEnumerable<T>`; the solution uses
  `Microsoft.Extensions.DependencyInjection` 9.0.0, which does. If it does not hold, the row's test shows it.
- Examples approved overnight: they follow the plan row, D37 and the slice rules (12 rows for an S slice: rows
  6/7 and 10–12 cover the plan's "open generic" and the startup and README promises).
- Implemented overnight: rows 5, 9 and 12 passed at red (no behaviour ran yet; `AddCommandeerCqrs` already added
  its dispatcher last, so it wins over an app's); the other nine failed on their assertions. Approach steps 1–7
  done: every file named was changed except `Commandeer.Architecture.Tests`, which needed no row (no new package
  or reference) and passes. `AddCommandeerBehavior(Type)` also refuses an open generic whose two type parameters
  are not `IPipelineBehavior<,>`'s own, in order, because DI would close it over the wrong arguments.
- Manual check run overnight: `dotnet build` 0 warnings, `dotnet test` green, `nightctl gate` green; the smoke
  script with `-p --script ../scripts/smoke.cmdr --continue` exits 2 and matches `smoke.expected.txt` except the
  `Search` dates, which follow today's date (the expected file uses the test's fixed clock, 2027-01-10).
- Review (overnight, two reviewers): no must-fix findings. All 12 rows are exercised as written and no test is
  bent to pass; composition (stable `OrderBy`, fold over the reversed list, missing-handler check innermost)
  and `AddCommandeerBehavior(Type)`'s validation are sound; scope and conventions match this slice.
- Fixed at close: the user guide's `Order` bullet now says a behaviour below -200 sees invalid requests only
  from C4 on, says "declare" rather than "override", and adds that a closed behaviour for a base or interface
  request type (`IPipelineBehavior<IAuditable, Unit>`) does not wrap derived requests, because MS DI applies
  no variance to `IEnumerable<T>`; the open generic with a constraint is the supported route.
- Left for C4 (added to its plan row): `IPipelineBehavior.Order`'s doc says the default "sees only valid
  requests", which holds until C4 only because validators run before all behaviours; C4 re-words it.
- Review nits kept as they are: nothing stops a behaviour from calling `next()` twice (the handler then runs
  twice in the same scope; the XML doc says "call next once"); `BehaviorOrder.App = 0` is not used yet
  (reserved for C3–C6); `AddCommandeerBehavior(Type)` checks `behaviorType` for null but not `services`, as
  the other extensions in the file do.
- Closed overnight (2026-12-16): `nightctl gate` green with 0 warnings (Console.Tests 163, Cmd.Tests 295,
  Asp.Tests 52, Cqrs.Abstractions.Tests 25, Architecture.Tests 21, ConsoleBookingAppTest 87, WeatherWebTest
  33, WeatherSampleTest 30, WeatherDesktopTest 20, BookingAppTest 4); no `*.json.saved` files.
