# F28 Chaining review leftovers

Status: done
Plan row: | F28 Chaining review leftovers | Findings from the C8 review (2026-12-16), in Cqrs and the user guide. A send started on another task while the caller's request is still running (`_ = Task.Run(() => commands.SendAsync(...))`) counts as nested: it shares a scope that can be disposed under it and pushes onto the caller's `EventCollector` segment stack (locked since F27, but still one stack), so the outer handler's later events can land in its segment and be dropped when it fails; the same holds for an app behaviour that calls `next()` concurrently (hedging), since F27's attempt hands its events to the segment directly below it; say in dispatcher-only.md that this is nested and not supported, like `Task.WhenAll` (or detect it). `EventCollector.Raise` with no open segment does nothing, so an app behaviour outside `EventBehavior` (`Order` < -100) raising before `next()` loses its event silently (published under C6); refuse it or document it. A flow that captured the `ExecutionContext` during a request (a timer, a background loop) keeps the dispatcher's root frame and the disposed scope's provider reachable; drop the reference when the root ends. `AddCommandeerCqrs(configure)` leaves -1 in the shared `CqrsOptions` when the caller catches its exception, a later change of the instance is never checked (check in the dispatcher's constructor), and a `CqrsOptions` the app registered by factory or type gives a second singleton. `CqrsOptions.DefaultMaxNestingDepth` is a `public const` nobody asked for: make it `internal`. The `Dispatcher` doc of `options = null` talks of registering it by hand; reword it or make it required. The cref-only `using` lines in the behaviour files and `EventCollector` (out of order): fully qualified crefs instead. The guide's `BookingQuery` example has two shapes (dispatcher-only.md and results-and-errors.md): use one. | S | C8 | tests: the options instance keeps its value when the configure check throws, or the dispatcher refuses a negative depth; a captured flow does not keep the scope's provider (or the doc line); the behaviour-raise case is refused or documented; the guide lines. |

## Goal

An app that sets `CqrsOptions` gets a nesting limit that is always checked and never left half-set, a stray
`IEventCollector.Raise` outside a request's handler is refused instead of silently dropped, a flow that captured a
request's `ExecutionContext` no longer keeps its disposed scope alive, and the user guide says that concurrent
nested sends and hedging behaviours are not supported and shows one `BookingQuery`.

## Out of scope

- Detecting a concurrent nested send or a behaviour calling `next()` concurrently: documented as not supported
  (row 10), not detected; detection would need its own slice.
- Any change to nesting, depth messages, event publication order or attempts (D43, D47 stay).
- An app's `CqrsOptions` registered by factory or type **after** `AddCommandeerCqrs`: DI's last registration
  wins, so the dispatcher gets the app's instance, which row 2's constructor check covers; nothing else changes.
- Reading `MaxNestingDepth` again after the dispatcher was built: it is read once, as today.
- F29 and F30's items.

## Segment and rules

Segment cqrs (`Commandeer.Cqrs`), plus the user guide. Rules: handlers return expected failures as a failed
`Result` and faults throw (D12); bad declarations fail at startup, not when typed; a silent drop hides a bug (D42);
a nested request runs in the caller's scope and the top-level one in its own (D43); a failed attempt drops its
events (D47); internal types stay internal and sealed, with `///` docs; only types an app needs are public;
framework tests do not reference `samples/`. cqrs does not reference params or console.

## Examples

Tests in `Commandeer.Console.Tests/ChainingTests.cs` (C8's) and `EventBehaviorTests.cs` (C6's).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a collection where `AddCommandeerCqrs(o => o.MaxNestingDepth = 2, ...)` ran | `AddCommandeerCqrs(o => o.MaxNestingDepth = -1, ...)` throws `ArgumentOutOfRangeException` and the caller catches it | the registered `CqrsOptions` still reads 2, and a chain `ACommand` → … stops at depth 2 as before | `ChainingTests.Failed_configure_leaves_the_options_unchanged` | [x] |
| 2 | the registered options set to -1 after registration: (a) the instance changed after `AddCommandeerCqrs`; (b) an instance `new CqrsOptions { MaxNestingDepth = -1 }` the app registered before it | `IDispatcher` is resolved | `ArgumentOutOfRangeException` "CqrsOptions.MaxNestingDepth must be 0 or more." (parameter `options`, actual value -1) from the dispatcher's constructor | `ChainingTests.Dispatcher_refuses_a_negative_depth` (two `TestCase`s) | [x] |
| 3 | the app registered `CqrsOptions` before `AddCommandeerCqrs` (a) with a factory, (b) by type | `AddCommandeerCqrs(...)` (either overload) is called | `InvalidOperationException` "CqrsOptions is registered by the app with a factory or a type, so AddCommandeerCqrs cannot set it; register an instance, or set the options with AddCommandeerCqrs(o => ...)." and no second `CqrsOptions` registration | `ChainingTests.Options_registered_by_factory_or_type_are_refused` (two `TestCase`s) | [x] |
| 4 | `CqrsOptions` | its public surface is read by reflection | it has `MaxNestingDepth` only: `DefaultMaxNestingDepth` is `internal` | `ChainingTests.CqrsOptions_exposes_only_MaxNestingDepth` | [x] |
| 5 | an app behaviour at `Order` -150 (outside `EventBehavior`) that raises `A(1)` before calling `next()` | a command is sent | the reply is `Unexpected`; the logged exception is `InvalidOperationException` "A was raised outside a request's handler, where it would never be published; raise events from a command handler."; the handler does not run | `EventBehaviorTests.Raise_outside_a_request_is_refused` | [x] |
| 6 | a scope created by the app (not by the dispatcher), and its `IEventCollector` | `Raise(new A(1))` is called | the same `InvalidOperationException` is thrown to the caller | `EventBehaviorTests.Raise_in_a_scope_without_a_request_is_refused` | [x] |
| 7 | a handler that captures `ExecutionContext.Capture()` and resolves a scoped marker, held by a `WeakReference` | the request ends and the test keeps the captured context alive, then forces a full GC | the marker is collected: the context's frame no longer reaches the scope's provider | `ChainingTests.Captured_flow_does_not_keep_the_scope_alive` | [x] |
| 8 | a send run in that captured context after the request ended | it is sent through the same dispatcher | it is top-level, in a new scope, and succeeds (with `MaxNestingDepth` 0) | `ChainingTests.Captured_flow_does_not_keep_the_scope_alive` (same test) and the existing `Request_outside_the_callers_flow_or_container_gets_its_own_scope` | [x] |
| 9 | C8's, C6's and F27's existing tests | the suite runs | all stay green, unchanged | existing `ChainingTests`, `EventBehaviorTests` | [x] |
| 10 | the user guide, dispatcher-only.md | "Chaining requests" and "Events" | says a send started on another task while the caller's request runs is nested and not supported (it shares the scope, which can be disposed under it, and the events), like `Task.WhenAll`; an app behaviour must not call `next()` concurrently (hedging); `Raise` outside a request's handler (a behaviour outside `EventBehavior`, `Order` below -100, or a scope the app made) throws | by hand (grep) | [x] |
| 11 | the user guide | dispatcher-only.md "Chaining requests" and results-and-errors.md "Composing results" | `BookingQuery` is `IQuery<Booking>` in both: dispatcher-only.md reads `Result<Booking> booking = ... .BindAsync(id => queries.QueryAsync(new BookingQuery(id)));` and results-and-errors.md keeps its `Ensure` and `MapAsync(booking => new BookingDetails(booking))` | by hand (grep) | [x] |
| 12 | the behaviour files, `EventCollector` and `CqrsOptions` | the code is read | no `using` is there only for a cref: crefs to `AddCommandeerCqrs` are fully qualified (`Microsoft.Extensions.DependencyInjection.IServiceCollection`, `System.Reflection.Assembly[]`); the build has no new warning | by hand (build, grep) | [x] |

## Approach

1. `Commandeer.Cqrs/CqrsOptions.cs`: `DefaultMaxNestingDepth` becomes `internal const` (row 4); fully qualified
   cref (row 12).
2. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: `AddCommandeerCqrs(configure, ...)` runs `configure`
   on a copy (`new CqrsOptions { MaxNestingDepth = options.MaxNestingDepth }`), checks it, and only then copies
   the value into the registered instance (row 1). `OptionsOf` throws row 3's `InvalidOperationException` when a
   `CqrsOptions` descriptor exists without an `ImplementationInstance`. Remarks and `<exception>` docs updated.
3. `Commandeer.Cqrs/Dispatcher.cs`: `CqrsOptions? options` stays optional, its doc reworded (see Notes); the
   constructor throws row 2's `ArgumentOutOfRangeException` for a negative depth (the doc of `options` no longer
   talks of registering the dispatcher by hand). `Root` drops its provider when the top-level request ends
   (`Services` becomes null with `Ended`), and `InScopeAsync` reads the provider once and treats null as ended,
   so a captured context keeps only the dispatcher (rows 7, 8). Remarks: a send started on another task while
   the caller runs is nested and not supported.
4. `Commandeer.Cqrs/EventCollector.cs`: `Raise` with no open segment throws row 5's
   `InvalidOperationException` (rows 5, 6); remarks updated; cref-only `using` lines replaced (row 12).
5. `Commandeer.Cqrs/EventBehavior.cs`, `LoggingBehavior.cs`, `ExceptionBehavior.cs`, `ValidationBehavior.cs`:
   remove `using` lines kept only for crefs and fully qualify those crefs (row 12); keep a `using` the code needs.
6. Tests: rows 1-4, 7-8 in `ChainingTests`; rows 5-6 in `EventBehaviorTests` (a private behaviour at
   `Order` -150 registered with `AddCommandeerBehavior`).
7. `IEventCollector`'s doc in `Commandeer.Cqrs.Abstractions/Events.cs`: `Raise` throws outside a request's
   handler (`<exception>`).
8. Docs: `docs/user-guide/dispatcher-only.md` (rows 10, 11) and `docs/user-guide/results-and-errors.md` (row 11).

Nothing is deleted except the public `DefaultMaxNestingDepth` surface and the cref-only `using` lines.

## Docs

- User guide: dispatcher-only.md and results-and-errors.md (above).
- Design doc: a D48 row for F28's details at close (the refusals, the required options, the dropped provider,
  the doc-only concurrency rule); D43 and D47 stay.
- `docs/commandeer-cqrs.md`: status line for F28 at close.
- `Commandeer.Console/README.md`: a status sentence for F28 under chaining (added during implement; the review
  found it accurate).

## Manual check

- Smoke script (plan section 8) piped into the booking sample: every reply as before (`SmokeScriptTests` too).
- `dotnet test` on the weather sample: `AddReading`'s `ReadingAdded` still published.

## Notes

- Decided overnight: a send started on another task while the caller's request runs, and a behaviour calling
  `next()` concurrently, are documented as nested and not supported rather than detected, because the plan row
  offers the doc line ("say in dispatcher-only.md that this is nested and not supported, like `Task.WhenAll`")
  and C8 already documents `Task.WhenAll` the same way.
- Decided overnight: `Raise` with no open segment throws `InvalidOperationException` rather than being
  documented, because D42 and F27's refusal of an app's collector rest on "a silent drop hides a bug"; a behaviour
  at `Order` above -400 has the throw turned into `Unexpected` by `ExceptionBehavior`, so the app sees it at
  once. Handler unit tests that pass their own fake `IEventCollector` (the weather sample's) are unaffected.
- Decided overnight: a `CqrsOptions` registered by factory or type before `AddCommandeerCqrs` is refused at
  registration, because bad declarations fail at startup (slice rules) and `AddCommandeerCqrs(configure)` cannot
  set an instance it cannot see; an instance the app registers is still used and now checked by the dispatcher.
- Decided overnight (in slice-implement, replacing the slice-new decision to make it required): the dispatcher's
  `options` parameter stays optional and its doc is reworded (the container's options, always registered by
  `AddCommandeerCqrs`; null means the defaults), because `DispatcherTests`, `CommandSessionTests` and
  `ExceptionBehaviorTests` register `Dispatcher` alone, so "no code builds the dispatcher without it" was wrong, and
  the plan row offers "reword it or make it required". The constructor check (row 2) runs on whatever it gets.
- Smoke script (2026-12-16, slice-implement): the `-p --script --continue` run gives the same outcomes as
  `smoke.expected.txt`, exit 2; `SmokeScriptTests` green. Weather sample tests green (`ReadingAdded` still published).
- Decided overnight: the captured-flow fix is in code (the root drops its provider when it ends) rather than a
  doc line, because the plan row says "drop the reference when the root ends".
- Closed 2026-12-16 (overnight): gate green, 0 warnings; Commandeer.Console.Tests 268, Commandeer.Cmd.Tests 300,
  Commandeer.Asp.Tests 54, Cqrs.Abstractions.Tests 28, Architecture.Tests 22, ConsoleBookingAppTest 89,
  WeatherSampleTest 31, WeatherDesktopTest 20, WeatherWebTest 33, BookingAppTest 4.
- Review (fixed at close): the "Raise outside a request's handler" wording in dispatcher-only.md and the
  `EventCollector` remarks now says "of a top-level request": in a nested request the caller's `EventBehavior`
  segment is still open, so a -150 behaviour's event goes out with the caller's events instead of throwing.
- Review (fixed at close): the guide now also says that a behaviour outside `EventBehavior` raising after `next()`
  returned gets `Unexpected` although the command succeeded and its events went out (before F28 the event was
  dropped and the reply a success); recorded in D48.
- Review (fixed at close): the double blank line after `CaptureAsync` in ChainingTests.cs.
- Review note: if the app registered `new CqrsOptions { MaxNestingDepth = -1 }` before
  `AddCommandeerCqrs(configure)` and `configure` leaves the depth alone, registration throws
  `ArgumentOutOfRangeException` with parameter `configure`, which blames a delegate that set nothing. Harmless
  (it still fails at startup), left as is.
- Review note: `AddCommandeerCqrs(configure)` copies only `MaxNestingDepth` to and from the copy, so a future
  `CqrsOptions` property would be left out silently; a private `Clone`/`CopyTo` on `CqrsOptions` would keep it
  complete when the class grows.
- Review note, pre-existing and unchanged: the nested path reads `Root.Services` once, so a send that sees a
  provider just before the top-level request ends can still run against a scope being disposed (the old `Ended`
  race); the guide says concurrent sends are not supported. Recorded in D48.
- Review note: row 11 needed no edit to results-and-errors.md (it already used `IQuery<Booking>`), though Approach
  step 8 listed it. Row 9: the shared `Build` helper in ChainingTests now adds `.AddScoped<Marker>()` for every
  test, so the existing tests are not strictly unchanged; harmless.
