# F29 Cancellation review leftovers

Status: done
Plan row: | F29 Cancellation review leftovers | Findings from the A2 review (2026-12-16), in Console, Cmd and Asp. `ConsoleHost.WaitForLineAsync`: a Ctrl+C that arrives after `ReadLine` returns but before `_line` is set is counted as an idle press, and the drain of `_idlePresses` under the lock throws it away, so the typed line runs uncancelled and no message appears: cancel the new line when the drained queue held a press. Each read that wins `Task.WhenAny` leaves its `WaitToReadAsync()` waiter registered on the unbounded channel, about one per typed line until the next idle press: share one waiter, or cancel it per read. `ProcessRunner`: an `IDispatcher` without the exception behaviour that lets the caller's `OperationCanceledException` through ends the run with 130 but the cancelled line reaches no sink, so a `-p` JSON consumer sees no line for it; give it a `Cancelled` outcome, and fix the comment that calls it "cancelled before it started". `CommandeerHostExtensions.RunOrProcessAsync` creates a `ConsoleInterruptSource` per call without disposing it: `using`. Tests: `HostProcessTests` has no case for a token-honouring line on a generic host's `-p` run reading "Hold was cancelled."; `FakeInterrupts.Interrupted` and `Dispose()` lack `<inheritdoc />`. Docs: the user guide does not say that after the first press a handler ignoring its token cannot be ended with Ctrl+C (`-p`, `-r`, the prompt); attach.md's "Exit codes ... 0, 1, 2, 70" line could add "130 (Ctrl+C, above)". | S | A2 | tests: a press between `ReadLine` returning and the line starting cancels that line with its message; many typed lines leave no pile of channel waiters; a dispatcher that throws `OperationCanceledException` gives the `-p` run's outputs a `Cancelled` line and 130; a generic host's `-p` line honouring its token reads "Hold was cancelled."; the doc lines. |

## Goal

A console user's Ctrl+C that lands just as they press Enter cancels that line instead of being lost, a long prompt
session no longer piles up channel waiters, a `-p` run whose dispatcher lets the caller's cancellation through still
gives its JSON consumer a `Cancelled` line before exiting 130, a generic host's `-p` run no longer leaks its
interrupt source, and the guide says what Ctrl+C cannot do with a handler that ignores its token.

## Out of scope

- Ending a handler that ignores its token (a second press that kills it, D37 keeps "ignored until it ends"); a
  later slice if the owner wants one.
- Cancelling the running app's handler from an `-r` client (R-track, "cancelling the handler comes later").
- Any change to the two-press rule, the 2 s window, the messages or the exit codes (D37, D44).
- Re-wording a dispatcher's own `Unexpected`: only the caller's own `OperationCanceledException` changes (lesson
  "Read the layer below before adding a guard").
- F30's items.

## Segment and rules

Segments: **Console** (`ConsoleHost`, `CommandSession`), **Cmd** (`ProcessRunner`'s comment, its tests'
`FakeInterrupts`), **Asp** (`CommandeerHostExtensions.RunOrProcessAsync`, `HostTestApp`, `HostProcessTests`), plus
the user guide. The CQRS core does not change (Positioning, D1). Rules: handlers return expected failures and let
faults throw (D12); the framework never writes to the console except through the host's own output (prompt, idle
message); only the caller's own cancellation is a `Cancelled` outcome, a handler's own timeout stays `Unexpected`
(lessons); internal seams stay internal and documented with `///`; framework tests do not reference `samples/`; no
new package.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | the console host at its prompt with a fake interrupt source, and the internal test hook `ConsoleHost.LineRead` (called after `ReadLine` returned a line, before it becomes the typed line) pressing Ctrl+C once | the user types `Note(x)` | the press is not counted as an idle press: no "Press Ctrl+C again to exit." is written, the line is cancelled before its turn, so it does not run and reaches no sink (as A2's example 7), and the prompt is written again; the next line runs normally | `ConsoleHostTests.InterruptJustAfterTheLineIsRead_CancelsIt` | [x] |
| 2 | the console host idle, one press answered with "Press Ctrl+C again to exit." | the user types `Note(x)` | the answered press does not cancel the line: it runs and its outcome reaches the sinks (only an unanswered press cancels the new line) | `ConsoleHostTests.AnsweredIdlePress_DoesNotCancelTheNextLine` | [x] |
| 3 | the console host | 50 lines are typed one after another, then Ctrl+C at the idle prompt | at most one waiter on the idle-press channel was started for all the reads (the internal count `ConsoleHost.PressWaitersStarted` is 1), and the press is still answered with "Press Ctrl+C again to exit." | `ConsoleHostTests.TypedLines_ShareOnePressWaiter` | [x] |
| 4 | a session over an `IDispatcher` without the exception behaviour that throws `OperationCanceledException` on the caller's token, and two sinks | the caller cancels while `Note(x)` runs | `ExecuteAsync` returns (does not throw) the outcome `Cancelled` "Note was cancelled.", and both sinks get it; a token cancelled before the line starts still throws and reaches no sink (existing `CallerCancellation_PassesThrough`) | `CommandSessionTests.DispatcherLettingTheCallersCancellationThrough_GivesCancelled` | [x] |
| 5 | a session over a dispatcher that throws `OperationCanceledException` for its own timeout, the caller's token not cancelled | `Note(x)` runs | still `Unexpected` with the exception's message (unchanged) | existing `CommandSessionTests.HandlerTimeout_IsUnexpected_NotACancellation` | [x] |
| 6 | a console app with `-p "Note(a)" -p "Note(b)" --continue --output json`, its `IDispatcher` replaced by one that waits and throws the caller's `OperationCanceledException`, and a fake interrupt source | Ctrl+C while `Note(a)` runs | stdout has one JSON line for `Note(a)` with error code `Cancelled` and "Note was cancelled.", `Note(b)` does not run, the session is closed, exit 130 | `ProcessRunTests.DispatcherLettingCancellationThrough_WritesACancelledLineAnd130` | [x] |
| 7 | a generic host's `-p "Hold(a)"` run whose `HoldGate` is set to honour the token (`HoldGate.HonourToken`) and a fake interrupt source | Ctrl+C while `Hold(a)` runs | exit 130, the JSON line's error is `Cancelled` "Hold was cancelled." | `HostProcessTests.Interrupt_TokenHonouringLine_ReadsCancelled` (Asp.Tests) | [x] |
| 8 | `RunOrProcessAsync(host, args, output, error)` | it returns, by either branch or by a throw | the `ConsoleInterruptSource` it created is disposed (`using`) | by hand (code read) | [x] |
| 9 | `Commandeer.Cmd.Tests/FakeInterrupts.cs` and the private `FakeInterrupts` in `HostProcessTests` | the code is read | `Interrupted` and `Dispose()` carry `<inheritdoc />` | by hand (code read) | [x] |
| 10 | `ProcessRunner.RunAsync` | the code is read | the comment on the caught `OperationCanceledException` says the line was cancelled while it waited for its turn (it reached no sink), not "before it started" | by hand (code read) | [x] |
| 11 | the user guide | requests-and-handlers.md "Honour the `CancellationToken`", output-and-prompt.md's Ctrl+C row, runs-and-scripts.md's Ctrl+C paragraph | they say that after the first press a handler ignoring its token cannot be ended with Ctrl+C: at the prompt and in a `-p` run later presses wait for it (close the window or kill the process), and an `-r` client leaves with 130 while the line runs on in the app | by hand (grep) | [x] |
| 12 | attach.md, the `-r` client's "Exit codes" bullet | read | it lists 130 (Ctrl+C, above) after 0, 1, 2, 70 | by hand (grep) | [x] |
| 13 | A2's existing tests (`ConsoleHostTests`, `ProcessRunTests`, `HostProcessTests`, `InterruptProcessTests`) | the suite runs | all stay green, unchanged | existing | [x] |

## Approach

1. `Commandeer.Console/Core/CommandSession.cs` (`RunAsync`): catch `OperationCanceledException` from the dispatcher
   when the caller's token is cancelled and make it `Error.Cancelled("<Name> was cancelled.")` (the same wording as
   today's re-wording), so it is delivered like any outcome (rows 4, 5). This is what `ICommandSession.ExecuteAsync`'s
   doc already promises; only the wait for the turn still throws.
2. `Commandeer.Console/Core/ConsoleHost.cs`:
   - `WaitForLineAsync`: when a line is read, the drain of `_idlePresses` under the lock creates `_line` already
     cancelled if the queue held a press (an unanswered press came with the line); `ExecuteTypedAsync` then drops it
     (rows 1, 2). An internal `Action? LineRead` hook (for tests, `///` docs) is called after `await read` gave a
     line and before the lock.
   - Keep one `WaitToReadAsync()` task in a field across reads, starting a new one only after the previous one
     completed and was drained; an internal `PressWaitersStarted` count for tests (row 3).
   - `ExecuteTypedAsync`'s comment: the catch is for a line cancelled while it waited for the session.
3. `Commandeer.Cmd/ProcessRunner.cs`: the comment (row 10); doc remarks unchanged otherwise.
4. `Commandeer.Asp/CommandeerHostExtensions.cs`: the 4-argument overload creates the source with `using var` and
   awaits the 5-argument one (row 8).
5. `Commandeer.Asp.Tests/HostTestApp.cs`: `HoldGate.HonourToken` (default false); `HoldCommandHandler` awaits
   `gate.Released.WaitAsync(cancellationToken)` when it is set. `HostProcessTests`: row 7, and `<inheritdoc />` on its
   private `FakeInterrupts`.
6. `Commandeer.Cmd.Tests/FakeInterrupts.cs`: `<inheritdoc />` (row 9). `ProcessRunTests`: row 6.
7. `Commandeer.Console.Tests/ConsoleHostTests.cs` (rows 1-3), `CommandSessionTests.cs` (row 4).
8. Docs (rows 11, 12).

Nothing is deleted.

## Docs

- User guide: requests-and-handlers.md, output-and-prompt.md, runs-and-scripts.md, attach.md (rows 11, 12).
  embedding.md already says a line cancelled while it runs comes back as `Cancelled`; no change.
- Design doc 6.4: add that a press arriving as the line is read cancels that line, and that a dispatcher letting the
  caller's cancellation through still gives a `Cancelled` outcome.
- `Commandeer.Console/README.md`: no change expected (status unchanged).

## Manual check

- Smoke script (plan section 8) through `SmokeScriptTests`: unchanged output.
- Windows Terminal, `Commandeer.Cmd.TestApp`: `Sleep(30000)` then Ctrl+C gives "Sleep was cancelled." and the
  prompt; typing a line and pressing Enter and Ctrl+C together never runs the line uncancelled.

## Notes

- Decided overnight: a press that arrives between `ReadLine` returning and the line becoming the typed line cancels
  that line before its turn, so it does not run, reaches no sink and the prompt comes back, as A2's example 7 does
  for a press while a typed line waits; because the plan row says "cancel the new line when the drained queue held a
  press" and the session refuses a line whose token is cancelled before it starts without an outcome
  (`ICommandSession.ExecuteAsync`, `CallerCancellation_PassesThrough`). The row's "with its message" is read as the
  line's cancellation (no "Press Ctrl+C again to exit." for that press), not a new outcome for a line that never ran.
- Decided overnight: the `-p` fix for a dispatcher that lets the caller's `OperationCanceledException` through goes
  in `CommandSession`, not `ProcessRunner`, because the runner cannot reach the sinks and
  `ICommandSession.ExecuteAsync`'s doc and embedding.md already promise a `Cancelled` outcome for a line cancelled
  while its request runs; so the prompt, `-p` and embedded sessions all get it.
- Decided overnight: the waiters are fixed by sharing one `WaitToReadAsync` task across reads (the row's first
  option), because cancelling per read relies on the channel removing cancelled waiters.
- Open manual check (overnight): Windows Terminal, `Commandeer.Cmd.TestApp` at its prompt: type `Sleep(30000)`,
  Ctrl+C, then two Ctrl+C at the idle prompt; the A2 behaviour is unchanged.
- Decided overnight: row 6's "`IDispatcher` replaced" is done with an app behaviour at `Order` -500, outside the
  exception behaviour, that rethrows the caller's cancellation after the pipeline returned, because an app cannot
  replace `IDispatcher` (`AddCommandeerCqrs` registers it after the app's services) and `IPipelineBehavior.Order`'s
  docs say what such a behaviour throws reaches the caller; the session sees the same exception either way.
- `ICommandSession.ExecuteAsync`'s docs said a dispatcher letting the caller's cancellation through throws; they now
  say it gives the `Cancelled` outcome, and the exception is only for a line cancelled before its request started.
- Rows 2, 6 and 7 passed as soon as they were written: row 2 guards existing behaviour, and rows 6 and 7 came after
  the session fix of row 4 (row 6 fails without it: the line reaches no sink).
- Smoke script: `SmokeScriptTests` (ConsoleBookingAppTest) green, output unchanged.
- Open manual check (overnight): Windows Terminal, `Commandeer.Cmd.TestApp`: `Sleep(30000)` then Ctrl+C gives "Sleep
  was cancelled." and the prompt; typing a line and pressing Enter and Ctrl+C together never runs the line
  uncancelled. The owner confirms it.
- Review (overnight): the drain cancels the new line when any press is queued, a leave press too. A user whose first
  idle press was answered and whose second press lands within 2 s as Enter is pressed now sees the line cancelled and
  stays at the prompt, where the two-press rule says the app should leave. Before F29 the line ran and the app also
  stayed, so it is not a regression. Leaving when the drained queue held a leave press touches D37's two-press rule
  (out of scope); a later slice if the owner wants it.
- Review (overnight): `CommandSession`'s new catch also gives `Cancelled` (not the documented exception) when the token
  is cancelled in the tiny window after the gate's `ThrowIfCancellationRequested` and before `SendAsync` starts. The
  window is negligible and the outcome sensible.
- Review (overnight): row 3 checks `PressWaitersStarted == 1` after 50 lines; that proves the shared waiter, not
  directly that the channel holds no waiters (the internal count is the agreed proxy).
- Review nits left: the new private test helpers' members (`LettingCancellationThrough.Order`/`HandleAsync` in
  `ProcessRunTests`, `LettingThroughDispatcher.Started`/`SendAsync` in `CommandSessionTests`) have no
  `<inheritdoc />`; `ICommandSession.cs` has a short line mid-paragraph after the inserted sentence.
