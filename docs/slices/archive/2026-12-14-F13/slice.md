# F13 Prompt review leftovers

Status: done
Plan row: | F13 Prompt review leftovers | Minor findings from the R3 review (2026-12-14), in Cmd's client. An exit line typed after the app closed an idle connection goes through the reconnect like any other line: with the app gone it prints "The running app closed the connection." and exits 70 although the user only asked to leave, and with the app there it opens a new connection just to send `Exit()`; end at once with 0 when the line is an exit and the connection closed while idle. `ParentConsole` now attaches to the parent console when only stdin is missing, so `-r "line"` and `-r --script` in a WinExe app with stdout and stderr redirected call `AttachConsole` and open an unused `CONIN$` reader (never disposed) where R2 attached nothing; attach for input only for the prompt (`ClientArguments.IsPrompt`). `Link.ClosedWhileIdle` sees an idle close only once the pending read completed with null; a close still in flight is caught by the failed write, which pipes and Unix sockets give at once, but say so in a comment. `ClientArguments` checks the bare `-r` and `--continue` misuses after the loop, so `-r -r A() --output xml` names `--output` before the bare `-r`. `attach.md`: a WinExe client started from cmd.exe (which does not wait for a GUI app) and cmd would both read `CONIN$`; say so. `AttachClientTests.Client_name_defaults_to_the_entry_assembly` failed once (70, no reply) when the whole solution's tests ran in parallel and passed on reruns: find the cause (default name `testhost`, the 200 ms probe or the 5 s connect under load). Nits: the private `Link` class in `AttachPrompt.cs` has `//` comments instead of `///` docs; doc-comment lines far past ~120 columns in `AttachPrompt.cs`, `ClientArguments.cs` and `CommandeerAttach.TryRunClientAsync` need rewrapping. | S | R3 | tests: an exit line after an idle close with the app gone exits 0 without a message; `-r "line"` in a WinExe with redirected output reads no console input; the misuse order is left to right; the flaky test explained and fixed; each nit fixed or dropped with a reason. |

## Goal

A user at the `-r` prompt who types `Exit()` always leaves with 0, even after the app closed the idle connection;
a WinExe app's `-r "line"` with its output redirected touches no console, as before R3; misuse of the client's
switches is reported left to right; and the flaky default-name client test is explained and fixed.

## Out of scope

* The `=` switch forms (`--timeout=5`), undocumented `-p` and `Exit()` behaviour, order tests of A3 and A9: F16.
* Running the WinExe prompt from PowerShell and cmd.exe by hand, and the two-process prompt tests: F17 (the WinExe
  `CONIN$` check stays by hand, D34).
* `MaxLineLength`, per-line `Require`, embedded `LineTimeout`: F14.
* Booking sample items (`Search` JSON periods, `#` lines at the prompt, `SetCurrentDirectory`): F15.
* Cancelling the running handler when the client gives up: later (attach.md "Not yet").
* `-r` against an app under another account: R11.

## Segment and rules

Segment: Cmd (`Commandeer.Cmd`: `Attach/AttachPrompt.cs`, `Attach/ParentConsole.cs`, `ClientArguments.cs`,
`CommandeerAttach.cs`) and its tests; `docs/user-guide/attach.md`.

Rules:

* Exit codes are A3's (0, 1, 2, 70, 64, `ExitCodes`); the prompt ends with 0 on `Exit()` or end of input (D31).
* Misused switches give 64 before anything is connected; the first misuse **left to right** is the one reported (D27).
* The framework never writes to the console itself: `ParentConsole` only chooses the reader and writers the client
  is given; nothing new is written.
* No new public type or member: `ParentConsole`'s decision and any `CommandeerAttach` overload stay `internal`.
* Framework tests do not reference `samples/`. OS-specific tests use `[Platform("Win")]` / `[Platform("Linux")]` (D33).
* Never change a test only to make it pass: the flaky test's fix follows from its cause, which is written under Notes.
* New and changed members get `///` docs (private ones included, as the nit asks for `Link`); doc lines wrap at
  about 120 columns.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a stub that answers `Note(a)`, closes the idle connection and stops listening (the app is gone) | the prompt gets `Note(a)`, then, after the close, `Exit()` | exit 0, stderr empty, stdout holds the one reply; the input after `Exit()` is not read | `AttachPromptTests.Exit_after_idle_close_with_the_app_gone_gives_0` | [x] |
| 2 | the same, with `exit` (lower case) as the line | as 1 | as 1: every spelling `AttachClient.IsExit` knows | `AttachPromptTests.Exit_after_idle_close_with_the_app_gone_gives_0` (test case) | [x] |
| 3 | a stub that answers `Note(a)`, closes the idle connection and keeps listening (the app is there) | the prompt gets `Note(a)`, then, after the close, `Exit()` | exit 0, stderr empty, and no new connection is opened: the listener accepts nothing more within 500 ms after the client returned | `AttachPromptTests.Exit_after_idle_close_opens_no_connection` | [x] |
| 4 | – | `ParentConsole`'s decision for `-r "line"` / `-r --script` (not the prompt), no console window, stdin missing, stdout and stderr set | nothing is attached and no input is opened (R2's behaviour) | `ParentConsoleTests.Lines_with_output_redirected_attach_nothing` | [x] |
| 5 | – | the decision for the prompt, no console window, stdin missing, stdout and stderr set | attach, open the console input only (R3's `CONIN$`), keep stdout and stderr | `ParentConsoleTests.Prompt_without_stdin_reads_the_parent_console` | [x] |
| 6 | – | the decision for lines and for the prompt, no console window, stdout or stderr missing | attach and open the console output for the missing writer(s); input opened only for the prompt with stdin missing | `ParentConsoleTests.Missing_output_attaches` (test cases) | [x] |
| 7 | – | the decision with a console window, or with every handle set | nothing attached, for lines and the prompt | `ParentConsoleTests.Console_or_all_handles_attach_nothing` (test cases) | [x] |
| 8 | – | `-r -r A() --output xml` | 64, one stderr line: the bare `-r` message ("-r needs a line or a script: …"), not `--output` | `AttachClientTests.Misuse_is_reported_left_to_right` (test cases) | [x] |
| 9 | – | `-r A() -r --output xml` | 64, the bare `-r` message | same test, case | [x] |
| 10 | – | `-r --continue --output xml` | 64, the `--continue` message ("--continue works only with lines or a script: …") | same test, case | [x] |
| 11 | – | `--output xml -r -r A()` | 64, the `--output` message (the earlier misuse still wins) | same test, case | [x] |
| 12 | the whole solution's tests run in parallel (`dotnet test` on `Commandeer.sln`) | `AttachClientTests.Client_name_defaults_to_the_entry_assembly` | the cause of the one 70 is found and written under Notes; the fix removes it (in the code under test when the cause is there, in the test's setup when the test shares a machine-wide name); the test passes in repeated full-solution runs (at least three) | the existing test, plus a new test when the cause is a client behaviour | [x] |
| 13 | `AttachPrompt.cs` | reading `Link.ClosedWhileIdle` | a comment says an idle close still in flight is caught by the failed write, which pipes and Unix sockets give at once | by hand (comment) | [x] |
| 14 | the nits | reading `AttachPrompt.cs`, `ClientArguments.cs`, `CommandeerAttach.TryRunClientAsync` | `Link` and its members have `///` docs; doc-comment lines wrapped at about 120 columns | by hand (build stays warning-free) | [x] |
| 15 | `docs/user-guide/attach.md` | reading the WinExe prompt paragraph | it says that cmd.exe does not wait for a GUI app, so the client and cmd would both read the console: use `start /wait` from cmd (or PowerShell with `\| Out-Host`) | by hand (doc) | [x] |

## Approach

1. `Commandeer.Cmd/Attach/AttachPrompt.cs`: before the reconnect, when `link.ClosedWhileIdle` and the line is an
   exit, return 0 at once (no write, no reconnect, no message). Add the comment of row 13 on `ClosedWhileIdle`. Turn the
   `Link` class's and `ReconnectAsync`'s `//` comments into `///` docs; rewrap the class summary.
2. `Commandeer.Cmd/Attach/ParentConsole.cs`: split the choice from the Win32 calls: an internal pure method (for
   example `Plan(bool forPrompt, bool hasConsoleWindow, bool inputMissing, bool outputMissing, bool errorMissing)`
   returning what to attach and open) that `WindowsStreams` follows; `Streams(bool forPrompt)` opens `CONIN$` only
   for the prompt, and lines with only stdin missing attach nothing. Update the class docs.
3. `Commandeer.Cmd/CommandeerAttach.cs`: `TryRunClientAsync` parses the arguments once, gets the streams with
   `ParentConsole.Streams(arguments.IsPrompt)` (a misuse needs no input: `forPrompt: false`), and runs the client
   with the parsed arguments (an internal overload of `RunClientAsync` taking `ClientArguments`; the `args` overload
   the tests use parses and calls it). Rewrap the `<returns>` of `TryRunClientAsync`.
4. `Commandeer.Cmd/ClientArguments.cs`: report the bare `-r` misuse where it becomes certain in the loop (a second
   `-r` after a bare one, a line or script after a bare `-r`, a bare `-r` after a line or script) and the `--continue`
   misuse where both a bare `-r` and `--continue` have been read; the end-of-loop checks go. Update and rewrap the
   class and member docs.
5. The flaky test (row 12): reproduce under a parallel full-solution run (or with `AttachEndpoint`'s listing under
   load), read which message came with the 70 (busy, closed, or no instance), and fix the cause. Leads: the default
   name is `testhost`, shared machine-wide by every test host process that enables attach without a name; the
   200 ms `AdmitsUser` probe takes a pipe instance; the 5 s connect under load.
6. Tests: `AttachPromptTests` (rows 1 to 3, with `AttachStub.ServeThenCloseIdleAsync` and a check that the kept
   listener accepts nothing more), new `ParentConsoleTests` in `Commandeer.Cmd.Tests` (rows 4 to 7, the pure method,
   all OSes), `AttachClientTests` (rows 8 to 11).
7. `docs/user-guide/attach.md`: row 15; the prompt's "When the running app closes the connection" bullet says that
   an exit line after an idle close ends the prompt with 0 at once.

Nothing is deleted except the end-of-loop misuse checks in `ClientArguments.Parse` and R3's unconditional `CONIN$`
open.

## Docs

* `docs/user-guide/attach.md`: rows 1 to 3 (exit after an idle close gives 0, no reconnect) and row 15 (cmd.exe).
* `docs/commandeer-framework-design.md`: the status row of the app segment (R3's text "a WinExe client reads its
  lines from the parent console") gains "only for the prompt"; D27's left-to-right example stays true. slice-close.
* `Commandeer.Console/README.md`: status line if the README lists closed slices (slice-close).

## Manual check

* Smoke script (plan section 8) unchanged: `SmokeScriptTests` covers it in the gate.
* Open by hand (D34, F17's list): the WinExe prompt reading `CONIN$` from PowerShell with `| Out-Host`, and
  `WeatherDesktop.exe -r "Help()" > out.txt 2> err.txt` (redirected output) writing the reply to the file and opening
  no console input.

## Notes

* Decided overnight: an exit line after an idle close ends the prompt with 0 and no message, with or without the app
  there, and opens no new connection, because the plan row says so ("end at once with 0 when the line is an exit and
  the connection closed while idle") and D31 makes `Exit()` end this client only.
* Decided overnight: `ParentConsole` attaches for input only for the prompt (`ClientArguments.IsPrompt`); for lines
  it attaches only when stdout or stderr is missing, as in R2, because the plan row says "attach for input only for
  the prompt".
* Decided overnight: a misuse is reported at the argument where it becomes certain, so `-r -r A() --output xml` and
  `-r A() -r --output xml` name the bare `-r`, and `-r --continue --output xml` names `--continue` (a bare `-r`
  with `--continue` is a misuse whatever follows), because D27 says the client reads its switches left to right and
  reports the first misuse, and the plan row asks for the left-to-right order.
* Decided overnight: the cmd.exe advice in attach.md is `start /wait`, because cmd.exe does not wait for a GUI app
  (plan row) and `start /wait` is cmd's own way to wait for one; PowerShell keeps `| Out-Host`.
* Examples approved overnight: they follow the plan row, D27, D31, D34 and the slice rules.
* Row 12, cause: the default name is the test host's (`testhost`), and a pipe name is seen machine-wide on Windows,
  so every test host on the machine with attach on and no name listens as `commandeer.testhost.<pid>`. In this
  solution only this test does that, but the night run starts test runs that overlap (the R3 night logged gates 10
  to 20 s apart, 16:50:59 / 16:51:19 and 16:54:01 / 16:54:11, around the red gate of 16:53:07), so two
  `Commandeer.Cmd.Tests` hosts can each have a `testhost` instance while one of them runs this test without `--pid`.
  Reproduced: two processes running the test in loops at the same time failed 1 run in 60, and a foreign
  `commandeer.testhost.<pid>` pipe that comes and goes failed it in 17 of 25 runs. Each failure gave 64 with
  "2 instances of testhost are running"; the 70 the R3 gate recorded was not seen again (three full runs of the
  solution, twelve filtered runs under full CPU load, and a check that listing `\\.\pipe\` under heavy pipe churn
  never skipped a pipe all passed), so it is most likely the same collision ending another way, such as the other
  test host closing its session in between. The client behaves as designed (several instances need `--pid`), so the
  fix is in the test: it passes `--pid` of this process, which keeps what it checks (server and client both take
  the entry assembly's name) and ignores another host's instance. With a foreign `testhost` pipe held and another
  coming and going, 20 runs of 20 passed; three full-solution runs passed. The test also checks stderr is empty now,
  so a failure names its message.
* Row 14: every nit fixed: `Link`, its members and `ReconnectAsync` have `///` docs, and the doc comments of
  `AttachPrompt.cs`, `ClientArguments.cs`, `CommandeerAttach.TryRunClientAsync` and `ParentConsole.cs` wrap at about
  120 columns (a few lines end at 121 or 122). Message strings in `ClientArguments.Parse` that are code, not docs,
  were left as they were, except the two misuse messages that moved into `BareMisuse` and `ContinueMisuse`.
* The `RunClientAsync` overload that takes `ClientArguments` is `private`, not `internal` as Approach 3 suggests:
  only `TryRunClientAsync` and the `args` overload call it, and the narrowest access that works is the rule.
* Smoke script: run piped into the booking sample with `-p --script` and `--continue`: exit 2 and the expected text,
  except the Search period, which follows today's date (the expected file uses the fixed clock of `SmokeScriptTests`,
  which passes in the gate).
* Open manual check (overnight): the WinExe prompt reading `CONIN$` from PowerShell with `| Out-Host`, and from
  cmd.exe with `start /wait` (attach.md now gives both).
* Open manual check (overnight): `WeatherDesktop.exe -r "Help()" > out.txt 2> err.txt` writes the reply to the file
  and opens no console input (no `AttachConsole`, no `CONIN$`); `ParentConsoleTests` covers the decision only.
* Review fix: an exit line now returns 0 also when the idle close is still in flight and only the write of the
  line fails (the exit check sits inside the closed-or-write-failed branch, before the reconnect), so the race
  around the app's `IdleTimeout` no longer gives 70 or a new connection. Rows 1 and 3 run with and without the
  200 ms wait for the close to reach the client, so both the closed-while-idle and the in-flight paths are tested.
* Reviewers' notes (night run), still true at close:
  * Nothing had to be fixed before closing; rows 8 to 11 and the extra orders `--continue -r -r`,
    `-r A() -r --script x` and `-r --script f -r` each report the misuse at the argument where it becomes certain.
    A bare `-r` alone with a later `--output xml` still reports `--output`, as before.
  * `AttachPromptTests`' `closeReachedClient: false` cases do not reliably reach the write-failure path: the stub
    disposes the connection before `closed.SetResult()`, so the client's pending read may already have completed.
    Both paths give 0, so nothing is masked; a deterministic in-flight test would need a hook in `Link`.
  * `Exit_after_idle_close_opens_no_connection`: the 500 ms accept window after the client returns could miss a
    reconnect only if the client had connected and gone before `AcceptAsync`; the exit code and the empty stderr
    would most likely catch such a regression anyway.
  * `ParentConsoleTests` cover only the pure `Choose`; the Win32 path (`WindowsStreams`) stays with the open manual
    check below.
  * Row 12: the fix passes `--pid` in the test, not in the client, because with several `testhost` instances the
    client is designed to give 64. The R3 gate's 70 was not seen again and is only most likely the same collision
    (lessons.md says so).
  * `TryRunClientAsync` now parses the arguments (and reads script files whole) before it picks the console
    streams, so a misuse message goes to the attached console's stderr when stderr is missing, and a misuse with
    only stdin missing attaches nothing. Correct as designed.
  * The string-building lines of `BareMisuse` and `ContinueMisuse` run to about 125 to 130 columns; they are code,
    not docs, so they stay.
  * Checked at close: when the exit line's write succeeds just before the app's idle close lands, the reply read
    gives null and the `reply is null && exit` path returns 0, not 70.
* Fixed at close: the `-r -r "A()" --output xml` paragraph in `attach.md` rewrapped at about 120 columns (both
  reviewers' line-length nits point at it), and the private `ClientArguments.Misused` got its `///` docs. The
  design doc's status row now says the WinExe client reads `CONIN$` only for the prompt.
* Open manual checks (overnight) above stay open: run them in the morning.
