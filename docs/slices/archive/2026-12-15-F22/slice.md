# F22 Timing-sensitive tests

Status: done
Plan row: | F22 Timing-sensitive tests | Three tests each failed once in a night gate under load and passed when run
alone (15–30 runs each, 2026-12-15), stopping the run at "red after slice-close" although the slice did not touch
them: `CommandSessionTests.WaitingLines_CancelOrClosed` (Commandeer.Console.Tests, Linux, during R4),
`HostAuthorizationTests.Help_lists_only_what_the_caller_passes` (Commandeer.Asp.Tests, Windows, an empty reply and a
`JsonReaderException`, during R9) and `AttachPromptTests.Exit_after_idle_close_with_the_app_gone_gives_0("Exit()",False)`
(Commandeer.Cmd.Tests, Windows, `TimeoutException` after 10 s, during W2). Find each race (an order the test assumes,
a fixed delay, a wait on output that may already have been written) and make the test wait on the event it needs; a
longer timeout alone is not a fix. Where the race is in the product rather than the test, fix it there and say so in
the slice. | S | – | each test passes 200 runs in a row under load on Windows and in WSL (for example with the rest of
its assembly running in parallel, or with `stress-ng` on Linux), and the slice's Notes name each race found and how it
was removed. |

## Goal

A night gate (or CI run) under load no longer goes red on these three tests unless the code they guard is really
broken: each waits on the event it needs instead of on a fixed delay or an assumed order, any race found in the
product itself is fixed there, and a future failure says why instead of a bare `JsonReaderException` or timeout.

## Out of scope

- Other tests with fixed delays or timing assumptions (for example `Exit_after_idle_close_opens_no_connection`'s
  500 ms accept window, noted in F13): only the three named in the plan row, plus a sibling test case of the same
  method (`Exit_after_idle_close_with_the_app_gone_gives_0("Exit()",True)` / `("exit",True)` share the
  `Task.Delay(200)`) when the same fix removes its race.
- The weather web tests' timing leftovers (noon read across midnight, `Cli.RunAsync`'s timeout path): F24.
- A remote `Help()` that awaits policies with no bound: F23. F22 only touches `Help()`'s policy evaluation if the
  race behind the empty reply is there, and then says so in Notes so F23 builds on it.
- A stress or repeat harness kept in the repo (a script, a `[Repeat]` attribute, a new tool such as `stress-ng`): the
  200-run check is done by hand during the slice and its result recorded in Notes.

## Segment and rules

- Segments: console (`Commandeer.Console`, `CommandSession`), cmd (`Commandeer.Cmd`, `AttachPrompt`, `AttachServer`,
  `AttachEndpoint`), asp (`Commandeer.Asp`, `AttachHostedService`, `AttachAuthorizationExtensions`) and their tests.
- A longer timeout alone is not a fix; a test is never changed only to make it pass, never deleted, never `[Ignore]`d
  or `[Explicit]` (`.claude/autonomous.md`). A change to a test must make it wait on the event its assertion needs, or
  make its failure message say what happened.
- A race in the product is fixed in the product, with a test that shows the fixed behaviour where an interleaving can
  be forced deterministically; public behaviour changes go into `docs/user-guide` in the same change.
- Handlers return expected failures as a failed `Result` and let faults throw (D12); the framework never writes to
  the console itself.
- Framework tests do not reference `samples/`. Pipe names are machine-wide: tests that connect pass `--pid`
  (lessons). Run `nightctl gate -Linux` since `WaitingLines_CancelOrClosed` failed in WSL.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `WaitingLines_CancelOrClosed`'s interleaving: `Gate()` running, `Note(a)` waiting with a token cancelled while it waits, `Exit()` and `Note(b)` waiting, `CloseAsync` waiting | the gate opens | as today: `Note(a)` throws `OperationCanceledException` and reaches no sink, `Note(b)` throws `InvalidOperationException`, `CloseAsync` waited and ends quietly; the test asserts nothing that depends on when the thread pool removes the cancelled waiter | `CommandSessionTests.WaitingLines_CancelOrClosed` | [x] |
| 2 | R9's gate fix (`CommandSession.ExecuteAsync` re-checks both tokens once it holds the gate, lessons "A cancelled `SemaphoreSlim.WaitAsync`...") | the failure under R4 is compared with that race | Notes say whether R4's failure was that race (fixed by R9) or another one; any other race found is removed in the test or in `CommandSession` | `CommandSessionTests.WaitingLines_CancelOrClosed` (Notes) | [x] |
| 3 | `Help_lists_only_what_the_caller_passes`: a host with `Count` open and `City` behind a failing policy, started | the `-r` client sends `Help()` | the reply lists `Count`, `Help`, `Exit`; when the client gets no reply, the test fails with its exit code and stderr, not a `JsonReaderException` on empty output | `HostAuthorizationTests.Help_lists_only_what_the_caller_passes` | [x] |
| 4 | the race behind row 3's empty reply (for example the pipe not yet accepting when `StartAsync` returns, the client's connect or probe window, or the policy check blocking pool threads under load) | found and named | removed where it lives: the host's pipe accepts before `StartAsync` returns, or the test waits for that, or the product fix; a product fix gets a test that shows it where an interleaving can be forced | `HostAuthorizationTests.Help_lists_only_what_the_caller_passes`, plus a test named in Notes for a product fix | [x] |
| 5 | `Exit_after_idle_close_with_the_app_gone_gives_0("Exit()",False)`: the stub answers `Note(a)`, closes the idle connection and stops listening, and `Exit()` is typed while the close may still be in flight | the prompt reads `Exit()` | exit 0, stderr empty, one reply, the input after `Exit()` unread, within the test's patience in every interleaving (the close seen while idle, the write failing, or the write succeeding and the reply read ending empty) | `AttachPromptTests.Exit_after_idle_close_with_the_app_gone_gives_0` | [x] |
| 6 | the same test's `True` cases, which wait a fixed `Task.Delay(200)` for the close to reach the client's pending read | the close has reached the client | the test waits on that event (for example an internal signal of the prompt's link, or the client's pending read ending), not on a fixed delay, so the `True` cases test what they say | `AttachPromptTests.Exit_after_idle_close_with_the_app_gone_gives_0` (test cases) | [x] |
| 7 | if row 5's race is in `AttachPrompt` (for example an exit line written into a connection whose close is in flight, then waiting for a reply that never comes) | the prompt reads `Exit()` | the prompt ends with 0 at once in that interleaving too, as its docs (F13) promise; a test forces the interleaving where it can | test named in Notes (by hand if it cannot be forced) | [x] |
| 8 | each of the three tests, with a temporary `[Repeat(200)]` not kept in the change | run under load: the rest of its assembly in parallel, plus a CPU burner (Windows), and in WSL the same | 200 passes in a row on Windows and in WSL; Notes record the command, the load and the result (by hand) | by hand | [x] |

## Approach

1. Reproduce before fixing: run each test under load (row 8's setup) until it fails, capturing what it saw (the
   client's exit code and stderr for row 3, which `await` timed out for row 5). Record each in Notes.
2. `Commandeer.Console.Tests/CommandSessionTests.cs` (`WaitingLines_CancelOrClosed`) and, if a race is there,
   `Commandeer.Console/Core/CommandSession.cs` (`ExecuteAsync`, `CloseAsync`). Check first whether R9's token re-check
   already covers R4's failure.
3. `Commandeer.Asp.Tests/HostAuthorizationTests.cs` (`RemoteAsync`, `Reply`, the test): make an empty reply fail with
   code and stderr. Then the race: `Commandeer.Asp/AttachHostedService.cs` (`Listen` on `ApplicationStarted`),
   `Commandeer.Asp/AttachAuthorizationExtensions.cs` (the synchronous `AuthorizeAsync` in `Help()`),
   `Commandeer.Cmd/Attach/AttachServer.cs` (accept loop) and `AttachEndpoint.ConnectAsync` (5 s connect).
4. `Commandeer.Cmd.Tests/AttachPromptTests.cs` (`Exit_after_idle_close_with_the_app_gone_gives_0`, its `Client`
   helper whose `WaitAsync(Patience)` covers the whole test), `Commandeer.Cmd.Tests/AttachTestKit.cs`
   (`ServeThenCloseIdleAsync`) and, if the race is in the product, `Commandeer.Cmd/Attach/AttachPrompt.cs` (the exit
   path around `link.ClosedWhileIdle`, `WriteAsync` and `ReplyAsync`). An internal hook for the test, if needed, stays
   `internal` with `///` docs.
5. Row 8 by hand on Windows and in WSL; then `pwsh scripts/night/nightctl.ps1 gate -Linux`.
6. Deletes: the `Task.Delay(200)` in `Exit_after_idle_close_with_the_app_gone_gives_0` (row 6); nothing else planned.

## Docs

- `docs/lessons.md`: one short entry per race that can happen again (kept under ~3 KB; merge with the
  `SemaphoreSlim` entry if row 2 adds to it).
- `docs/user-guide` only if a product fix changes public behaviour (for example the prompt's exit path or when a
  host's pipe accepts); `Commandeer.Console/README.md` and the design doc only if a product fix changes what they
  describe.
- The implementation plan's checklist tick at the close (`slice-close`).

## Manual check

- Row 8: each test 200 runs in a row under load, Windows and WSL, command and result recorded in Notes.
- Smoke script (plan section 8): `SmokeScriptTests` runs it in `dotnet test`; output unchanged.

## Notes

- Example list approved overnight (night run, `.claude/autonomous.md`).
- Decided overnight: the 200-run check uses a temporary `[Repeat(200)]` and the assembly's other tests (plus a CPU
  burner process) as load, not `stress-ng`, because `stress-ng` is not installed in WSL here and the plan row names it
  only as an example; adding a tool is a new dependency the owner decides. The `[Repeat]` is removed before the
  close, because the plan row asks for the runs, not for a repeat kept in the suite.
- Starting point found while shaping: R9's slice (archive `2026-12-15-R9`, Notes "Gate fix") already traced a
  `WaitingLines_CancelOrClosed` failure in WSL to `SemaphoreSlim.WaitAsync(token)` handing the gate to a cancelled
  waiter, and fixed `CommandSession.ExecuteAsync`; row 2 checks whether R4's failure was the same one.
- Starting point for row 5: `Client(...)` puts `WaitAsync(Patience)` (10 s) on the whole client run, so the
  `TimeoutException` may come from any wait inside it, including the prompt's reply wait (`ReplyTimeout` 60 s) after
  an `Exit()` written into a connection whose close is in flight.
- Reproduced (Approach 1) with a temporary `[Repeat(200)]` on each test, a CPU burner (12 busy threads on 12 cores)
  and the test assemblies running beside each other, then six to twelve test processes at once: the prompt test
  failed in about half of the runs, `Help_lists_only_what_the_caller_passes` likewise, `WaitingLines_CancelOrClosed`
  never (Windows and WSL).
- Race found (rows 4, 5): the `-r` client's `AttachEndpoint.Find` on Windows lists `\\.\pipe\`, and that listing
  comes in pieces and can skip a pipe that exists while other pipes on the machine come and go (about 1,600 pipes
  here, most of them a browser's). The client then gives 70 "No ... accepts -r" without connecting: for
  `Help()` that was the empty reply behind the `JsonReaderException` (with `--pid`, "No ... with pid N accepts -r"),
  for the prompt test the client ending before the stub got `Note(a)`, so the test's 10 s wait for the stub's close
  timed out. A temporary probe showed `listed=0` (the listing, not a refusing probe) in every failure. Not in
  `AttachPrompt`, `AttachServer` or the policy check: row 7 found nothing to fix in the prompt's exit path (its three
  interleavings never failed once the client found the pipe).
- Product fix (rows 4, 7): `AttachEndpoint.PipeExists` looks a pipe up by name (`WaitNamedPipe`, 1 ms, takes no
  instance); `Exists(instance)` uses it (so the prompt's reconnect and the busy check no longer list either), and
  `--pid` goes through `AttachEndpoint.Chosen`, which looks the named pipe up when the listing missed it. Without
  `--pid` a listing is the only way to find instances: `Find` now joins two listings, each read with a 1 MiB buffer
  (one piece instead of many, and 14 times faster here), so a pipe is missed only when both skip it. Tests that force
  the interleaving: `AttachEndpointTests.Pid_is_found_by_name_when_the_listing_missed_it` (an empty listing stands for
  a missed pipe) and `Pipe_exists_while_its_only_instance_is_busy`. No public behaviour changed (the client finds what
  it always promised to), so no user-guide, README or design change.
- Row 3: `HostAuthorizationTests` keeps each client's exit code; `Reply` on empty output fails with "The client wrote
  no reply (exit code N); stderr: ..." and the Help test asserts `Help()`'s code with its stderr first.
- Row 5: `StubStepAsync` in `AttachPromptTests` waits for the stub's close or the prompt's end, whichever comes first,
  and says which, with the prompt's exit code, stdout and stderr, instead of a bare `TimeoutException`.
- Row 6: `AttachPrompt.ReadStarted` (internal `AsyncLocal` hook, F22) hands the test each read the prompt's link
  starts; the `True` cases wait for the read started after `Note(a)`'s reply to end with null (the close has reached
  the client) instead of `Task.Delay(200)`. The `AsyncLocal` keeps it to the test's own flow. The other `Task.Delay(200)`
  in the file belong to other tests (out of scope).
- Rows 1, 2: R4's failure output was not kept (the night log has only the gate summary, `linux=red`), so it cannot be
  compared line by line; R4 ran before R9's gate fix and failed in WSL on this test, which is the race R9 traced
  (`SemaphoreSlim.WaitAsync` handing the gate to a cancelled waiter), so R4's failure was most likely that race, fixed
  by R9. Checked `CommandSession.ExecuteAsync` and `CloseAsync` again: the waiters are FIFO, the running line holds the
  gate until `SetResult`, and every assertion holds in both orders of the cancelled waiter's removal and the
  `Release()`; no other race found, so neither the test nor `CommandSession` changed. 0 failures in about 3,400 runs
  under load on both systems.
- Row 8 (by hand, `[Repeat(200)]` removed again): Windows, 12-thread CPU burner plus the three assemblies run twice
  at once (`dotnet test <project> --no-build`), all green; then four processes at once looping each test's class three
  times: 12 + 12 + 12 runs green, each 200 repeats per case. Before the fix the same loops failed in about half the
  runs. WSL (Ubuntu-26.04, 12 cores busy with `sh -c 'while :; do :; done'`, a copy of the tree in `~/f22`, each
  assembly twice at once): `WaitingLines_CancelOrClosed`, `Help_lists_only_what_the_caller_passes` and the three
  prompt cases passed 200 in a row in each run.
- Seen while loading WSL, not fixed (out of scope): with two copies of `Commandeer.Asp.Tests` at once,
  `TestHostProcessTests.App_account_reaches_an_app_under_another_account` failed ("Not all processes in process tree
  could be terminated"): both copies start a test host under the same app account and each takes the other's new
  socket as its own. The gate never runs two copies, so it does not affect it.
- Close (review notes): `PipeListing` sets `AttributesToSkip = 0`, so the buffered listing skips nothing, as
  `Directory.EnumerateFiles` did before; `ErrorSemaphoreTimeout` moved up beside `PipeFolder`; `Chosen`'s doc says a
  pipe found by name has not passed `Find`'s admission check. With `--pid`, another user's pipe that the listing
  filtered out is found again by name and the connect refuses it (`UnauthorizedAccessException`), which the client
  reports as before: 70 "No ... with pid N accepts -r". Not changed further.
- `PipeExists` treats only `ERROR_SEM_TIMEOUT` (121) as "exists, all instances busy"; any other error
  (`ERROR_FILE_NOT_FOUND`, `ERROR_BAD_PATHNAME`) counts as absent, which is fine for the attach pipe's own names.
- The `True` cases of the prompt test take the second `ReadStarted` call as the idle read: one read at connect, one
  after `Note(a)`'s reply. A probe or reconnect read added before `Note(a)` would move it; the test's comment says
  which read is meant.
- `HostAuthorizationTests.Reply` gives the clearer message for empty output only; non-JSON output still throws
  `JsonReaderException`, which is all row 3 asks for.
- `docs/lessons.md`: the Python entry, shortened during the slice, was restored; the D2 chart-screenshot entry was
  dropped to make room. The file is 3.6 KB, above the ~3 KB guide (it was 3.4 KB before F22).
- Rows 1, 2: R4's failure output is lost, so tying it to R9's race is an inference; no change was made for it, as
  the plan row's "a longer timeout alone is not a fix" asks.
