# H3 Embedding

Status: done
Plan row: | H3 Embedding | `services.AddCommandeer(assemblies)` registers the command registry, dispatcher and session factory in any container, and `CommandeerApp` uses the same registration, so every host has one setup; a session can be built from any `IServiceProvider`. On top of it `app.BuildSessionAsync()` (services and `OnStart`, no console) and `app.AddEventOutput()` raising `Written`; sinks are called on the caller's context; one command at a time per session. The design's embedding example keeps the session in a field and checks `IsClosed` before each line (`ExecuteAsync` throws once the session is closed). | M | H2a | tests: a session from a plain `ServiceCollection`; a test `SynchronizationContext` sees every sink call; two overlapping `ExecuteAsync` calls run in order; the console app's tests pass unchanged. |

## Goal

An app developer can host the Commandeer session inside their own app (a form, a service, a test): one
`services.AddCommandeer(...)` registration in any container, or `app.BuildSessionAsync()` with an event
output, then `ExecuteAsync` from a UI thread with every sink called back on that thread, one line at a time.

## Out of scope

- Aliases and other options for `AddCommandeer` in a plain container: `CommandeerApp.Aliases` keeps working
  through an internal overload; a public options overload comes with the generic host package (R4).
- Sinks taken from the container (`IOutputSink` services) and a hosted session: R4.
- The attach pipe (`EnableAttach`, `MapAttach`): R1. Watching events: R7.
- The weather desktop app and its chart: D1, D2.
- `IObservable<SessionOutcome>`: not planned (design open question 8; an adapter is a few lines in the app).
- Prompting for missing arguments in a desktop host (`IArgumentPrompter`, design 6.8): later.

## Segment and rules

Segment **app** (`Commandeer.Console`); cqrs only through `AddCommandeerCqrs`, unchanged.

- params and cqrs never reference each other; app is the only place they meet.
- Handlers return expected failures as a failed `Result` and let faults throw (D12); the session keeps
  turning faults into outcomes as today.
- The framework never writes to the console itself: an embedded session has **no** JSON default.
- Bad declarations (names, aliases, missing handlers) fail at startup: in `AddCommandeer`, before any
  session exists.
- Framework tests do not reference `samples/`. Request types in tests stay private unless a test scans
  them as commands (lessons: "Test assemblies are scanned as apps"); the container tests pass the request
  types they need, not the whole test assembly, where possible.
- Sinks run on the caller's context: no `ConfigureAwait(false)` on the way to the sinks, the gate included.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a plain `ServiceCollection` with `AddCommandeer(assembly)` and a query with a handler | a session is created from the built provider with a recording sink, and `ExecuteAsync("Echo(hi)")` runs | the outcome is a success with the handler's value, and the sink saw it | `CommandeerServiceCollectionTests.SessionFromPlainServiceCollection_RunsTheLine` | [x] |
| 2 | a command in the scanned assembly with no handler | `AddCommandeer(assembly)` | `InvalidOperationException` naming the command and the handler to write, as `RunAsync` does today; nothing is built | `CommandeerServiceCollectionTests.AddCommandeer_CommandWithoutHandler_Throws` | [x] |
| 3 | a session created from an outside provider | the session is disposed | no exit outcome is sent, `IsClosed` is true, and the provider and its singletons are still usable (the session does not own it) | `CommandeerServiceCollectionTests.DisposingASession_LeavesTheProvider` | [x] |
| 4 | a builder with an `OnStart` action and no output attached | `await app.BuildSessionAsync(...)`, then a line | the `OnStart` action ran before it returned; the outcome is returned; nothing is written to `app.Console.Output` (no prompt, no JSON default) | `CommandeerAppTests.BuildSessionAsync_RunsOnStart_WritesNoConsole` | [x] |
| 5 | a session from `BuildSessionAsync` and a singleton that is `IAsyncDisposable` | `await session.DisposeAsync()` | the singleton is disposed (the session owns its provider); no exit outcome is sent | `CommandeerAppTests.DisposingABuiltSession_DisposesItsServices` | [x] |
| 6 | `app.AddEventOutput()` attached after a recording sink | two lines run | `Written` is raised once per outcome, in order, after the recording sink got each one; with no subscriber nothing fails | `EventSinkTests.Written_RaisedForEveryOutcome_InAttachOrder` | [x] |
| 7 | a `Written` subscriber that throws on the first call | a line runs | the subscriber gets the outcome again as `Unexpected` without the request (D24); the other sinks and the caller get the original | `EventSinkTests.ThrowingSubscriber_GetsUnexpected_OthersGoOn` | [x] |
| 8 | a test single-thread `SynchronizationContext`, a handler that awaits with `ConfigureAwait(false)` and an async sink that yields | `ExecuteAsync` and `CloseAsync` are called on that context | every sink call (including the exit outcome) runs on that context's thread | `CommandSessionTests.Sinks_RunOnTheCallersContext` | [x] |
| 9 | the first line's handler blocked on a `TaskCompletionSource` | a second `ExecuteAsync` starts before the first finishes | the second handler does not start until the first outcome reached every sink; the sinks see first, then second | `CommandSessionTests.OverlappingLines_RunOneAtATime_InOrder` | [x] |
| 10 | a line still running, a second line waiting whose token is cancelled while it waits, then `Exit()` and one more line waiting | they finish | the cancelled one throws `OperationCanceledException` and reaches no sink; after `Exit()` a further waiting `ExecuteAsync` throws `InvalidOperationException` (closed); `CloseAsync` waits for the running line | `CommandSessionTests.WaitingLines_CancelOrClosed` | [x] |
| 11 | the console app's tests | `RunAsync` now builds its session through `AddCommandeer` and the session factory | `CommandeerAppTests` and `ConsoleHostTests` pass unchanged | existing tests | [x] |
| 12 | the booking sample | the smoke script (plan section 8) | output unchanged | manual | [x] |

## Approach

1. `Commandeer.Console/ICommandSession.cs`: `ICommandSession : IAsyncDisposable`; docs for the gate, the
   caller's context and what disposing does.
2. `Commandeer.Console/Core/CommandSession.cs`: a `SemaphoreSlim(1, 1)` around `ExecuteAsync` and
   `CloseAsync` (awaited without `ConfigureAwait(false)`), `DisposeAsync` (closed, no exit outcome; disposes
   the provider only when it owns it).
3. New `Commandeer.Console/ICommandSessionFactory.cs` (public) and `Core/CommandSessionFactory.cs`
   (internal): `CreateSession(params IOutputSink[] outputs)`, built from the registered `ConsoleCommands`
   and `IDispatcher`.
4. New `Commandeer.Console/CommandeerServiceCollectionExtensions.cs`: `AddCommandeer(params Assembly[])`
   and an internal overload with aliases; the type scan and `EnsureEveryCommandHasAHandler` (with
   `HandlerToWrite`, `DisplayName`) move here from `CommandeerApp`.
5. New `Commandeer.Console/EventSink.cs`: `public sealed class EventSink : IOutputSink` with
   `event Action<SessionOutcome>? Written`.
6. `Commandeer.Console/CommandeerApp.cs`: `AddEventOutput()`, `BuildSessionAsync(params Assembly[])`
   (registration, provider, `OnStart`, the app's sinks, no default), and `RunAsync` on top of the same
   private build plus the JSON default and the console host.
7. Tests: new `CommandeerServiceCollectionTests`, `EventSinkTests`; new rows in `CommandSessionTests`,
   `CommandeerAppTests`.

Deletes nothing public; the scan and handler check leave `CommandeerApp.RunAsync`.
`Commandeer.Architecture.Tests` needs no change (no new package).

## Docs

- `docs/user-guide`: a new page `embedding.md` (`BuildSessionAsync`, `AddEventOutput`, `AddCommandeer` and
  the session factory, threading, one line at a time, disposing), linked from `README.md`; `testing.md`
  gets a session from a `ServiceCollection`; `output-and-prompt.md` names the event output.
- Design: 6.1 (the "Until H3" paragraph, `ICommandSession : IAsyncDisposable`), 6.9 "Embedded", open
  question 8 marked decided (sinks and the event sink, no observable).
- `Commandeer.Console/README.md`: status and the H3 entry.
- MVP samples 3.1 already matches; check it still reads true.
- CQRS doc: no change.

## Manual check

- Smoke script (plan section 8): output unchanged.
- Nothing else to type: the desktop host comes in D2.

## Notes

- Decided 2026-12-14: the session factory takes its sinks as arguments (`CreateSession(params IOutputSink[])`),
  none from the container until R4. Disposing a session closes it without an exit outcome and disposes
  the provider only when the session owns it. `AddCommandeer` checks that every command has a handler when it
  is called, so handlers added by hand must be registered before it, as with `AddCommandeerCqrs`.
- Review (2026-12-14, /code-review): five findings, all fixed in the slice with tests where testable.
  `EventSink` calls each subscriber on its own, so only the one that throws gets the `Unexpected` retry
  (`EventSinkTests.ThrowingSubscriber_OnlyItGetsTheRetry`); a builder makes one session and `AddCommandeer`
  runs once per container, each with a clear error (`BuildingTwice_Throws_NamingTheCause`,
  `AddCommandeer_Twice_Throws_NamingTheCause`); a blank line neither waits nor is cancelled
  (`BlankLine_WithCancelledToken_IsStillBlank`); `IsClosed` is volatile; the docs say not to await
  `CloseAsync` or `DisposeAsync` from an output either.
- Manual check: the smoke script was run (piped) after the implementation and after the review fixes;
  output unchanged. Nothing else to check by hand until D2.
- Examples approved 2026-12-14. Branch for M2 (H3, D1, D2): `feature/m2-inside-other-apps`, cut from
  `feature/s4-hotel-california`.
