# C8 Chaining in code

Status: done
Plan row: | C8 Chaining in code | Two ways to chain requests in C# (design 4.4). **Composition at the call site:** `BindAsync`, `MapAsync` and `Ensure` on `Task<Result<T>>` in Cqrs.Abstractions, so `await commands.SendAsync(a).BindAsync(id => queries.QueryAsync(new B(id)))` stops at the first failure. **Nested dispatch:** a request sent from inside a handler runs in the caller's DI scope (tracked with an `AsyncLocal`), so scoped services such as a `DbContext` are shared, and behaviours and validators still run for the nested request. Its events are published with the outer command's, after the outer command succeeds. A nesting depth limit (default 16) turns runaway recursion into an `Unexpected` failure. Left by C6: the internal `EventCollector` is scoped per request and `EventBehavior` publishes when a command's result is a success, so a nested command sharing the outer scope must leave its events in the collector for the outermost `EventBehavior` (only the outermost publishes, and a nested failure that the outer handler swallows needs a rule, see F27's rollback); raising from an event handler is refused (D42), which a nested command sent from an event handler would hit. The user guide gets a "Chaining requests" section: compose at the call site first, shared domain services for shared logic, events for reactions, nested dispatch when a handler really needs another request. Decided before the M5 night run (design D37): `CqrsOptions.MaxNestingDepth`, set with `AddCommandeerCqrs(o => o.MaxNestingDepth = 16, ...)`, default 16; past it `Error.Unexpected` "BookRoom is nested more than 16 requests deep (BookRoom → Charge → … → BookRoom)." (the chain of request names). | M | C2 | tests: async composition short-circuits on failure; a nested request sees the outer scope's scoped service; a top-level request still gets its own scope; validators and behaviours run for the nested request; the nested command's events wait for the outer success and are dropped on its failure (with C6); the depth limit; the depth limit's message names the chain; a lower `MaxNestingDepth` is honoured. |

## Goal

An app developer chains requests in C# in the two ways design 4.4 names: at the call site with
`await commands.SendAsync(a).BindAsync(id => queries.QueryAsync(new B(id)))`, which stops at the first failure, and,
when a handler really needs another request, by sending it from inside the handler, where it shares the caller's
scoped services, runs through every behaviour and validator, has its events published with the outer command's
only once that one succeeds, and ends in an `Unexpected` failure naming the chain when recursion runs away.

## Out of scope

- An app behaviour that calls `next()` twice (a retry) or swallows a failed attempt: its events are still not rolled
  back between attempts; that is F27 (C8 rolls back only a failed **nested** command's events, see example 10).
- F27's other items (naming an unresolvable handler `IEventHandler<A>`, a throwing logging provider, an app's own
  `IEventCollector`, raising from parallel tasks).
- Nested requests sent **in parallel** from one handler (`Task.WhenAll` over two sends): they would share one scope
  and its services at once. Not supported; the guide says to await one nested request at a time. No test.
- Chaining on the command line (session variables, design 6.12): a later slice of the params/app tracks (D20).
- A pipeline, saga or workflow engine (D20), an overload of `BindAsync` for a synchronous step, or `BindAsync` on
  `Task<Result>` without a value: only the three methods the plan row names, on `Task<Result<T>>`.
- Cancelling a nested request apart from its caller: it gets the token its handler passes, as any request does.
- Samples: no sample chains requests in this slice (the MVP samples doc names none for C8).

## Segment and rules

Segment: cqrs. `Commandeer.Cqrs.Abstractions` gets the three public extension methods on `Task<Result<T>>`;
`Commandeer.Cqrs` gets the public `CqrsOptions`, the `AddCommandeerCqrs(Action<CqrsOptions>, params Assembly[])`
overload, nesting in the internal `Dispatcher`, and the nested-command rules in the internal `EventCollector` and
`EventBehavior`.

- params and cqrs never reference each other; nothing in Console, Cmd or Asp changes.
- The core stays small (D1, D18, "Positioning", D20): no new package (`CqrsOptions` is a plain singleton instance,
  not `Microsoft.Extensions.Options`), so `Commandeer.Architecture.Tests` needs no change. Only `CqrsOptions`, the
  overload and the extension class are public.
- Handlers return expected failures and let faults throw (D12): the depth limit is an `Unexpected` failure returned
  to the handler that sent the request, never an exception.
- Bad declarations fail at startup: a negative `MaxNestingDepth` throws when `AddCommandeerCqrs` runs.
- Lesson "Read the layer below before adding a guard": a nested request goes through the whole chain
  (`ExceptionBehavior` -400 to `EventBehavior` -100), so a nested fault is already an `Unexpected` result when it
  reaches the outer handler; the dispatcher adds no catch.
- Lesson "Test assemblies are scanned as apps": test requests and handlers stay private nested types.
- Framework tests do not reference `samples/`.

## Examples

Rows 1-3 are in `Commandeer.Cqrs.Abstractions.Tests`, new class `ResultTaskExtensionsTests`, on hand-made
`Task.FromResult(...)` results. Rows 4-13 are in `Commandeer.Console.Tests` (where the cqrs tests live), new class
`ChainingTests`, each building a `ServiceCollection` with a singleton `Probe` (records calls and the scoped
`UnitOfWork` instances it saw), a scoped `UnitOfWork` that records its disposal, a recording `ILoggerFactory` where
the row needs it, and `AddCommandeerCqrs(typeof(ChainingTests).Assembly)` (or the options overload).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a `Task<Result<int>>` that succeeds with 5, and one that fails with `Error.NotFound("x")` | `.BindAsync(n => Task.FromResult(Result.Success($"#{n}")))` on each | the success gives `"#5"`; the failure gives the same `NotFound` error and the step is never called | `ResultTaskExtensionsTests.BindAsync_runs_the_next_step_only_after_a_success` | [x] |
| 2 | the same two tasks | `.MapAsync(n => n * 2)` and `.Ensure(n => n > 3, Error.Validation("too small"))` (and `n > 9`) on each | `MapAsync`: 10, the failure unchanged without calling the map; `Ensure`: 5 kept when the check holds, `Validation` "too small" when it does not, the failure unchanged without calling the check | `ResultTaskExtensionsTests.MapAsync_and_Ensure_pass_a_failure_through` | [x] |
| 3 | a null task, a null step, map, check or error | any of the three methods | `ArgumentNullException` naming the argument, thrown at the call | `ResultTaskExtensionsTests.Null_arguments_are_refused` | [x] |
| 4 | a `CreateCommand` handler returning an id (or `NotFound`) and a `ReadQuery(id)` handler | `commands.SendAsync(new CreateCommand(...)).BindAsync(id => queries.QueryAsync(new ReadQuery(id)))` | success: the query's value; `NotFound`: that error, and the query handler never ran | `ChainingTests.Chain_at_the_call_site_stops_at_the_first_failure` | [x] |
| 5 | an `OuterCommand` handler that takes `IQueryDispatcher` and `UnitOfWork` and sends `InnerQuery`, whose handler also takes `UnitOfWork` | the app sends `OuterCommand` | both handlers saw the same `UnitOfWork` instance; it is disposed once, after the outer request ended, not after the nested one | `ChainingTests.Nested_request_runs_in_the_callers_scope` | [x] |
| 6 | the setup of row 5 | the app sends `OuterCommand` twice, one after the other, and `InnerQuery` once on its own | three different `UnitOfWork` instances: each top-level request gets its own scope | `ChainingTests.Top_level_requests_get_their_own_scope` | [x] |
| 7 | an app behaviour (open generic, `Order` -500) recording every request, a FluentValidation validator refusing an empty `InnerCommand.Name`, and logging on | `OuterCommand`'s handler sends `InnerCommand("")` and returns its result | the behaviour saw `OuterCommand` and `InnerCommand`; `InnerCommand`'s handler never ran; the outer result is `Validation` with the validator's detail; two log lines, `InnerCommand ended with Validation` and `OuterCommand ended with Validation` | `ChainingTests.Behaviours_and_validators_run_for_the_nested_request` | [x] |
| 8 | `OuterCommand`'s handler raises `A`, sends `InnerCommand` (which raises `B`), then raises `C`, and returns success or `Conflict` per test case | the app sends `OuterCommand` | nothing is published before `OuterCommand`'s handler returns; on success `A`, `B`, `C` are published once each, in that order; on `Conflict` none is | `ChainingTests.Nested_command_events_wait_for_the_outer_command(bool)` | [x] |
| 9 | `InnerCommand` raises `B` and then fails, as a failed result or by throwing (test cases); `OuterCommand` raises `A`, sends it, ignores the failure, raises `C` and succeeds | the app sends `OuterCommand` | `A` and `C` are published, `B` is not | `ChainingTests.Events_of_a_failed_nested_command_are_dropped(FailMode)` | [x] |
| 10 | a `RecurseCommand(n)` whose handler sends `RecurseCommand(n + 1)` and returns its result, default options | the app sends `RecurseCommand(0)` | the handler ran 17 times (the top-level request and 16 nested ones); the result is `Unexpected` "RecurseCommand is nested more than 16 requests deep (RecurseCommand → RecurseCommand → … → RecurseCommand)." with all 18 names written out | `ChainingTests.Runaway_recursion_ends_in_an_Unexpected_failure_naming_the_chain` | [x] |
| 11 | `AddCommandeerCqrs(o => o.MaxNestingDepth = 2, ...)` and handlers `ACommand` → `BCommand` → `CCommand` → `DCommand`; then `MaxNestingDepth = 0`; then `-1` | the app sends `ACommand` | depth 2: `DCommand` never ran and the result is `Unexpected` "DCommand is nested more than 2 requests deep (ACommand → BCommand → CCommand → DCommand)."; depth 0: `BCommand` is refused, "BCommand is nested more than 0 requests deep (ACommand → BCommand)."; -1: `ArgumentOutOfRangeException` from `AddCommandeerCqrs` | `ChainingTests.MaxNestingDepth_is_honoured_and_checked_at_registration` | [x] |
| 12 | an `IEventHandler<A>` that takes `ICommandDispatcher` and `UnitOfWork` and sends `ReactCommand`, whose handler raises `R`; an `IEventHandler<R>` recording; and an `IEventHandler<Loop>` that sends the command that raised `Loop` | the app sends a command raising `A`, then one raising `Loop` | `ReactCommand` shares the command's `UnitOfWork`, succeeds, and `R` is published right after it (the outer command has already succeeded); direct raising from an event handler is still refused (C6's test unchanged); the loop ends in an `Unexpected` "… is nested more than 16 requests deep (…)." result returned to the innermost event handler, which records it, and the first command still succeeds | `ChainingTests.Command_sent_from_an_event_handler_publishes_its_own_events` | [x] |
| 13 | a handler that starts a send on a background task and returns at once; and a handler of container A that calls the dispatcher of a second container B | the background send runs after the outer request ended; the B send runs during it | each runs as a top-level request in a new scope of its own container (not the disposed or the other container's scope), and is not counted in A's chain | `ChainingTests.Request_outside_the_callers_flow_or_container_gets_its_own_scope` | [x] |

By hand (no test): the user guide's "Chaining requests" section follows the order the plan row gives.

## Approach

1. `Commandeer.Cqrs.Abstractions/ResultTaskExtensions.cs` (new): `public static class ResultTaskExtensions` with
   `BindAsync<T, TOut>(this Task<Result<T>>, Func<T, Task<Result<TOut>>>)`, `MapAsync<T, TOut>(this
   Task<Result<T>>, Func<T, TOut>)` and `Ensure<T>(this Task<Result<T>>, Func<T, bool>, Error)`; arguments checked
   before the first `await` (a non-async wrapper around an async local function).
2. `Commandeer.Cqrs/CqrsOptions.cs` (new): `public sealed class CqrsOptions` with `int MaxNestingDepth { get; set; }
   = 16`.
3. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: new overload `AddCommandeerCqrs(this IServiceCollection,
   Action<CqrsOptions> configure, params Assembly[] assemblies)`; both overloads register one `CqrsOptions`
   singleton instance (`TryAdd`, found again on a second call so its `configure` applies to the same instance);
   the overload checks `MaxNestingDepth >= 0` after `configure` and throws `ArgumentOutOfRangeException`.
4. `Commandeer.Cqrs/Dispatcher.cs`: takes `CqrsOptions`; a `static AsyncLocal<NestingFrame?>`, the frame holding the
   owning dispatcher, the scope's `IServiceProvider`, the chain of request names and an `Ended` flag. `InScopeAsync`
   gets the request type: with a live frame of the same dispatcher, it checks the depth (returning the
   `Unexpected` failure without running anything), pushes the name and runs in the frame's provider without a new
   scope; otherwise it creates a scope and a new frame, and marks it `Ended` in a `finally` before the scope is
   disposed.
5. `Commandeer.Cqrs/EventCollector.cs`: a stack of segments instead of one list. `Raise` adds to the top segment and
   is refused when that segment is publishing (or, with no segment, adds to a base list that is never published,
   which keeps a query's events unpublished); `internal` methods to open a segment, mark and roll back to a count,
   and take a segment's events for publishing.
6. `Commandeer.Cqrs/EventBehavior.cs`: for a command, when the top segment is collecting (an outer command is
   running), mark the count, run `next()`, and roll back to the mark on a failure or an exception (then rethrow);
   otherwise open a segment, run `next()`, publish the segment on success, and close it in a `finally`.
7. Tests first, per row, in `Commandeer.Cqrs.Abstractions.Tests/ResultTaskExtensionsTests.cs` and
   `Commandeer.Console.Tests/ChainingTests.cs`.
8. Docs (below).

Nothing is deleted.

## Docs

- `docs/user-guide/dispatcher-only.md`: new section "Chaining requests" in the order the plan row gives (compose at
  the call site first, shared domain services for shared logic, events for reactions, nested dispatch when a
  handler really needs another request), with the depth limit, `MaxNestingDepth`, the nested events rule, and
  "await one nested request at a time"; the "Lifetimes" section says a nested request shares the caller's scope.
- `docs/user-guide/results-and-errors.md`, "Composing results": `BindAsync`, `MapAsync`, `Ensure` on a task.
- `docs/commandeer-cqrs.md`: the events line about C8 becomes done; a chaining entry.
- `docs/commandeer-framework-design.md`: 4.4 unchanged in substance; section 8's cqrs row and a decision row at close
  (`slice-close`).
- `Commandeer.Console/README.md`: status line.

## Manual check

- `dotnet build`, `dotnet test`; the smoke script runs in `SmokeScriptTests` and its output is unchanged (no sample
  changes).
- `pwsh scripts/night/nightctl.ps1 gate`. No Linux-specific code, so `-Linux` is not needed beyond the runner's own.
- Nothing needs a person.

## Notes

- Decided overnight: the extension methods live in `public static class ResultTaskExtensions` in
  `Commandeer.Cqrs.Abstractions`, because the plan row names the three methods and their place but not the class,
  and callers only ever write the methods.
- Decided overnight: `BindAsync` takes an asynchronous step (`Func<T, Task<Result<TOut>>>`), `MapAsync` a
  synchronous map (`Func<T, TOut>`) and `Ensure` a synchronous check and an `Error`, one overload each, because the
  plan row's own example chains `queries.QueryAsync(...)` with `BindAsync`, and the smallest set keeps lambda
  overload resolution unambiguous (D20: "small").
- Decided overnight: the top-level request is not nested; with `MaxNestingDepth` N the top-level request and N
  nested ones run and the next is refused, before any behaviour runs for it, with the whole chain written out
  from the top-level request to the refused one (the "…" in D37's message stands for the names in between), and
  0 refuses every nested request, because D37 calls the limit a nesting depth and names the chain, and a refused
  request never started. The message keeps D37's "requests" for every N.
- Decided overnight: only the outermost **command** publishes; a command nested in a command (directly or through a
  query) leaves its events for it, and a command nested only in queries publishes its own, because design 4.4 says
  a nested command's events are published "together with the outer command's", and D42 says a query's events are
  never published.
- Decided overnight: a nested command that fails (a failed result or an exception) drops the events it raised, even
  when the outer handler swallows the failure and succeeds, because the plan row asks for a rule for this case and
  points to F27's rollback (snapshot the count, drop what a failed attempt raised); D42 drops a failed command's
  events.
- Decided overnight: a command sent from an event handler runs nested (same scope, counted in the chain) and
  publishes its own events as soon as it succeeds, since its outer command has already succeeded; raising directly
  from an event handler stays refused. Because design 4.4 makes "a request sent from inside a handler" nested and
  puts reactions in event handlers, D42 left this case to C8, and its worry about endless chained reactions is
  answered by the depth limit (example 12).
- Decided overnight: a request whose caller's request has already ended (a send left running on a background task)
  or that goes through another container's dispatcher is top-level, because sharing a disposed scope or another
  container's scope would break the "caller's DI scope" promise of design 4.4.
- Decided overnight: `CqrsOptions` is one singleton instance registered by `AddCommandeerCqrs`, configured in place by
  each call of the options overload, because the core takes no `Microsoft.Extensions.Options` package (D37 lists
  the M5 packages) and Console's `AddCommandeer` calls `AddCommandeerCqrs` too.
- Decided overnight: example 7's app behaviour has `Order` -500, not 0, because a behaviour at 0 runs inside
  `ValidationBehavior` (-200, C4, D37) and never sees an `InnerCommand` that validation refuses; -500 runs outside
  every built-in, as the guide's "Wrapping every request" shows, and the example still checks that behaviours and
  validators run for the nested request.
- Decided overnight: `EventCollector` keeps one segment per running request (Approach 5-6 describe a mark and roll
  back on one list; the effect is the same): a succeeded command hands its segment to the nearest command below it
  that is still collecting, or publishes it; a failed command's segment and a query's are dropped on close. So a
  query nested in a command keeps D42's "a query's events are never published", while a command nested in that
  query still hands its events to the outer command, because D42 and the note on commands nested through a query
  above ask for both.
- Examples approved overnight (night run, `.claude/autonomous.md`): they follow the plan row's test list, design
  4.4, D20, D37 and D42.
- Thirteen examples, above the skill's "about ten", but the plan row lists these tests and accepts size M; no split.
- Closed overnight (2026-12-16): `nightctl gate` green with 0 warnings (Cqrs.Abstractions.Tests 28, Architecture 22,
  Console.Tests 223, Cmd.Tests 295, Asp.Tests 53, ConsoleBookingAppTest 88, BookingAppTest 4, WeatherSampleTest 31,
  WeatherDesktopTest 20, WeatherWebTest 33); the smoke script runs in `SmokeScriptTests`, unchanged; no manual check
  needs a person. The reviewers found nothing that must be fixed; their notes below went to F28.
- Review note: a fire-and-forget send started on another task while the caller's request is still running (`_ =
  Task.Run(() => commands.SendAsync(...))` that starts at once) counts as nested, because the caller's root has not
  ended: it shares a scope that can be disposed under it and pushes onto the same non-thread-safe `EventCollector`
  segment stack as the caller, so the outer handler's later `Raise` calls can land in its segment and be dropped if
  it fails. Out of scope names only `Task.WhenAll`, and the guide only a send that runs after the caller ended; the
  guide should say a send started on another task during the request is nested and not supported (F28).
- Review note: `EventCollector.Raise` with no open segment now does nothing. An app behaviour with `Order` below
  -100 (outside `EventBehavior`) that raises before `next()` had its event published under C6; now it is silently
  dropped for a top-level request, and lands in the caller's segment for a nested one. Unspecified, but a silent
  change: refuse it or document it (F28).
- Review note: a flow that captured the `ExecutionContext` during a request (a timer, a background loop a handler
  started) keeps the dispatcher's `Root` and the disposed scope's `IServiceProvider` reachable through the
  `AsyncLocal` frame; clearing the reference when `Ended` is set would release it (F28).
- Review note: `AddCommandeerCqrs(configure)` changes the shared `CqrsOptions` before the negative check throws, so a
  caught exception leaves -1 registered; `MaxNestingDepth` is not checked again when the instance is changed after
  registration; and `OptionsOf` finds only a `CqrsOptions` registered as an instance, so one the app registered by
  factory or type leads to a second singleton. Edge cases; the dispatcher could check the value when it is built
  (F28).
- Review note: `CqrsOptions.DefaultMaxNestingDepth` is a `public const`, public surface the slice does not name and
  compiled into callers; only the internal `Dispatcher` reads it, so it could be `internal` (F28).
- Review note: the `Dispatcher` doc for `CqrsOptions? options = null` says "the defaults when the app registered the
  dispatcher by hand", but `Dispatcher` is internal; reword it or make the parameter required now that both
  `AddCommandeerCqrs` overloads register `CqrsOptions` (F28).
- Review note: `ExceptionBehavior`, `LoggingBehavior`, `ValidationBehavior`, `EventBehavior` and `EventCollector`
  gained `using System.Reflection;` and/or `using Microsoft.Extensions.DependencyInjection;` only for the
  disambiguated crefs of the new overload, placed ahead of the existing `System.*` lines; fully qualified crefs
  would avoid them (cosmetic, F28).
- Review note: the guide's examples disagree slightly: in dispatcher-only.md `queries.QueryAsync(new
  BookingQuery(id))` gives `Result<BookingDetails>` directly, in results-and-errors.md its value has `.Nights` and
  is mapped into `new BookingDetails(booking)`; use one shape on both pages (F28).
- Review note: Approach 5-6 described a mark and roll back on one list; the code keeps one segment per running
  request (recorded above), and a `Raise` with no open segment is dropped rather than kept in a base list, with the
  same observable effect. Accepted.
