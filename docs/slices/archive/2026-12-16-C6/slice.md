# C6 Events

Status: done
Plan row: | C6 Events | `IEvent`, `IEventHandler<T>`, `IEventCollector`, published after the command succeeds; a failing event handler does not undo the command. Events of a nested command (C8) wait for the outermost command. Decided before the M5 night run (design D37): moved from M9 into M5, before C8. | M | C2 | tests for order, failure isolation, events dropped on a failed command. |

## Goal

A command handler raises what happened with `events.Raise(new RoomBooked(...))` through an injected
`IEventCollector`, and once the command has succeeded the built-in `EventBehavior` (`Order` -100) publishes those
events in process, in the order they were raised, to every `IEventHandler<RoomBooked>` the scan found; a failed
command publishes nothing, and an event handler that throws is logged without undoing the command or stopping
the other handlers.

## Out of scope

- Nested dispatch and its events waiting for the outermost command: C8 (the plan row names it; C6 only keeps the
  collector per request scope, which C8 then shares with the nested request).
- Watching events from a terminal (`-r --watch`, `MapWatch<TEvent>()`): R7. Showing events in a console view
  (`Tail(EventType)`): A12. Events reaching the app's output sinks: R7.
- The booking sample's `RoomBooked` and `BookRoom`: S1; its projection (`IEventHandler<RoomBooked>` keeping
  availability current): S2. The weather samples' `MapWatch<ReadingAdded>()` and any reaction to `ReadingAdded`
  in the desktop or web app: R7.
- Handlers of a base type or interface (`IEventHandler<IEvent>` receiving every event): only the event's exact
  runtime type is delivered, as validators run for the exact request type (C4).
- Events of a query, out-of-process delivery, an outbox, retries, ordering across requests, event sourcing
  (commandeer-cqrs.md: "No event sourcing").
- Reactions raising further events from an event handler (chained reactions): refused, see example 8 and Notes.

## Segment and rules

Segment: cqrs. `Commandeer.Cqrs.Abstractions` gets the three public types (`IEvent`, `IEventHandler<TEvent>`,
`IEventCollector`); `Commandeer.Cqrs` gets the internal `EventBehavior<TRequest, TResponse>`, the internal
scoped collector and their registration in `AddCommandeerCqrs`. The weather sample (`samples/Weather/WeatherSample`)
raises `ReadingAdded` from `AddReadingHandler` (MVP samples 1.x marks it C6).

- params and cqrs never reference each other; nothing in the Console, Cmd or Asp layers changes.
- The core stays small (D1, D18, "Positioning"): only the three types the design names (4.3) are public;
  behaviour and collector are internal. No new package (logging is `Microsoft.Extensions.Logging.Abstractions`,
  already referenced since C3), so `Commandeer.Architecture.Tests` needs no change.
- Handlers return expected failures and let faults throw (D12): an event handler is `Task HandleAsync(...)`; its
  fault is an exception, which `EventBehavior` logs and does not pass on (design 4.3: "reported but does not undo
  the command").
- The framework never writes to the console: a failing event handler goes to `ILogger` only.
- Lesson "Read the layer below before adding a guard": `EventBehavior` sits inside `ExceptionBehavior` (-400),
  `LoggingBehavior` (-300) and `ValidationBehavior` (-200), and outside an app's behaviours (0). A handler's
  exception passes through `EventBehavior` untouched (events dropped, `ExceptionBehavior` makes it `Unexpected`);
  only exceptions of event handlers are caught, and only around each event handler call.
- Lesson "Test assemblies are scanned as apps": test request, event and handler types stay private nested types;
  an event handler of the test assembly is scanned into every test that scans it, so its dependencies must be
  resolvable or only needed when its own (private) event is raised.
- Framework tests do not reference `samples/`.

## Examples

Tests are in `Commandeer.Console.Tests` (where the cqrs tests live), new class `EventBehaviorTests`. Each row
builds a `ServiceCollection` with a singleton `Probe` (records the calls in order), a recording `ILoggerFactory`
(as in `LoggingBehaviorTests`) unless the row says otherwise, and
`AddCommandeerCqrs(typeof(EventBehaviorTests).Assembly)`.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a command handler (`ICommand<string>`) that raises `A(1)` and returns "ok", and an `IEventHandler<A>` found by the scan | the command is sent | the reply is success "ok"; the event handler got `A(1)` once, and only after the command handler returned (the probe shows "handler", then "A(1)") | `EventBehaviorTests.Event_is_published_after_the_command_succeeds` | [x] |
| 2 | a command (`ICommand`) whose handler raises `A(1)`, `B(2)`, `A(3)` in that order; two scanned handlers for `A` and one for `B` | it is sent | the probe shows A(1) to both `A` handlers (in the order `GetServices<IEventHandler<A>>()` returns them), then B(2), then A(3) to both `A` handlers: events in raise order, handlers in registration order | `EventBehaviorTests.Events_are_published_in_raise_order_to_handlers_in_registration_order` | [x] |
| 3 | a command handler that raises `A(1)` and then, per case, returns `Error.Conflict("full")`, throws `InvalidOperationException`, or calls `Raise(null!)` | it is sent | no event handler ran; the reply is the `Conflict` failure, or `Unexpected` with an id (a null event is an `ArgumentNullException`, a fault of the handler) | `EventBehaviorTests.Failed_command_publishes_nothing` (`[TestCase]` per case) | [x] |
| 4 | a command handler that raises `A(1)` and succeeds; an app behaviour (default `Order` 0, registered with `AddCommandeerBehavior`) that calls `next` and then returns `Error.Conflict("save failed")` | it is sent | the reply is that `Conflict`, and no event handler ran: events are published only when the result that leaves the app's behaviours is a success | `EventBehaviorTests.Failure_from_an_app_behaviour_inside_drops_the_events` | [x] |
| 5 | a command handler that raises `A(1)` and `B(2)`; the first of two `A` handlers throws `InvalidOperationException("projection broke")`; per case with or without an `ILoggerFactory` | it is sent | the reply is success and nothing throws; the second `A` handler got `A(1)` and the `B` handler got `B(2)`; with logging, exactly one entry of category `Commandeer.Cqrs.EventBehavior` at Error, carrying that exception, with state `EventHandler` = the throwing handler's type name, `EventName` = "A", `RequestName` = the command's type name | `EventBehaviorTests.Failing_event_handler_is_logged_and_does_not_undo_the_command` (`[TestCase]` with and without logging) | [x] |
| 6 | a query handler that resolves `IEventCollector`, raises `A(1)` and succeeds | the query is sent | the reply is success and no event handler ran: only commands publish | `EventBehaviorTests.Events_raised_by_a_query_are_not_published` | [x] |
| 7 | a scoped service `UnitOfWork`; a command handler and an `A` handler both take it; the command handler raises `A(1)` | the command is sent twice | each send publishes `A(1)` once (2 deliveries in all, not 3: the second send does not repeat the first's events); in each send the event handler saw the same `UnitOfWork` instance as the command handler, and the two sends saw different instances | `EventBehaviorTests.Event_handlers_run_in_the_commands_scope_and_each_send_publishes_its_own_events` | [x] |
| 8 | an `A` handler that calls `IEventCollector.Raise(new B(2))` (the collector from the same scope) | a command raising `A(1)` is sent | the reply is success; the `B` handler did not run; one Error entry of category `Commandeer.Cqrs.EventBehavior` whose exception is `InvalidOperationException` with the message "B was raised while events were being published; raise events from a command handler." | `EventBehaviorTests.Raising_from_an_event_handler_is_refused` | [x] |
| 9 | a command handler that raises `A(1)`, then cancels the caller's `CancellationTokenSource` and returns success; an `A` handler that records `cancellationToken.IsCancellationRequested` and whether `CanBeCanceled` | it is sent | the reply is success and the `A` handler ran with a token that cannot be cancelled: the events of a command that succeeded are always delivered | `EventBehaviorTests.Events_of_a_succeeded_command_are_delivered_after_the_caller_cancels` | [x] |
| 10 | `AddCommandeerCqrs` called twice with the same assembly | a command raising `A(1)` is sent | each `A` handler got `A(1)` exactly once: the behaviour, the collector and each scanned event handler are registered once | `EventBehaviorTests.Registering_cqrs_twice_publishes_once` | [x] |
| 11 | the weather sample: `AddReadingHandler` with a recording `IEventCollector` | `AddReading(Oslo, noon, 3.5, 0.2, 80)` succeeds; `AddReading(Paris, ...)` fails with `NotFound` | the first raises exactly `ReadingAdded("Oslo", new HourlyWeather(noon, 3.5, 0.2, 80))`; the second raises nothing | `WeatherHandlersTests.AddReading_RaisesReadingAdded` and `WeatherHandlersTests.AddReading_UnknownCity_IsNotFound` (gains the "raises nothing" assertion) | [x] |

Existing tests that change with the handler's constructor (not their expectation): `WeatherHandlersTests`
constructs `new AddReadingHandler(_store)`; it passes a recording collector from then on. The weather wiring tests
(`WeatherWiringTests`, desktop and web tests) build through `AddCommandeerCqrs`, which registers the collector, so
they keep passing unchanged.

## Approach

1. `Commandeer.Cqrs.Abstractions/Events.cs` (new): `public interface IEvent;` (marker);
   `public interface IEventHandler<in TEvent> where TEvent : IEvent { Task HandleAsync(TEvent @event, CancellationToken cancellationToken = default); }`;
   `public interface IEventCollector { void Raise(IEvent @event); }`. `///` docs: raised in a command handler,
   published after the command succeeds, in raise order, to handlers of the exact type in registration order;
   a throwing handler is logged and does not undo the command; a query's events are not published.
2. `Commandeer.Cqrs/EventCollector.cs` (new): internal sealed, scoped. `Raise` throws `ArgumentNullException` for
   null, and `InvalidOperationException` (message in example 8) once publishing has started; an internal
   `IReadOnlyList<IEvent> TakeAll()` (or equivalent) that returns the raised events and switches the collector to
   "publishing".
3. `Commandeer.Cqrs/EventBehavior.cs` (new): internal sealed
   `EventBehavior<TRequest, TResponse>(EventCollector events, IServiceProvider services, ILoggerFactory? loggerFactory = null)`,
   `Order => BehaviorOrder.Event`, category const `Commandeer.Cqrs.EventBehavior`. A request that is not an
   `ICommand` or `ICommand<T>` (a static bool per closed type) only returns `await next()`. For a command: await
   `next()`; on failure return it (the collector is discarded with the scope); on success take the events and,
   for each in order, resolve `IEnumerable<IEventHandler<T>>` for its runtime type from the request scope (a
   cached invoker per event type, as `Dispatcher` caches per request type) and await each handler with
   `CancellationToken.None`, catching any exception per handler call and logging it at Error with template
   "{EventHandler} failed handling {EventName} raised by {RequestName}." and the exception. Return the
   command's result.
4. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: `AddCommandeerCqrs` adds the scoped `EventCollector`
   (`TryAddScoped`, plus `IEventCollector` resolving to it) and `EventBehavior<,>` with `TryAddEnumerable`, after
   the validation behaviour; the scan adds each concrete `IEventHandler<>` implementation with
   `TryAddEnumerable(ServiceDescriptor.Transient(contract, type))`. Update its `///` summary and remarks.
5. `Commandeer.Cqrs/BehaviorOrder.cs`: the `Event` constant's doc points at `EventBehavior{TRequest, TResponse}`.
6. `Commandeer.Console.Tests/EventBehaviorTests.cs` (new): rows 1–10 test first.
7. `samples/Weather/WeatherSample`: `public sealed record ReadingAdded(string City, HourlyWeather Reading) : IEvent;`
   (in `AddReading.cs` or `Model.cs`), `AddReadingHandler(IWeatherStore store, IEventCollector events)` raises it
   after `store.Add`; `samples/Weather/WeatherSampleTest/WeatherHandlersTests.cs`: row 11 and the constructor
   change.
8. Run `Commandeer.Architecture.Tests` (no change expected) and `pwsh scripts/night/nightctl.ps1 gate`.

Deleted: nothing.

## Docs

- `docs/user-guide/dispatcher-only.md`: a new section "Events" after "Wrapping every request" (raise with
  `IEventCollector`, handle with `IEventHandler<T>` found by the scan, published by `EventBehavior` at -100 after
  a command succeeds and its result passed the app's behaviours, raise order and registration order, exact type
  only, same DI scope as the command, `CancellationToken.None`, a throwing handler logged under
  `Commandeer.Cqrs.EventBehavior` and the command still succeeds, a failed command or a query publishes nothing,
  raising from an event handler is refused); the "What every dispatch guarantees" list and the `Order` paragraph
  mention events at -100.
- `docs/user-guide/requests-and-handlers.md` ("Handlers"): one paragraph and a pointer to the Events section.
- `docs/user-guide/README.md` ("How a line flows"): `events (-100)` in the behaviours line.
- `Commandeer.Console/README.md`: the status row (line ~307, "the event behaviour is not there yet (C6)") and a
  "Changed" entry; the pipeline line and the Cqrs package row if they list behaviours.
- `docs/commandeer-cqrs.md`: status table line 32 ("Commands can announce what happened"), section 3.2 marked
  done, and the milestone paragraph (line ~208: C6 is in M5, not M9).
- `docs/commandeer-framework-design.md` 4.2 (after the C5 sentence) and 4.3: `EventBehavior` exists since C6;
  record the overnight decisions below as a decision row at close.
- `docs/commandeer-mvp-samples.md` table line 482: events are M5, not M9.

## Manual check

- `dotnet build` and `dotnet test` (includes `SmokeScriptTests`: the booking sample raises no events before S1,
  so `smoke.expected.txt` does not change).
- `pwsh scripts/night/nightctl.ps1 gate`.
- The smoke script by hand from `samples/BookingApp/ConsoleBookingApp` (plan section 8): same output, exit 2.
- `dotnet run --project samples/Weather/WeatherWeb -- -p "AddReading(Oslo, 2027-01-10T12:00, 3.5, 0.2, 80)"`:
  exit 0, unchanged reply (nothing handles `ReadingAdded` until R7).
- Nothing needs a person: no window or chart is involved.

## Notes

- Decided overnight: `IEventHandler<in TEvent>` has `Task HandleAsync(TEvent @event, CancellationToken
  cancellationToken = default)` and `IEventCollector` has `void Raise(IEvent @event)`, because design 4.3 and
  commandeer-cqrs.md 3.2 name the three types and `events.Raise(new RoomBooked(...))`, and an event handler has
  no caller to return a `Result` to (its failure is "reported", design 4.3).
- Decided overnight: "reported" means one Error entry per failing handler call, category
  `Commandeer.Cqrs.EventBehavior`, template "{EventHandler} failed handling {EventName} raised by {RequestName}."
  with the exception, and the remaining handlers and events still run, because design 4.3 says a failing event
  handler "is reported but does not undo the command", the plan row asks for failure isolation, and C3 reports
  faults through the app's `ILoggerFactory` the same way.
- Decided overnight: events are published only when the result leaving the inner pipeline (the app's behaviours
  at `Order` ≥ -99 and the handler) is a success, because `EventBehavior` sits at -100 outside the app's
  behaviours (D37), so an app's "save after the command" behaviour has saved before any event handler runs, and a
  failed save drops the events ("events from a failed command are dropped", commandeer-cqrs.md 3.2).
- Decided overnight: event handlers get `CancellationToken.None`, because once a command has succeeded its state
  change has happened, and a projection skipped half-way by a late Ctrl+C (A2) would leave the read model behind
  the bookings (commandeer-cqrs.md 4.2: "readers see their own writes").
- Decided overnight: only the event's exact runtime type is delivered and only commands publish, because design
  4.2 says `EventBehavior` is "commands only" and C4 already chose exact types for validators.
- Decided overnight: raising an event from an event handler throws `InvalidOperationException` (logged as that
  handler's failure) instead of being queued or dropped silently, because the docs give no rule for chained
  reactions, a queue risks endless loops, and a silent drop hides a bug; C8 (nested dispatch, whose events join
  the outer command's) may revisit this when a nested command is sent from an event handler.
- Decided overnight: the weather sample raises `ReadingAdded` in C6, because `docs/commandeer-mvp-samples.md`
  marks `public record ReadingAdded(string City, HourlyWeather Reading) : IEvent; // C6`; the booking sample's
  `RoomBooked` waits for S1, whose `BookRoom` does not exist yet.
- Examples approved overnight (slice-new, night run): they follow the plan row (order, failure isolation, events
  dropped on a failed command), design 4.2 and 4.3, D37 and commandeer-cqrs.md 3.2.
- Decided overnight (slice-implement): an event handler that cannot be resolved from the scope (a missing
  dependency) is reported like one that throws, with the generic handler interface's name as `EventHandler`, and the event's other
  handlers are skipped; the command still succeeds, because design 4.3 says a failing event handler "does not
  undo the command" and the command's change has already happened when events are published.
- Implementation: `EventPublisher<TEvent>` (internal, in `EventBehavior.cs`) is the cached per-event-type invoker
  of Approach step 3. `PipelineBehavior.cs`'s `Order` doc already named events among the built-ins below 0;
  unchanged. `Commandeer.Architecture.Tests` unchanged and green.
- Manual checks run overnight: `dotnet build` 0 warnings; `dotnet test` green; `nightctl gate` green (Linux not
  run: nothing Linux-specific changed). Smoke script by hand (`-p --script ../scripts/smoke.cmdr --continue` from
  `samples/BookingApp/ConsoleBookingApp`, `DOTNET_ENVIRONMENT=dev`): exit 2, output equal to
  `smoke.expected.txt` except the `Search` date range, which follows today's date (the test pins 2027-01-10); no
  `*.json.saved` files left. `dotnet run --project samples/Weather/WeatherWeb -- -p "AddReading(Oslo,
  2027-01-10T12:00, 3.5, 0.2, 80)"`: exit 0, reply unchanged (`"value":null`).
- Review note (still true at close, moved to F27): events are never rolled back between attempts. An app behaviour
  at `Order` >= -99 that calls `next()` more than once (a retry), or swallows a failed attempt and returns a success,
  leaves the failed attempt's events in the collector, so they are published with the successful attempt's and
  `A(1)` goes out twice, against "a failed command publishes nothing". No example covers it.
- Review note (still true at close, moved to F27): handlers that cannot be resolved are reported with
  `typeof(IEventHandler<TEvent>).Name`, so `EventHandler` reads ``IEventHandler`1``; no test covers that path.
- Review note (still true at close, moved to F27): `EventBehavior.Report` is not guarded; an app logger provider that
  throws carries the exception out of `EventBehavior`, and `ExceptionBehavior` turns a command that succeeded into
  `Unexpected` (the same exposure as F26 for the other behaviours).
- Review note (still true at close, moved to F27): `TryAddScoped<IEventCollector>` keeps an app's own
  `IEventCollector`; handlers then raise into it while `EventBehavior` reads the internal collector, so nothing is
  published and nothing says so.
- Review note (still true at close, moved to F27): the collector's `List<IEvent>` is not thread-safe; a handler
  raising from parallel tasks (`Task.WhenAll`) can lose events.
- Review note: in the without-logging case of `Failing_event_handler_is_logged_and_does_not_undo_the_command`,
  `Assert.That(logs.Entries, Is.Empty)` is trivially true (no factory registered); the real check there is the
  success reply and the other handlers running, which the test asserts. Example 1's "only after the command handler
  returned" rests on the probe's "handler" entry, recorded just before the handler returns: adequate.
- Review notes confirmed at close: only `IEvent`, `IEventHandler<in TEvent>` and `IEventCollector` are public;
  `EventBehavior<,>`, `EventCollector` and `EventPublisher`/`EventPublisher<T>` are internal, the concrete classes
  sealed (`EventPublisher` abstract by design), every member documented; nothing in Console, Cmd or Asp changed, no
  new package, nothing out of scope. Registration follows Approach step 4, `BehaviorOrder.Event`'s doc step 5, and
  the weather sample raises `ReadingAdded` with tests (row 11). Every doc the slice lists was updated.
- Review nits fixed at close: the user guide README's `Commandeer.Cqrs` row now says it registers event handlers too,
  and dispatcher-only.md's Events section says handlers that cannot be built are logged the same way and that event's
  handlers are skipped. The Console README status row "Pipeline behaviours, logging, events" stays done: C8
  (chaining, nesting) and A2 (cancellation) are not in that row.
- Closed overnight (2026-12-16): `nightctl gate` green, 0 warnings (Architecture 22, Cqrs.Abstractions 25,
  WeatherSampleTest 31, WeatherDesktopTest 20, BookingAppTest 4, Console 210, Asp 53, ConsoleBookingAppTest 88,
  WeatherWebTest 33, Cmd 295); no `*.json.saved` files; the decisions are design D42.
