# C3 Exception behaviour

Status: done
Plan row: | C3 Exception behaviour | Move the dispatcher's `try/catch` into a behaviour; `OperationCanceledException` becomes `Error.Cancelled` when the caller's token was cancelled; a handler's own timeout stays `Unexpected` (H1). The full exception is logged (C5); the user sees a generic message with a short id that matches the log entry, not `ex.Message`. Decided before the M5 night run (design D37): the user sees `Error.Unexpected` "An unexpected error occurred (id 3f2a9c1b)." (8 lower-case hex characters) and `ExceptionBehavior` logs the full exception at Error with the same id; the caller's cancellation is `Error.Cancelled` "<Name> was cancelled.". Cqrs takes `Microsoft.Extensions.Logging.Abstractions` 9.0.0. | S | C1, C2 | tests, including cancellation; dispatcher has no `try/catch`; the reply's id matches the logged entry's; the exception's message is not in the reply. |

## Goal

An app's handler (or behaviour) that throws gives the user `Error.Unexpected` "An unexpected error occurred
(id 3f2a9c1b)." while the full exception goes to the app's log under the same id, and a request the caller
cancels comes back as `Error.Cancelled` "<Name> was cancelled." instead of an exception, all done by a built-in
`ExceptionBehavior` at `Order` -400 that `AddCommandeerCqrs` registers.

## Out of scope

- The per-request log line (request name, outcome code, duration, level per outcome): C5 `LoggingBehavior`.
  C3 writes only the one Error entry for an exception.
- `app.Logging` and a console logging provider in the booking sample: A5. Until then the booking console has no
  `ILoggerFactory`, so the entry goes nowhere and the user sees only the id (row 3 pins that this works).
- Ctrl+C in the console host, exit code 130 and showing "BookRoom was cancelled." at the prompt: A2. C3 only
  makes the dispatcher return `Error.Cancelled`; the hosts already pass the result on.
- Moving Commandeer's own validators into the chain and replacing them with FluentValidation: C4. They keep
  running before every behaviour (D38), so until C4 a validator that throws is outside `ExceptionBehavior` (see
  Notes).
- The session's own guard (`CommandSession.RunAsync`'s catch, for an `IDispatcher` that throws) and
  `ConsoleCommands.Parse`'s `Error.Unexpected(ex.Message)` for a constructor fault: they are in Console and not
  in the plan row; they stay as they are.
- Nested dispatch and its depth limit: C8.

## Segment and rules

Segment: cqrs (`Commandeer.Cqrs`: the new behaviour, the dispatcher, registration). Console gets doc changes
only (`ICommandSession.ExecuteAsync`'s summary and the user guide), because its outcome for a cancelled line
changes through the dispatcher.

- params and cqrs never reference each other; Cqrs gains `Microsoft.Extensions.Logging.Abstractions` 9.0.0
  (D37) and no project reference, so `Commandeer.Architecture.Tests` needs no new row (it checks Commandeer
  references only).
- Handlers return expected failures as a failed `Result` and let faults throw (D12): the fault becomes
  `Unexpected` in one place, the behaviour, and the dispatcher has no `try/catch` left.
- The core stays small (D1, D18): the behaviour is internal; nothing public is added. `Error.Cancelled` and
  `Error.Unexpected` exist since C1.
- The framework never writes to the console: the exception goes to `ILogger` only.
- The caller's cancellation is filtered on the caller's token (lesson "Read the layer below before adding a
  guard"): `ex is OperationCanceledException && cancellationToken.IsCancellationRequested`.
- Framework tests do not reference `samples/`; test request types stay private unless needed as commands.

## Examples

Tests are in `Commandeer.Console.Tests` (where the cqrs tests live), new class `ExceptionBehaviorTests`. Each row
builds a `ServiceCollection` with `AddCommandeerCqrs(typeof(ExceptionBehaviorTests).Assembly)`; rows that read
the log register a test `ILoggerFactory` (a fake that records level, message, state and exception; Logging
Abstractions only).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | handlers that throw `InvalidOperationException("secret detail")` for a query, a command, a command with a value | each is sent through its typed dispatcher, and one through `IDispatcher.SendAsync(object)`; the query is sent twice | each result is `Unexpected` whose message matches `^An unexpected error occurred \(id [0-9a-f]{8}\)\.$` and does not contain "secret detail"; the two query failures have different ids | `ExceptionBehaviorTests.Fault_becomes_unexpected_with_an_id_and_no_exception_message` | [x] |
| 2 | a test `ILoggerFactory`; the throwing query of row 1 | the query is sent | exactly one entry at `LogLevel.Error` whose `Exception` is the thrown instance, whose formatted message contains the reply's id and the request name, and whose state carries the id as `ErrorId` | `ExceptionBehaviorTests.Logged_entry_has_the_reply_id_and_the_exception` | [x] |
| 3 | no `ILoggerFactory` registered | the throwing query is sent | the same `Unexpected` reply with an id; nothing throws | `ExceptionBehaviorTests.Without_logging_the_reply_still_has_an_id` | [x] |
| 4 | a handler that calls `ThrowIfCancellationRequested`, and one that waits on the token; a test `ILoggerFactory` | the first is sent with an already cancelled token, the second is cancelled while it waits | both results are `Error.Cancelled("<RequestName> was cancelled.")` (no exception reaches the caller); nothing is logged at Error | `ExceptionBehaviorTests.Callers_cancellation_becomes_cancelled` | [x] |
| 5 | a handler that throws `TaskCanceledException("The request timed out.")` with the caller's token untouched; a handler that throws `InvalidOperationException` after the caller's token was cancelled | each is sent | both are `Unexpected` with an id (logged at Error): only an `OperationCanceledException` while the caller's token is cancelled is `Cancelled` | `ExceptionBehaviorTests.Only_the_callers_cancellation_is_cancelled` | [x] |
| 6 | a behaviour with the default `Order` that throws; a handler whose constructor dependency is not registered | each request is sent | both are `Unexpected` with an id: a behaviour inside -400 and the handler's resolution are covered | `ExceptionBehaviorTests.Behaviour_and_handler_resolution_faults_are_caught` | [x] |
| 7 | an app behaviour at `Order` -500 that records the result of `next()`, around a throwing handler; another at -500 that throws itself | each request is sent | the first saw the `Unexpected` failure with an id (it runs outside `ExceptionBehavior`); the second's exception reaches the caller of `SendAsync` unchanged | `ExceptionBehaviorTests.Behaviour_outside_the_builtin_sees_the_failure_and_its_own_throw_escapes` | [x] |
| 8 | `AddCommandeerCqrs` called twice (as an app does when Console calls it too) and a test `ILoggerFactory` | the throwing query is sent | one `Unexpected` reply and exactly one Error entry: the behaviour is registered once | `ExceptionBehaviorTests.Registering_cqrs_twice_adds_the_behaviour_once` | [x] |
| 9 | the `Dispatcher` registered on its own (`AddSingleton<IDispatcher, Dispatcher>()`, no `AddCommandeerCqrs`) and a throwing handler | the query is sent | the `InvalidOperationException` reaches the caller: the dispatcher itself catches nothing | `ExceptionBehaviorTests.Dispatcher_without_the_behaviour_catches_nothing` | [x] |
| 10 | a `CommandSession` over the dispatcher from `AddCommandeerCqrs`, a recording sink, and a command whose handler waits on its token | `ExecuteAsync("Slow()", token)` and the token is cancelled while the handler waits | the call returns an outcome of kind `Result` with `Error.Cancelled("SlowCommand was cancelled.")` (the request type `SlowCommand`, typed as `Slow()`), and the sink got that outcome | `ExceptionBehaviorTests.Session_line_cancelled_while_running_is_a_cancelled_outcome` | [x] |
| 11 | `Dispatcher.cs` after the change | read by hand (review) | it contains no `try` or `catch` | by hand | [x] |

Existing tests whose expectation changes by design (the plan replaces `ex.Message` by the id message and turns
the caller's cancellation into `Error.Cancelled`); each is rewritten to the new rule, none is deleted:

- `DispatcherTests.CancellationNobodyAskedFor_IsUnexpected` builds the bare `Dispatcher`: register
  `AddCommandeerCqrs()` and the handler, and assert `Unexpected` with the id message instead of "The request
  timed out.".
- `CommandQueryDispatcherTests.CommandThatThrows_IsUnexpected_AsThroughTheGeneralDispatcher`: `Unexpected` with
  the id message instead of "Negative amounts are a bug.".
- `CommandQueryDispatcherTests.CallersOwnCancellation_PassesThrough`: becomes
  `CallersOwnCancellation_IsCancelled`, asserting `Error.Cancelled("CountQuery was cancelled.")`.
- `PipelineBehaviorTests.Exception_in_a_behaviour_is_handled_as_a_handlers`: `Unexpected` with the id message
  instead of "boom", and the cancelled call gives `Error.Cancelled` instead of throwing.

Tests that keep passing unchanged and why: `DispatcherTests.Cancellation_IsNotTurnedIntoAFailure` and the
`CommandSessionTests` build the bare `Dispatcher` without behaviours (the session's own guard then still turns
a fault into `Unexpected` with the outer message); `ProcessRunTests`, `AttachClientTests` and
`HostProcessTests` check only the `Unexpected` code and exit 70.

## Approach

1. `Commandeer.Cqrs/Commandeer.Cqrs.csproj`: add `Microsoft.Extensions.Logging.Abstractions` 9.0.0 (the version
   `Commandeer.Cmd` already uses).
2. `Commandeer.Cqrs/ExceptionBehavior.cs` (new): internal sealed
   `ExceptionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>` with
   `Order => BehaviorOrder.Exception`; constructor `(ILoggerFactory? loggerFactory = null)` (MS DI passes the
   default when no logging is registered), logger category `Commandeer.Cqrs.ExceptionBehavior`. `HandleAsync`
   awaits `next()`; `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)` gives
   `Error.Cancelled($"{typeof(TRequest).Name} was cancelled.")`; `catch (Exception ex)` makes an id with
   `RandomNumberGenerator.GetHexString(8, lowercase: true)`, logs
   `LogError(ex, "{RequestName} failed with an unexpected error (id {ErrorId}).", name, id)` and returns
   `Error.Unexpected($"An unexpected error occurred (id {id}).")`. A source-generated `LoggerMessage` is fine too
   if the message and the `ErrorId` state name stay.
3. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: `AddCommandeerCqrs` adds
   `ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(ExceptionBehavior<,>))` with
   `TryAddEnumerable`, so a second call adds nothing (row 8). Update its `///` summary.
4. `Commandeer.Cqrs/Dispatcher.cs`: delete the `try/catch` in `InScopeAsync` (it becomes a plain scope and
   send, or is inlined); update the class summary: faults and the caller's cancellation are the
   `ExceptionBehavior`'s job, registered by `AddCommandeerCqrs`.
5. `Commandeer.Cqrs/BehaviorOrder.cs`: the `Exception` constant's doc points at `ExceptionBehavior{TRequest, TResponse}`.
6. `///` docs that state the old rule: `Commandeer.Cqrs.Abstractions` (`IDispatcher`, `ICommandDispatcher`,
   `IQueryDispatcher`, `IRequestHandler.HandleAsync`, `Error.UnexpectedCode`, `Error.CancelledCode`) and
   `Commandeer.Console/ICommandSession.cs` (`ExecuteAsync`: a line cancelled while it runs comes back as a
   `Cancelled` outcome and reaches the sinks; `OperationCanceledException` remains for a line cancelled while
   it waits). Search for "exception's message", "passes through" and "OperationCanceledException".
7. `Commandeer.Console.Tests/ExceptionBehaviorTests.cs` (new): rows 1–10, test first, with a small recording
   `ILoggerFactory`/`ILogger` in the test file.
8. Rewrite the four existing tests listed under Examples.
9. Run `Commandeer.Architecture.Tests` (no change expected) and the gate.

Deleted: the dispatcher's `try/catch` (and the `InScopeAsync` helper if it becomes trivial).

## Docs

- `docs/user-guide/dispatcher-only.md` (lines 49–52): a fault from a behaviour or handler is `Unexpected` "An
  unexpected error occurred (id …)." and the exception is logged at Error under that id through the app's
  `ILoggerFactory`; the caller's cancellation is `Cancelled` "<Name> was cancelled."; a behaviour below -400
  runs outside and handles its own exceptions; the bare `Dispatcher` is internal, so apps always get the
  behaviour from `AddCommandeerCqrs`.
- `docs/user-guide/requests-and-handlers.md` (lines 80–84): same rule for handler authors (look up the id in
  the log; cancellation becomes `Cancelled`, a handler's own timeout stays `Unexpected`).
- `docs/user-guide/results-and-errors.md` (table rows `Cancelled` and `Unexpected`): who creates them now.
- `docs/user-guide/embedding.md` ("Cancelling" bullet): a line cancelled while it runs gives a `Cancelled`
  outcome that reaches every output; a waiting line still throws.
- `Commandeer.Console/README.md`: the status row for pipeline behaviours (the exception behaviour is done).
- `docs/commandeer-cqrs.md` (lines 78–81, 93, 99, 119 and 3.1): the rule moves to `ExceptionBehavior`; C3 done.
- `docs/commandeer-framework-design.md` 4.2 (near line 354): the built-in at -400 exists since C3; record the
  overnight decisions below as a decision row at close.

## Manual check

- `dotnet build` and `dotnet test` (includes `SmokeScriptTests`: the smoke script has no throwing command, so
  `smoke.expected.txt` does not change).
- `pwsh scripts/night/nightctl.ps1 gate`.
- The smoke script by hand from `samples/BookingApp/ConsoleBookingApp` (plan section 8): same output, exit 2.
- Nothing needs a person: no window or chart is involved. The booking console shows a fault's id once A5 gives
  it a logger; seeing the matching log line by hand belongs to A5's check.

## Notes

- Decided overnight: the log entry's message is "{RequestName} failed with an unexpected error (id {ErrorId}).",
  with the id in the state as `ErrorId`, because D37 fixes the reply and the level but not the log text; the
  named placeholder lets a structured log be searched by the id the user reports.
- Decided overnight: `ExceptionBehavior` takes an optional `ILoggerFactory` (default null, then no entry) with
  the category `Commandeer.Cqrs.ExceptionBehavior`, because the booking console has no logging until A5 and
  `AddCommandeerCqrs` must not register a `NullLoggerFactory` that an app's later `AddLogging` (which uses
  `TryAdd`) would not replace; a fixed category reads better than the closed generic type's name.
- Decided overnight: the "<Name>" in "<Name> was cancelled." is `typeof(TRequest).Name`, because that is the
  name the dispatcher already uses in "No handler is registered for <Name>." and D37's example ("BookRoom") is
  the request type's name. Cqrs never sees the console name (`Slow` for `SlowCommand`, or a `[ConsoleCommand]`
  name): params and cqrs do not reference each other.
- Decided overnight: the id comes from `RandomNumberGenerator.GetHexString(8, lowercase: true)`, because D37
  asks for 8 lower-case hex characters and nothing says it must be derived from anything; ids are not
  guaranteed unique, only short enough to read out and match against the log.
- Decided overnight: `AddCommandeerCqrs` registers the behaviour with `TryAddEnumerable`, because Console's
  `AddCommandeer` calls `AddCommandeerCqrs` and an app may call it too; two `ExceptionBehavior`s would log one
  fault twice.
- Decided overnight: Commandeer's own validators keep running before every behaviour (D38) until C4, so a
  validator that throws, and a behaviour whose construction throws (resolved before the chain runs), are outside
  `ExceptionBehavior` and reach the caller as exceptions; in the console, `-p` and `-r` the session's guard
  still turns them into `Unexpected`. This follows D38 and the plan, where C4 moves validation into the chain at
  -200; moving it in C3 would change C2's decision and take C4's work. C4 closes the validator gap.
- Decided overnight: a behaviour with `Order` below -400 runs outside `ExceptionBehavior`, sees its
  `Unexpected` and `Cancelled` results, and what it throws itself reaches the caller (row 7), because D37 puts
  the built-in at -400 and lets an app behaviour pick a lower order to run outside the built-ins.
- Consequence for the hosts, no code change: a `-p`/`-r`/console line whose token is cancelled while it runs
  now gives a `Cancelled` outcome (exit 1 for `-p`) that reaches the outputs, instead of an
  `OperationCanceledException`; A2 builds Ctrl+C and exit 130 on that.
- Examples approved overnight: they follow the plan row, D37 and the slice rules (10 test rows and one review
  check for an S slice; rows 8–10 cover the registration, the "no try/catch" promise and the session effect
  that A2 relies on).
- For A2: a request type named `BookRoomCommand` is cancelled as "BookRoomCommand was cancelled."; D37's console
  text "BookRoom was cancelled." holds for a type named `BookRoom`. If A2 wants the console name, the console
  host re-words the `Cancelled` outcome it shows; the cqrs message stays the type's name.
- Implemented overnight: rows 1–10 test-first (all ten red on the missing behaviour first), row 11 checked by hand
  (`Dispatcher.cs` has no `try` or `catch`); the four tests listed under Examples were rewritten as stated. The
  smoke script by hand gave the expected output and exit 2, except the `Search` line whose period starts from
  today's date (the test pins the clock); `SmokeScriptTests` pass. No manual check is left open.
- Reviewers (overnight, 2026-12-16): rows 1–10 match their slice rows and none is bent to pass; row 11 holds;
  `ExceptionBehavior` follows the approach; nothing public was added. Their doc nits were taken at close:
  `IDispatcher.SendAsync`'s summary says "a behaviour inside the built-in one, or the handler";
  dispatcher-only.md says `Order` -400 itself is reserved (an app behaviour at exactly -400 registered before
  `AddCommandeerCqrs` would run outside, by the stable sort) and that until C4 a validator's exception reaches
  the caller, as does commandeer-cqrs.md 2.3; `ICommandSession.ExecuteAsync`'s `OperationCanceledException` text
  now also covers a dispatcher not built by `AddCommandeerCqrs`. Still true and left as is: the
  `<exception cref="OperationCanceledException">` texts in Messaging.cs say "only from a behaviour that runs
  outside Commandeer's own", while until C4 a validator that throws one is outside the chain too (C4 closes it);
  the README's historical "Changed" entry for H1 (around its line 430) still says the caller's cancellation
  passes through, as it did then.
- Recorded at close as design D39 (the overnight decisions above).
