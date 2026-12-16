# A2 Cancellation

Status: done
Plan row: | A2 Cancellation | The session's `ExecuteAsync` takes a `CancellationToken`. The console host cancels it on Ctrl+C and returns to the prompt; a second Ctrl+C at the prompt exits. A cancelled command is shown as cancelled, not as `Unexpected` (since C3 the dispatcher returns the caller's cancellation as `Error.Cancelled` "<Name> was cancelled." with the request type's name, and the session passes it to the outputs like any outcome; a line cancelled while it waits for the one before still throws `OperationCanceledException`). Other hosts pass their own token. Decided before the M5 night run (design D37): while a command runs, Ctrl+C cancels it, shows "BookRoom was cancelled." and returns to the prompt; at an idle prompt the first Ctrl+C prints "Press Ctrl+C again to exit." and a second within 2 s exits with 0. A `-p` run cancelled by Ctrl+C exits 130 (a new exit code: runs-and-scripts.md and attach.md list it). An `-r` client stops waiting and exits 130 while the remote line runs on in the app; cancelling remote lines is not in M5. Ctrl+C reaches the console host through an internal seam. Left by C3: the cqrs message names the request type (`BookRoomCommand was cancelled.` for a type named `BookRoomCommand`); for D37's "BookRoom was cancelled." with a command whose type name differs, the console host re-words the `Cancelled` outcome it shows. | S | C3, H1 | test with a cancelled token; manual check; seam tests on both CI jobs (a running line cancelled, the idle two-press exit, a single press then 2 s with no exit); a `[Platform("Linux")]` test sends a real SIGINT to a `-p` run (130) and twice to the prompt (0); Windows' real Ctrl+C is an owner's manual check. |

## Goal

An app user presses Ctrl+C to stop a long command and gets "Bookings was cancelled." and the prompt back, leaves an
idle prompt with two presses within 2 s, and a script can tell a `-p` or `-r` run stopped with Ctrl+C (exit 130) from
a failed one (1), without the app writing any cancellation code beyond honouring its handlers' token.

## Out of scope

- Cancelling the remote line itself when an `-r` client gives up: the line runs on in the app (not in M5, D37).
- Ctrl+C inside live views (`Watch`, `Tail`): A12 builds on this seam.
- The booking sample turning on console comfort (colours, history, Tab): S5. The sample has no long command; it gets
  Ctrl+C at the prompt from the framework without a change of its own.
- A second Ctrl+C that kills a handler ignoring its token: see Notes.
- Ctrl+C in an embedded session (`BuildSessionAsync`) or an ASP.NET app's prompt-less run: those hosts pass their own
  token (embedded) or stop with the generic host (`host.RunAsync()`), unchanged.

## Segment and rules

- **Console** (`Commandeer.Console`): the session's re-wording of a cancelled outcome, the console host's Ctrl+C
  handling and the internal interrupt seam.
- **Cmd** (`Commandeer.Cmd`): `-p` exit 130 (`ExitCodes`, `ProcessRunner`, `RunOrProcessAsync`), the `-r` client's 130.
- **Asp** (`Commandeer.Asp`): a generic host's `-p` run uses the same runner, so it gets 130 too.
- The CQRS core does not change (Positioning, D1): C3 already turns the caller's cancellation into `Error.Cancelled`.
- Rules: handlers return expected failures and let faults throw (D12); the framework never writes to the console
  itself except through the host's own `ConsoleHostOptions.Output` (the prompt and the idle Ctrl+C message);
  framework tests do not reference `samples/`; OS-specific tests use `[Platform("Linux")]` (D33); no new package.
- Seam: an internal `IInterruptSource` in `Commandeer.Console/Core` (an `Interrupted` event and `IDisposable`), whose
  default registers SIGINT with `PosixSignalRegistration` (Ctrl+C on Windows too) and cancels the default
  termination; the clock for the 2 s window is `TimeProvider` (BCL), so tests use a hand-written fake, no
  `Microsoft.Extensions.TimeProvider.Testing`.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a command `Note` whose request type is `NoteCommand`, its handler waiting on its token | the caller cancels the token passed to `ExecuteAsync` while it runs | the outcome is `Cancelled` "Note was cancelled." (the command's name, not the type's), and every sink gets it | `CommandSessionTests.CancelledWhileRunning_ShowsTheCommandName` | [x] |
| 2 | a handler that returns its own `Error.Cancelled("Charge was declined.")`, the caller's token not cancelled | the line runs | the message stays as the handler wrote it | `CommandSessionTests.HandlersOwnCancelled_KeepsItsMessage` | [x] |
| 3 | the console host with a fake interrupt source, a line running and waiting on its token | an interrupt | the line's token is cancelled, the sinks show "Note was cancelled.", the prompt is written again and the next line runs | `ConsoleHostTests.InterruptWhileRunning_CancelsTheLineAndReturnsToThePrompt` | [x] |
| 4 | the console host idle at its prompt | an interrupt, then another 1 s later (fake clock) | the first writes a new line, "Press Ctrl+C again to exit." and the prompt; the second closes the session (the sinks get the exit outcome) and `RunAsync` returns; `RunOrProcessAsync` returns 0 | `ConsoleHostTests.TwoInterruptsWithin2s_AtAnIdlePrompt_Exit`, `ProcessRunTests.TwoInterrupts_AtThePrompt_Return0` | [x] |
| 5 | the console host idle at its prompt | an interrupt, 2 s pass, another interrupt; or an interrupt, a line, another interrupt | no exit: the message and prompt are written again each time, and a press within 2 s after that one exits | `ConsoleHostTests.SinglePressThen2s_DoesNotExit`, `ConsoleHostTests.LineBetweenPresses_DoesNotExit` | [x] |
| 6 | a line already cancelled by an interrupt whose handler ignores its token | more interrupts while it still runs | nothing more happens: no idle message, no exit; once it ends its outcome is shown and the prompt returns | `ConsoleHostTests.InterruptsWhileACancelledLineRuns_AreIgnored` | [x] |
| 7 | a typed line waiting for its turn behind a line from the attach pipe (`RunElsewhereAsync`) | an interrupt | the typed line does not run and reaches no sink; the prompt is written again | `ConsoleHostTests.InterruptWhileATypedLineWaits_DropsIt` | [x] |
| 8 | `-p "Note(a)" -p "Note(b)" --continue` with a fake interrupt source, `Note(a)` waiting on its token | an interrupt | `Note(a)`'s outcome is "Note was cancelled.", `Note(b)` does not run, the session is closed, exit 130; an interrupt between lines also gives 130 with no further line | `ProcessRunTests.Interrupt_StopsTheRunWith130`, `ProcessRunTests.InterruptBetweenLines_Exits130` | [x] |
| 9 | a generic host's `-p` run (`host.RunOrProcessAsync(args)`) | an interrupt while its line runs | exit 130, also as `Environment.ExitCode` | `HostProcessTests.Interrupt_Exits130` (Asp.Tests) | [x] |
| 10 | an `-r "Note(a)"` client, and an `-r` prompt client, waiting for a reply | the client's token is cancelled (Ctrl+C) | the client exits 130 with nothing more on stdout; the running app still runs the line and its outputs get the outcome | `AttachClientTests.Cancelled_Exits130AndTheLineRunsOn`, `AttachPromptTests.Cancelled_Exits130` | [x] |
| 11 | the built test app `Commandeer.Cmd.TestApp` (Linux) | a real SIGINT to `-p "Sleep(30000)"`; two SIGINTs 0.5 s apart to its idle prompt | exit 130 with "Sleep was cancelled." in the JSON; exit 0 with "Press Ctrl+C again to exit." on stdout | `InterruptProcessTests.Sigint_PRun_Exits130`, `InterruptProcessTests.TwoSigints_Prompt_Exit0` (`[Platform("Linux")]`) | [x] |
| 12 | Windows Terminal, `Commandeer.Cmd.TestApp` at its prompt | `Sleep(30000)` then Ctrl+C; then Ctrl+C twice at the idle prompt; then `-p "Sleep(30000)"` and Ctrl+C | "Sleep was cancelled." and the prompt; the message then exit 0; exit 130 | by hand (owner, morning) | [ ] |

## Approach

1. `Commandeer.Console/Core/CommandSession.cs` (`RunAsync`): when the caller's token is cancelled and the result is a
   `Cancelled` failure, re-word it to "<command name> was cancelled." with the name `ConsoleCommands` knows. Tests in
   `CommandSessionTests.cs` (examples 1, 2).
2. New `Commandeer.Console/Core/IInterruptSource.cs` and `ConsoleInterruptSource.cs` (default, `PosixSignalRegistration`
   for SIGINT, `context.Cancel = true`). `CommandeerApp` gets internal `Interrupts` (default the console source, set by
   tests like `Input`) and an internal `TimeProvider` (default `TimeProvider.System`).
3. `Commandeer.Console/Core/ConsoleHost.cs`: takes the source and the clock; one `CancellationTokenSource` per typed
   line, cancelled by an interrupt while it waits or runs; at the idle prompt the two-press rule; `OperationCanceledException`
   from a typed line that never started is caught (example 7). `input.ReadLine()` moves to a background read the loop
   awaits together with the exit request, so a second press can end the loop while `ReadLine` blocks. Watch for
   Windows' `ReadLine` returning null after a cancelled Ctrl+C: right after an interrupt it is not the end of input.
   Tests in `ConsoleHostTests.cs` with a fake source, a fake `TimeProvider` and a blocking reader (examples 3–7).
4. `Commandeer.Cmd/ExitCodes.cs`: `Interrupted = 130`. `Commandeer.Cmd/ProcessRunner.cs`: on the caller's cancellation
   (a cancelled outcome or `OperationCanceledException` before a line) stop, even with `--continue`, close the session
   with `CancellationToken.None` and return 130. `Commandeer.Cmd/CommandeerAppExtensions.cs`: link the app's interrupt
   source to a token for the run. Tests in `ProcessRunTests.cs` (example 8).
5. `Commandeer.Asp/CommandeerHostExtensions.cs`: the `-p` branch passes a token from the same source (internal overload
   takes the source for tests). Test in `Commandeer.Asp.Tests` (example 9).
6. `Commandeer.Cmd/CommandeerAttach.cs` (`TryRunClientAsync` links the console source to a token) and the internal
   `RunClientAsync` turn the caller's cancellation into 130 for `AttachClient` and `AttachPrompt`. Tests in
   `AttachClientTests.cs`, `AttachPromptTests.cs` (example 10).
7. New project `Commandeer.Cmd.TestApp` (console, net8.0, references Cmd; commands `Sleep(ms)` honouring its token and
   `Count()`; `return await app.RunOrProcessAsync(...)`), added to `Commandeer.sln` and `Commandeer.Ci.slnf`, like
   `Commandeer.Asp.TestHost`. `Commandeer.Cmd.Tests/InterruptProcessTests.cs` starts it and sends `kill -INT`
   (example 11). Run `nightctl gate -Linux`.
8. Nothing is deleted.

## Docs

- `docs/user-guide/output-and-prompt.md`: Ctrl+C at the prompt (running line, idle two presses) in the table of what
  leaves.
- `docs/user-guide/runs-and-scripts.md`: exit code 130 in the table; Ctrl+C stops the run even with `--continue`.
- `docs/user-guide/attach.md`: 130 for `-r` (lines and prompt), the line runs on in the app (line ~292, ~397).
- `docs/user-guide/hosting.md`: a generic host's `-p` run exits 130 on Ctrl+C.
- `docs/user-guide/results-and-errors.md` / `embedding.md`: the session's cancelled message names the command.
- `docs/user-guide/requests-and-handlers.md`: honouring the token is what makes Ctrl+C work.
- `Commandeer.Console/README.md` status; design doc A2 status; `ExitCodes` summary lists 130.

## Manual check

- Smoke script (plan section 8) through `-p --script --continue`: unchanged output, exit 2.
- Booking sample at its prompt: Ctrl+C once (message, prompt), Ctrl+C twice within 2 s (exits, `$LASTEXITCODE` 0).
- Example 12 on Windows (real Ctrl+C), which a night run cannot press.

## Notes

- Decided overnight: the re-wording of a cancelled outcome to the command's name happens in the session
  (`CommandSession`), so every host that runs lines through it shows "Note was cancelled." (prompt, `-p`, `-r`'s
  remote lines, embedded), because the plan row asks the console host to show D37's "BookRoom was cancelled." and the
  outcomes reach the outputs from the session, not the host. Only the caller's own cancellation is re-worded; a
  handler's own `Cancelled` failure keeps its message.
- Decided overnight: presses while an already cancelled line still runs are ignored (no idle message, no exit),
  because D37 wants "Ctrl+C that never loses the app by accident"; a handler that ignores its token is ended by
  closing the window.
- Decided overnight: the 2 s window starts at the first idle press and is reset by a typed line, because D37 counts
  the two presses "at an idle prompt".
- Decided overnight: a `-p` run stops at Ctrl+C even with `--continue`, closes the session and exits 130, because
  D37 says a `-p` run "cancelled by Ctrl+C exits 130".
- Decided overnight: a generic host's `-p` run (Commandeer.Asp) exits 130 too, because it uses the same runner and
  the plan row says "A `-p` run cancelled by Ctrl+C exits 130" without naming the host.
- Decided overnight: the `-r` prompt client exits 130 on Ctrl+C as the `-r` line client does, with no two-press
  rule, because D37 gives the two-press rule to the console host and "exits 130" to "an `-r` client".
- Decided overnight: the real-signal tests use a new test app project `Commandeer.Cmd.TestApp`, because framework
  tests do not reference `samples/` and `Commandeer.Asp.TestHost` has no prompt; it follows that project's pattern.
- Open manual check (overnight): example 12, Windows' real Ctrl+C in Windows Terminal (D37).
- Decided overnight: the C3 test `ExceptionBehaviorTests.Session_line_cancelled_while_running_is_a_cancelled_outcome`
  now expects "Slow was cancelled." instead of "SlowCommand was cancelled.", because this slice moves the wording of
  a session's cancelled outcome to the command's name (the first note above, plan row "Left by C3"); the dispatcher's
  own tests keep the request type's name.
- Decided overnight: `Commandeer.Console` gives `InternalsVisibleTo` to `Commandeer.Cmd.Tests` and
  `Commandeer.Asp.Tests`, because their tests set the internal seam (`IInterruptSource`, `CommandeerApp.Interrupts`)
  that Approach steps 4 and 5 ask them to fake.
- Decided overnight: `ConsoleInterruptSource` registers SIGINT only while a host listens (a handler on `Interrupted`)
  and cancels the termination only then, so an app's startup, an embedded session or a WinForms app still end on
  Ctrl+C as before (Out of scope: embedded hosts unchanged).
- Decided overnight: when both idle presses reach the host before it has written the message (two very quick
  presses), it leaves without writing the message; the user still pressed twice within 2 s (D37).
- Decided overnight: the host writes a new line before leaving on the second press, so the shell's prompt starts on
  a line of its own; that new line goes to `ConsoleHostOptions.Output`, as the message does.
- Decided overnight: a `-p` run that a press reached stops with 130 even when its line ended without honouring the
  token (a success), because the run was still stopped by Ctrl+C (D37: "A `-p` run cancelled by Ctrl+C exits 130").
- Decided overnight: on Windows a console `ReadLine` that returns null within 100 ms of a Ctrl+C is not the end of
  input; the prompt reads again (Approach step 3's warning). This path only runs on the real Windows console.
- Open manual check (overnight): the booking sample at its prompt in Windows Terminal: Ctrl+C once (message, prompt),
  twice within 2 s (exits, `$LASTEXITCODE` 0).
- Open manual check (overnight): `-r` prompt on Windows: Ctrl+C while it waits for your next line should exit 130. If
  the console read returns null before the signal handler runs, it exits 0 as at the end of input; worth a look.
- Closed overnight (2026-12-16): build with 0 warnings, every test green on Windows and in WSL's Ubuntu, the smoke
  script unchanged (exit 2). Example 12 and the open manual checks above stay with the owner. The reviewers found
  nothing that must be fixed and confirmed that no test was bent to pass; their notes below went to F29.
- Review note: `ConsoleHost.WaitForLineAsync`: a Ctrl+C that arrives after `ReadLine` returns but before `_line` is
  set is counted as an idle press, and the drain of `_idlePresses` under the lock throws it away, so the typed line
  runs uncancelled and no message appears. The window is tiny and the outcome harmless; a fix cancels the new line
  when the drained queue held a press.
- Review note: `ConsoleHost.WaitForLineAsync`: each read that wins `Task.WhenAny` leaves its `WaitToReadAsync()`
  waiter on the unbounded channel; they pile up, about one per typed line, until the next idle press completes them.
  A shared waiter, or one cancelled per read, avoids the leak.
- Review note: `ProcessRunner`: an `IDispatcher` without the exception behaviour that lets the caller's
  `OperationCanceledException` through ends the run with 130, but the cancelled line reaches no sink, so a `-p` JSON
  consumer sees no line for it. Real apps use the C3 dispatcher, which returns `Error.Cancelled`; the code comment
  "cancelled before it started" is not quite accurate for this path.
- Review note: `HostProcessTests.Interrupt_Exits130` tests example 9 only with a handler that ignores its token; no
  Asp test checks that a token-honouring line reads "Hold was cancelled." there. The shared `ProcessRunner` and
  `ProcessRunTests` cover that path.
- Review note: example 4's "`RunOrProcessAsync` returns 0" is covered by `ProcessRunTests.TwoInterrupts_AtThePrompt_Return0`
  (and the Linux `TwoSigints_Prompt_Exit0`); row 4 now names it.
- Review note: the Windows path that treats a null console read within 100 ms of Ctrl+C as not the end of input is a
  timing heuristic with no automated coverage (the `ReferenceEquals(input, System.Console.In)` gate); it stays on the
  owner's Windows manual check with the `-r` prompt's possible exit 0.
- Review note: after the first press later presses are held back, so a `-p` run, `-r` client or prompt line whose
  handler or pipe ignores the token cannot be ended with Ctrl+C (decided, see Out of scope and the notes above); the
  user guide could say so.
- Review note (nit): attach.md's "Exit codes ... 0, 1, 2, 70. And:" line does not mention 130, which appears only in
  the Ctrl+C bullet; that table is for stderr messages and 130 writes none. Adding "130 (Ctrl+C, above)" would make
  the list complete.
- Review note (nit): `Commandeer.Cmd.Tests/FakeInterrupts.cs`: `Interrupted` and `Dispose()` have no `///` docs
  (`<inheritdoc />` would do).
- Review note (nit): `CommandeerApp.Interrupts` defaults to a `ConsoleInterruptSource` nothing disposes, and
  `CommandeerHostExtensions.RunOrProcessAsync` creates one per call without disposing it; harmless, since the source
  unregisters SIGINT once its last handler is removed, but a `using` in the Asp overload would be tidier.
