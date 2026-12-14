# F18 Attach shutdown leftovers

Status: done
Plan row: | F18 Attach shutdown leftovers | Finding from the F14 review (2026-12-14), in Cmd's attach server. In `AttachServer.RunAsync`, when the server stops while a remote line that has started is still running, `running.WaitAsync(waiting.Token)` throws, the `when (!stopping...)` filter skips the timeout handler, and the outer catch returns at once; `ServeAsync`'s `finally` then calls `Release(known?.Caller)` and disposes the caller's `WindowsIdentity` while the handler may still be running as that caller (`ICaller.Principal`), although the catch's comment says the session lets a running line finish first. Only at shutdown. Fix: in the stopping path, await `running` when `turn.Started` before returning (bounded by `DisposeAsync`'s stop wait), or release the caller only after the line has ended. | S | F14 | test: a remote line whose handler is still running when the server is disposed sees its caller's identity undisposed until it ends, and the identity is disposed after it ends; the audit still records the line. |

## Goal

A handler running a remote line when the attach server stops keeps its caller's identity (`ICaller.Principal`, on
Windows a `WindowsIdentity`) usable until the line ends, and the audit records that line as one that ran.

## Out of scope

- How the session itself closes: `CommandSession.DisposeAsync`/`CloseAsync` already wait for the running line before
  they stop the server (that is why `Line_ended_by_closing_session_is_audited` sees `Failed`); nothing changes there.
- Cancelling a running line at stop differently: the line's token is still the server's stop token, as today.
- A reply to the client at stop: the connection is closed at once, as today; only the release of the caller and the
  audit wait for the line.
- Anything else of the F14 review (all filed in F14 or dropped there).

## Segment and rules

Cmd (`Commandeer.Cmd/Attach`), tests in `Commandeer.Cmd.Tests`. No change in Console or the CQRS core.

- The framework never writes to the console; the audit stays the `Commandeer.Attach` event (R8).
- Narrowest access: the new seams are `internal` on `AttachSetup`, like `ReadCaller` and `AcceptBackOff`.
- Every new member gets `///` docs.
- Lessons: filter cancellation on the right token (lesson "Read the layer below"); tests that connect pass `--pid`
  or connect by the test's own process (the kit's `ConnectAsync` already does).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app with `MapAttach<NoteCommand>()`, a caller read as a `DisposableIdentity("alice")`, and a client whose `Note(a)` handler is held (`BeforeNote` waits) after it started | the attach server is disposed (not the session) | while the handler is held the identity is not disposed; the client's connection is closed without a reply; after the handler is released the identity is disposed once; the audit has one event for `Note(a)` with outcome `Failed` and request type `NoteCommand` (it ran, the server stopped) | `AttachSecurityTests.Caller_identity_outlives_a_line_running_at_stop` | [x] |
| 2 | as row 1, but the held handler waits on its own cancellation token (the line's token is the server's stop token) | the attach server is disposed | the handler ends cancelled; only then is the identity disposed (once); the audit has one event for `Note(a)` with outcome `Failed`, not `Refused` (it started, so it ran) | `AttachSecurityTests.Line_cancelled_by_stop_is_audited_as_failed` | [x] |
| 3 | as row 1, plus a second client (another `DisposableIdentity("bob")`) whose `Note(b)` waits for its turn behind `Note(a)` | the attach server is disposed while `Note(a)` is held | `Note(b)` never runs; bob's identity is disposed without waiting for `Note(a)` to end; its audit event is `Refused`; alice's identity is disposed only after `Note(a)` ends | `AttachSecurityTests.Line_waiting_at_stop_is_released_at_once` | [x] |
| 4 | as row 1, with the server's stop wait set to 200 ms (`AttachSetup.StopWait`) | the attach server is disposed and the handler stays held | `DisposeAsync` completes within about the stop wait (well under `Patience`) with the identity still not disposed; releasing the handler later disposes it | `AttachSecurityTests.Stop_wait_bounds_dispose_not_the_running_line` | [x] |
| 5 | the session is disposed while a remote line runs (existing test) | it runs | unchanged: the running line `Failed`, the waiting one `Refused` | `AttachSecurityTests.Line_ended_by_closing_session_is_audited` (existing) | [x] |
| 6 | the existing identity test | it runs | unchanged: disposed once, after the connection ends | `AttachSecurityTests.Caller_identity_is_disposed_with_its_connection` (existing) | [x] |

## Approach

1. `Commandeer.Cmd.Tests/TestApp.cs`: `HandlerLog.NoteToken`, the cancellation token the `Note` handler got, set
   before `BeforeNote` (row 2's handler waits on it).
2. `Commandeer.Cmd/Attach/AttachSetup.cs`: two internal test seams, documented as such:
   `TimeSpan StopWait` (default 5 s, passed to the server instead of the `StopWait` constant) and
   `AttachServer? Server` (the server `StartAsync` started last), so a test can dispose the server while a line
   runs; the session's own dispose waits for the line first and so cannot reach this path.
3. `Commandeer.Cmd/Attach/AttachServer.cs`:
   - constructor takes the stop wait; `DisposeAsync` uses it (its docs say a line already running keeps its
     connection's caller until it ends, and dispose returns after the stop wait at the latest).
   - `RunAsync`: when the wait ends because the server stops, drop the turn if the line has not started (audited
     `Refused`, return at once, as today); if it has started, await `running` before returning, so `ServeAsync`'s
     `finally` releases the caller only after the line has ended. A started line that then ends (with an outcome,
     cancelled or faulted) is audited `Failed` with its request type when known; the outer catch's `neverRan` is
     decided by `turn.Started` alone, and its comment says what really happens.
4. Tests rows 1-4 in `Commandeer.Cmd.Tests/AttachSecurityTests.cs`, next to
   `Caller_identity_is_disposed_with_its_connection`, using its `DisposableIdentity` and the kit's `WaitUntil`,
   `ConnectAsync`, `AuditEvents`.
5. Docs (below).

Deletes: the `StopWait` constant in `AttachServer` (moved to the seam's default) and the
`ex is OperationCanceledException or InvalidOperationException` part of `neverRan`.

## Docs

* `docs/user-guide/attach.md`: the caller bullet ("its identity is released when the connection closes") adds
  "and not before a line still running on it ends, also when the app stops"; the audit table's `Failed` row adds
  "or the server stopped while it ran".
* `docs/user-guide/security.md`: the identity row of its tests table also names row 1's test.
* `docs/commandeer-framework-design.md`: D34 gets an **F18** sentence (a running line keeps its caller until it
  ends when the server stops; audited `Failed`).
* `Commandeer.Console/README.md`: the attach status line at close (slice-close), if it names the release.
* `docs/commandeer-implementation-plan.md`: tick F18 at close (slice-close).

## Manual check

* `pwsh scripts/night/nightctl.ps1 gate` (build and every test) green on this Windows machine.
* The booking smoke script (plan section 8) piped into `ConsoleBookingApp` still runs as before (no change expected).
* Nothing needs a window: the stop path is reached only by disposing the server, which rows 1-4 do.

## Notes

* Decided overnight: the fix awaits the running line in the stopping path (the plan row's first option) rather than
  moving the release elsewhere, because the row names it first and it keeps the release in `ServeAsync`'s `finally`.
* Decided overnight: a line that started is audited `Failed` whatever ended it at stop (an outcome, its token
  cancelled, a fault), not `Refused`, because attach.md's audit table gives `Refused` for a line that waited and
  `Failed` for one that ran when the session closed, and the plan row asks that "the audit still records the line".
* Decided overnight: two internal seams on `AttachSetup` (`StopWait`, `Server`) instead of a public option, because
  the plan gives no public name and `ReadCaller`/`AcceptBackOff` are the precedent; the default stop wait stays 5 s.
* Decided overnight: the examples are approved by the night run; they follow the plan row, D34 and attach.md.
* Implemented overnight: `RunAsync` drops a line that has not started when its wait ends (timed out, or `Refused` at
  stop) and otherwise awaits it, so `ServeAsync`'s `finally` releases the caller only after it; `AnswerAsync` passes the
  line's request type, used in the audit when the line ended without an outcome. All files in **Approach** changed.
* Manual check run overnight: `nightctl.ps1 gate` green (0 warnings; Cmd.Tests 235, Console.Tests 151, others green);
  the booking smoke script gave the same outcomes and exit 2.
* Closed overnight (2026-12-14): `nightctl.ps1 gate` green again at close (0 warnings; Architecture.Tests 16,
  Cqrs.Abstractions.Tests 25, WeatherSampleTest 29, WeatherDesktopTest 20, BookingAppTest 4, Console.Tests 151,
  ConsoleBookingAppTest 87 with `SmokeScriptTests`, Cmd.Tests 235); no `*.json.saved` files.
* Review (night run): the fix is correct. Once `TryStart` has won, `outcome = done ?? await running` awaits the line,
  and `await running` cannot throw only because `waiting` was cancelled after the start
  (`ConsoleHost.RunElsewhereAsync` uses the token only for `_writing.WaitAsync`; `CommandSession.ExecuteAsync` uses
  `wait` only for the gate and the `start()` check, the handler gets `stopping`), so `ServeAsync`'s `finally` releases
  the caller only after the line ends. Dropping `ex is OperationCanceledException or InvalidOperationException` from
  `neverRan` is safe: the only `InvalidOperationException` from a closed session is `ThrowIfClosed`, before `start()`,
  so such a line is still audited `Refused` and row 5 keeps its meaning. No test was bent to pass.
* Residual risk (review, not blocking): in an embedded app with a UI context, if the form's message loop ends while a
  remote line is posted or running and never completes, `ServeAsync` never finishes, so that connection and its
  caller's identity stay held for the rest of the process (before F18 it returned at once). `DisposeAsync` is still
  bounded by the stop wait, so this matters only at process exit. Worth a sentence in D34 or a lesson if it bites.
* Open nit (review): `docs/user-guide/attach.md`, audit table, the `Refused` row names only "the session closed while
  the line waited"; a line still waiting when the server stops is also `Refused` (already true before F18, now tested
  by row 3). Adding "or the server stopped" would complete it; slice.md did not ask for it, so it was left.
* Open nit (review): `docs/user-guide/security.md` lists only row 1's test for the identity guarantee; rows 2 to 4
  (`Line_cancelled_by_stop_is_audited_as_failed`, `Line_waiting_at_stop_is_released_at_once`,
  `Stop_wait_bounds_dispose_not_the_running_line`) back it too. Optional.
* Nit (review): row 4's test checks `took < 3 s` rather than "about 200 ms"; it still tells the seam from the 5 s
  default, but the bound is loose.
* Nit (review): `AttachServer.RunAsync`'s request type is also used when the session closed or the server stopped
  while the line ran (`outcome.Request?.GetType() ?? type`), slightly beyond the catch path the Approach describes,
  but consistent with "`AnswerAsync` passes the line's request type" above.
