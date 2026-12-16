# F27 Events review leftovers

Status: done
Plan row: | F27 Events review leftovers | Findings from the C6 review (2026-12-16), in Cqrs and the user guide. Events are never rolled back between attempts: an app behaviour (`Order` >= -99) that calls `next()` more than once (a retry) or swallows a failed attempt and returns a success publishes the failed attempt's events with the successful one's, so `A(1)` goes out twice; snapshot the collector's count before `next()` and drop what a failed attempt raised (or at least warn in dispatcher-only.md). Handlers that cannot be resolved are reported as ``IEventHandler`1``; name them `IEventHandler<A>` and test that path. `EventBehavior`'s `Report` is not guarded: a logging provider that throws carries the exception out and `ExceptionBehavior` turns a command that succeeded into `Unexpected` (decide with F26). `TryAddScoped<IEventCollector>` keeps an app's own `IEventCollector`, whose events are then never published and nothing says so: reject it or document it. The collector's `List<IEvent>` is not thread-safe, so a handler raising from parallel tasks can lose events: a lock, or a doc line "raise from the handler's flow". | S | C6 | tests: a retrying behaviour publishes the successful attempt's events once; the unresolvable-handler entry names `IEventHandler<A>`; a provider that throws on the failure entry leaves the command's success reply; the app-collector case is refused or documented; raising from parallel tasks keeps every event (or the doc line). |

## Goal

An app whose behaviour retries a command, or swallows a failed attempt, publishes only the events of the attempt
that succeeded, once; a handler that raises from parallel tasks keeps every event; an app that registers its own
`IEventCollector` is told so instead of silently losing its events; and the log names a handler that could not be
built as `IEventHandler<A>`, while a logging provider that throws on that entry never changes the command's reply.

## Out of scope

- A send started on another task while the caller's request runs, a behaviour outside `EventBehavior`
  (`Order` < -100) raising before `next()`, captured execution contexts, `CqrsOptions` checks: F28.
- An app behaviour that calls `next()` again after a **successful** attempt: both successes count (rows below
  drop only failed attempts).
- Any change to which events are published for a command that succeeds on its first attempt, to the order of
  publication, or to the failure entry's text, level or category (D42 stays).
- Reporting a logging provider's failure anywhere: swallowed, as D46 decided for `LoggingBehavior`.

## Segment and rules

Segment cqrs (`Commandeer.Cqrs`), plus the user guide. Rules: handlers return expected failures as a failed
`Result` and faults throw (D12); a failed command and a query publish nothing (D42); a nested command's events
go out with the outer command's and are dropped with its failure (D43); a throwing logging provider never
changes a reply (D46); a silent drop hides a bug (D42); internal types stay internal and sealed, with `///`
docs; framework tests do not reference `samples/`. cqrs does not reference params or console.

## Examples

Tests in `Commandeer.Console.Tests/EventBehaviorTests.cs` (where C6's tests are), with an app behaviour
registered by `AddCommandeerBehavior` at `Order` 0 that retries or swallows. "Attempt" means one call of the
`next` a behaviour inside `EventBehavior` (`Order` > -100) receives.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a retrying behaviour (calls `next()` again when it gets a failure, up to 2 attempts) and a handler that raises `A(n)` with its attempt number and returns `Conflict` on attempt 1 | the command is sent | the reply is a success; handlers see `A(2)` only, once | `EventBehaviorTests.Retrying_behaviour_publishes_the_successful_attempts_events_once` || [x] |
| 2 | the same behaviour, and a handler that raises `A(1)` then throws on attempt 1 | the command is sent | the reply is a success; handlers see `A(2)` only | `EventBehaviorTests.Attempt_that_threw_drops_its_events` || [x] |
| 3 | a behaviour that swallows a failed attempt and returns a success, and a handler that raises `A(1)` and returns `Conflict` | the command is sent | the reply is a success; no event handler runs | `EventBehaviorTests.Swallowed_failed_attempt_publishes_nothing` || [x] |
| 4 | two app behaviours, the outer (`Order` 0) retrying and the inner (`Order` 10) turning attempt 1's success into `Conflict` | the command is sent | handlers see attempt 2's event only (each `next` a behaviour receives is an attempt, not only the handler's) | `EventBehaviorTests.Attempt_failed_by_an_inner_behaviour_drops_its_events` || [x] |
| 5 | the retrying behaviour, and a handler that on each attempt sends a nested command raising `A(n)` (which succeeds) and returns `Conflict` on attempt 1 | the outer command is sent | handlers see `A(2)` only: the nested command's events from the failed attempt are dropped with it | `EventBehaviorTests.Nested_command_in_a_failed_attempt_loses_its_events` || [x] |
| 6 | a first-attempt success with no app behaviour, and C6/C8's existing event tests (nested through a query, failed nested command swallowed by the outer handler) | the suite runs | all stay green, unchanged | existing `EventBehaviorTests`, `ChainingTests` || [x] |
| 7 | a command handler that raises 1000 events from `Parallel.ForEachAsync` / `Task.WhenAll` of tasks started in its flow | the command is sent | 1000 events reach the handler, each once | `EventBehaviorTests.Events_raised_from_parallel_tasks_are_all_published` || [x] |
| 8 | an event `A` whose handler takes a service that is not registered | a command raising `A` is sent | one Error entry "IEventHandler<A> failed handling A raised by RaiseOneCommand." (the `EventHandler` value is `IEventHandler<A>`, not `IEventHandler`1`), with the resolution exception; the command succeeds | `EventBehaviorTests.Unresolvable_handlers_are_named_with_their_event_type` || [x] |
| 9 | a logging provider that throws on every `Commandeer.Cqrs.EventBehavior` entry (a real `LoggerFactory`, so Microsoft's `AggregateException` is what meets the pipeline), and a throwing event handler followed by a recording one | the command is sent | the reply is a success; the second handler and later events still run; no `Unexpected` reply or `ExceptionBehavior` entry | `EventBehaviorTests.Throwing_provider_on_the_failure_entry_keeps_the_success_reply` || [x] |
| 10 | the app registers its own `IEventCollector` (case a: before `AddCommandeerCqrs`; case b: after it) | any command is sent | the reply is `Unexpected`; the logged exception is `InvalidOperationException` "IEventCollector is registered by the app as MyCollector, so its events would never be published; remove that registration: AddCommandeerCqrs registers the collector." and no handler runs | `EventBehaviorTests.App_registered_event_collector_is_refused` (two `TestCase`s) || [x] |
| 11 | the user guide | dispatcher-only.md, "Events" | says a failed attempt of a retrying behaviour drops its events, events may be raised from parallel tasks, and an app must not register its own `IEventCollector` | by hand (grep) || [x] |

## Approach

1. `Commandeer.Cqrs/EventCollector.cs`: a lock around every member that touches the stack or a segment (rows
   7, and the stack now changes per attempt). A segment gets a kind: request (command or query, as today) or
   attempt (of a command or of a query, taken from the segment below it when opened). New
   `AttemptAsync<T>(Func<Task<Result<T>>> next)`: opens an attempt segment on top, runs `next`, and on a success
   moves its events to the segment directly below it (the same request's segment or outer attempt); on a failure or
   an exception the attempt's events are dropped when it closes. `Complete` hands a nested command's events to
   the nearest segment below that is a collecting command **or an attempt of a command** (an attempt of a query is
   skipped like a query), so row 5's events stay with the failed attempt. Update the remarks ("needs no lock").
2. `Commandeer.Cqrs/Dispatcher.cs`: when building the chain, the `next` given to each behaviour with
   `Order` > `BehaviorOrder.Event` is wrapped in the scope's `EventCollector.AttemptAsync` (resolved once per
   invoke with `GetService`, unwrapped when absent). Docs on the invoker.
3. `Commandeer.Cqrs/EventBehavior.cs`: at the start of `HandleAsync`, resolve `IEventCollector` from the
   scope and throw row 10's `InvalidOperationException` when it is not the `EventCollector` the behaviour holds
   (inside the pipeline, so `ExceptionBehavior` turns it into `Unexpected`). `Report` writes through a guarded
   call (`try { } catch (Exception) { }`, D46) and names the handler with a readable generic name
   (`IEventHandler<A>`). Update the remarks.
4. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: remarks of `AddCommandeerCqrs` (an app's own
   `IEventCollector` is refused; a failed attempt drops its events).
5. Tests in `EventBehaviorTests` (rows 1-5, 7-10), with private request types and handlers there.
6. Docs: `docs/user-guide/dispatcher-only.md` "Events" (row 11) and the `IEventCollector` lifetime row.

Nothing is deleted.

## Docs

- User guide: dispatcher-only.md (above).
- Design doc: a D47 row for F27's details at close (attempts, the lock, the refusal, the guarded entry, the
  name); D42's text stays.
- `docs/commandeer-cqrs.md`: status line for F27 at close.
- `Commandeer.Console/README.md`: no change expected.

## Manual check

- Smoke script (plan section 8) piped into the booking sample: every reply as before.
- `dotnet test` on the weather sample: `AddReading`'s `ReadingAdded` still published.

## Notes

- Decided overnight: drop a failed attempt's events (rollback) rather than only warning in the guide, and treat
  every call of a `next` given to an app behaviour inside `EventBehavior` as an attempt, because the plan row
  asks for "a retrying behaviour publishes the successful attempt's events once" and D43 already drops a failed
  nested command's events even when the outer handler goes on; wrapping only the handler call would miss row 4.
- Decided overnight: `EventBehavior`'s failure entry is guarded and a provider's exception swallowed, because D46
  says "F27 applies the same rule to `EventBehavior`'s failure entry".
- Decided overnight: an app's own `IEventCollector` is refused (every request `Unexpected` with the message in
  row 10) rather than documented, because D42's source says "a silent drop hides a bug" and the slice rules want
  bad declarations to fail loudly; it cannot fail at registration, since an app may register it after
  `AddCommandeerCqrs`, so `EventBehavior` checks it per request inside the pipeline, where `ExceptionBehavior`
  turns it into `Unexpected` (a check in a behaviour's constructor would throw past `ExceptionBehavior`).
- Decided overnight: a lock in `EventCollector` rather than a doc line, because the plan row's test reads
  "raising from parallel tasks keeps every event" and a lock costs one uncontended monitor per call.
- Decided overnight: the unresolvable-handler entry names `IEventHandler<A>` through a readable-name helper used
  for every `EventHandler` value (a non-generic handler class keeps its plain name), because the plan row asks
  for `IEventHandler<A>` and D42 says "with the generic interface's name".
- Implemented: the attempt segments take their kind from the segment below, so `Complete` needs no new check: an
  attempt of a command counts as a collecting command, an attempt of a query is skipped like a query. A behaviour
  with `Order` > -100 gets the wrapped `next` only when the scope has an `EventCollector` (a hand-registered
  dispatcher without `AddCommandeerCqrs` runs as before).
- Row 7 was red before the lock (937 of 1000 events), but a lost-update race is not certain to show on every run.
- Manual check: smoke script run by hand, exit 2 and every reply as `smoke.expected.txt` (only today's dates and
  the dev logger's Warning line differ); `dotnet test` on the weather samples green (`WeatherSampleTest` 31,
  `WeatherDesktopTest` 20, `WeatherWebTest` 33).
- Review (night run): nothing had to be fixed before close; each row was traced against the code and every test
  fails without its fix. Tightened at close: `EventBehavior.ReadableName` is now `private` (only `Report` uses it).
- Review note: when the app removes `IEventCollector` altogether (`RemoveAll<IEventCollector>()`), the refusal is
  still right but the message reads "registered by the app as , so ..."; a separate wording for no collector is
  left for the owner (outside the slice's rows).
- Review note: `ReadableName` prints a non-generic type nested in a generic class (`Outer<T>.Inner`) as
  `Inner<A>`, because such a type is generic and inherits `T`. Cosmetic and rare for event handlers.
- Review note: row 9's test does not assert that the recording provider received the `EventBehavior` entry, which
  would prove the failure entry was written and the throwing provider really threw on it; the test is valid as is.
- Review note: row 7's test uses `Task.WhenAll` over `Task.Run` only (not `Parallel.ForEachAsync`); that exercises
  the lock, but a lost-update race is not certain to show, so the test can miss a regression.
- Review note: `EventCollector.AttemptAsync` hands a successful attempt's events to the segment directly below it,
  assuming nothing pushed a segment in between; a concurrent send or a behaviour calling `next()` concurrently
  (hedging) breaks that. Recorded in D47 and in F28's plan row.
- Review note: every behaviour with `Order` > -100 adds one attempt segment, one closure and a few lock calls per
  request even when nothing retries. Recorded in D47.
