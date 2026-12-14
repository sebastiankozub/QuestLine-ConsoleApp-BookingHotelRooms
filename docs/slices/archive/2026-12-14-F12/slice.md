# F12 Client review leftovers

Status: done
Plan row: | F12 Client review leftovers | Minor findings from the R2 review (2026-12-14), in Cmd's runners. `ProcessItem.Lines` reads a script file lazily, after the arguments checked that it exists: a file deleted or unreadable in between throws `FileNotFoundException` or `IOException` out of `TryRunClientAsync` (and the same race in `-p`) instead of giving an exit code; read it up front or map the failure to 64 (or 70). `-r ""` is sent and the server refuses the empty line (2), as the user guide now says, but no test pins it. Also from the R2 review: a listed pipe still busy after the 5 s connect (`TimeoutException`) is reported as "No <app> accepts -r.", which is wrong for an instance that is running but busy: give it a message of its own. With `--continue`, a connection that closes after a failed line gives 70 in place of the first failure's code: keep the first code or say so in attach.md. The client has no reply timeout of its own (attach.md, "Not yet"): decide whether it gets one. Nits: `AttachEndpoint.Instances` builds the Windows prefix from `PipeName(appName, 0)[..^1]`, which depends on the pid's last digit: name the prefix; design D26 shows only the `return;` form of the first line: add the `int Main` form (`return Environment.ExitCode;`) that attach.md already shows. Decided before the M3 night run (design D34): the script file is read whole during the argument check, and a read failure gives "Cannot read script file <path>: <reason>." and 64; a busy instance gives "<app> (pid <pid>) is running but did not accept the connection within 5 s. Try again." and 70; with `--continue` a closed connection keeps the first failure's code; the client gets `--timeout <seconds>` per reply (the prompt too), default 60 s, `0` for none, expiry "The running app did not reply within <n> s." and 70, misuse (no value, not a whole number of 0 or more, without `-r`) 64; attach.md and runs-and-scripts.md say so and drop the reply timeout from "Not yet". | S | R2 | tests: a script file removed after the check gives a code and a message, for `-p` and `-r`; `-r ""` gives 2.; a busy instance gets its own message; each other item fixed or dropped with a reason; `--timeout` pinned: expiry gives the message and 70, the 60 s default applies, `0` waits, each misuse gives 64. |

## Goal

A script author or operator using `-p` and `-r` always gets an exit code and a message that names the problem: an
unreadable script is a 64 instead of a crash, a busy instance says it is busy, `--continue` keeps the first failure's
code when the app closes the connection, and `-r` stops waiting for a reply after `--timeout` seconds (60 by default).

## Out of scope

* Commandeer's switches written with `=` (`--timeout=5`, `--script=f.cmdr`): F16.
* Moving `ProcessItem` into its own file, and F16's other `-p` doc items: F16.
* Cancelling the running handler when the client gives up (the server's line keeps running; only the client stops
  waiting): later, with the handler-cancellation work named in attach.md "Not yet".
* `MaxLineLength` bounds, per-line `Require`, embedded `LineTimeout`, Linux socket folder: F14.
* The two-terminal prompt checks as `TwoProcessTests`: F17.
* `-r` against an app under another account: R11.

## Segment and rules

Segment: Cmd (`Commandeer.Cmd`: `ClientArguments`, `ProcessArguments`/`ProcessItem`, `Attach/AttachClient`,
`Attach/AttachPrompt`, `Attach/AttachConnection`, `Attach/AttachEndpoint`), plus one shared switch name in Console
(`Commandeer.Console/Core/CommandeerSwitches.cs`: `--timeout` joins the switches `RemoveFrom` drops with their value).

Rules:

* Misused switches give 64 before anything is built or connected; the first misuse left to right is the one reported
  in `ClientArguments` (D27); `ProcessArguments` keeps its documented order (`--timeout` without `-r` is checked next
  to `--pid` without `-r`).
* The framework never writes to the console itself: messages go to the writers the runners are given (stderr).
* Exit codes are A3's: 0, 1, 2, 70, 64 (`ExitCodes`).
* Framework tests do not reference `samples/`. OS-specific tests use `[Platform("Win")]` / `[Platform("Linux")]` (D33).
* Filter cancellation on the caller's token (lessons: "Read the layer below before adding a guard"): the reply timeout
  is a linked token of its own, and only its expiry gives the timeout message; the caller's cancellation still throws.
* Windows pipes: start reading before writing (lessons); the timeout wraps the pending read, it does not change the order.
* New and changed members get `///` docs; types stay `internal`/`sealed`.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a script file that exists | `ProcessArguments.Parse(["-p", "--script", f])`, then the file is deleted, then the item's lines are enumerated | the lines are there: the file was read whole during the check, nothing reads it later | `ProcessRunTests.Script_removed_after_the_check_still_runs` | [x] |
| 2 | a script file that exists | `ClientArguments.Parse(["-r", "--script", f])`, then the file is deleted | the item's lines are there (same as 1, for `-r`) | `AttachClientTests.Script_removed_after_the_check_still_sends` | [x] |
| 3 | a script file that exists but is held open with `FileShare.None` | `app -p --script f` | 64, stderr is one line starting `Cannot read script file <f>: `, nothing built (`OnStart` not run, no outcomes) | `ProcessRunTests.Unreadable_script_gives_64` | [x] |
| 4 | a running instance; a script file held open with `FileShare.None` | `-r --script f` | 64, stderr is one line starting `Cannot read script file <f>: `, nothing sent | `AttachClientTests.Unreadable_script_gives_64` | [x] |
| 5 | a running instance | `-r ""` | the empty line is sent, the reply is a `parseError` with code `Validation`, exit 2 | `AttachClientTests.Empty_line_gives_2` | [x] |
| 6 | Windows: a pipe by the app's name for this pid whose only server instance is already taken by another client | `-r "Note(hi)"` | 70, stderr `<app> (pid <pid>) is running but did not accept the connection within 5 s. Try again.`, not the "No running ..." message | `AttachClientTests.Busy_instance_has_its_own_message` (`[Platform("Win")]`) | [x] |
| 7 | a stub that answers the first line with a failure (`kind` `error`, code 1) and then closes the connection | `-r "Fail()" -r "Note(b)" --continue` | exit 1 (the first failure's code, not 70), the failing reply on stdout, `The running app closed the connection.` on stderr | `AttachClientTests.Continue_keeps_the_first_code_when_the_connection_closes` | [x] |
| 8 | a stub that reads the request and never replies | `-r "Note(hi)" --timeout 1` | 70 within a few seconds, stderr `The running app did not reply within 1 s.`, stdout empty, the connection closed (the stub sees end of stream) | `AttachClientTests.Reply_timeout_gives_70` | [x] |
| 9 | the same silent stub | the `-r` prompt with `--timeout 1`, input `Note(hi)` | 70, the same message, the prompt ends (input after it is not read) | `AttachPromptTests.Reply_timeout_ends_the_prompt_with_70` | [x] |
| 10 | – | `ClientArguments.Parse` with no `--timeout`, with `--timeout 5`, with `--timeout 0` | `ReplyTimeout` is 60 s, 5 s, and `Timeout.InfiniteTimeSpan` | `AttachClientTests.Reply_timeout_defaults_to_60_s` (test cases) | [x] |
| 11 | a stub that replies after 2 s | `-r "Note(hi)" --timeout 0` | 0, the reply on stdout: `0` waits | `AttachClientTests.Timeout_0_waits_for_a_late_reply` | [x] |
| 12 | – | `-r "A()" --timeout`, `--timeout abc`, `--timeout -1`, `--timeout 1.5`, `--timeout -r` (a switch, not a value); and the prompt `-r --timeout x` | 64, one stderr line naming `--timeout`, nothing sent | `AttachClientTests.Misused_switches_give_64` (new cases), `AttachPromptTests.Prompt_misuse_gives_64` (one case) | [x] |
| 13 | – | `app --timeout 5` and `app -p "Note(x)" --timeout 5` | 64, stderr starts `--timeout works only with -r: `, nothing built | `ProcessRunTests.Timeout_without_r_gives_64` | [x] |
| 14 | – | `CommandeerApp.CreateBuilder(["--timeout", "5", "--hotels", "h.json"])` | the app's configuration has `hotels` and no `timeout` key | by hand / existing `RemoveFrom` coverage (no new test unless a `CommandeerSwitches` test class exists; it does not today) | [x] |
| 15 | the Windows pipe listing | `AttachEndpoint.Instances` | uses a named prefix (`PipePrefix(appName)` = `commandeer.<app>.`) that `PipeName` also builds from; behaviour unchanged | existing `AttachClientTests`/`AttachEndpointTests` stay green (refactor) | [x] |

## Approach

1. `Commandeer.Console/Core/CommandeerSwitches.cs`: add `public const string Timeout = "--timeout";`, take it with
   its value in `RemoveFrom` (like `--pid`), update the docs.
2. `Commandeer.Cmd/ProcessArguments.cs`: `ProcessItem` keeps its `Line`/`ScriptPath` and gains the script's lines,
   read whole (blank and `#` lines filtered, D27) when the arguments are parsed; `Lines()` returns them and never
   touches the file. A shared helper (in `ProcessItem`, e.g. `static bool TryReadScript(string path, out ProcessItem
   item, out string misuse)`) reads the file and maps `IOException` (including `FileNotFoundException`,
   `DirectoryNotFoundException`) and `UnauthorizedAccessException` to `Cannot read script file <path>: <reason>.`.
   The existing `File.Exists` check and its "was not found" message stay first. `ProcessArguments.Parse`: read
   `--timeout` (and skip its value) like `--pid`; after the `--pid` check, `--timeout` without `-r` is misuse.
3. `Commandeer.Cmd/ClientArguments.cs`: use the same reader for `-r --script`; add `--timeout <seconds>`
   (`NumberStyles.None`, `int`, 0 or more; 0 = `Timeout.InfiniteTimeSpan`) and a `ReplyTimeout` property (default 60 s,
   a named constant); misuse messages per row 12. Update the class and `Parse` docs.
4. `Commandeer.Cmd/Attach/AttachClient.cs`:
   - `OpenAsync`: catch `TimeoutException` before the not-listening catch and give the busy message and 70 (a
     named constant or a format method, `BusyMessage(appName, pid)`).
   - `SendAsync`: a null reply after a failure with `--continue` writes `ClosedMessage` and returns the first
     failure's code (`code != Success ? code : 70`).
   - The reply wait: a linked `CancellationTokenSource` with `CancelAfter(ReplyTimeout)` around each
     `connection.SendAsync`; an `OperationCanceledException` when the caller's token is not cancelled gives
     `The running app did not reply within <n> s.` and 70 (`TimeoutMessage(seconds)`). Closing the connection is the
     existing `await using`.
5. `Commandeer.Cmd/Attach/AttachPrompt.cs`: the wait for each line's reply (`Link.ReplyAsync`) is bounded by
   `ReplyTimeout` the same way (`WaitAsync(timeout, token)` on the pending read, `TimeoutException` maps to the
   message and 70); the idle read between lines stays unbounded. The prompt then disposes the link and returns.
6. `Commandeer.Cmd/Attach/AttachEndpoint.cs`: add `internal static string PipePrefix(string appName)` returning
   `commandeer.<app>.`, build `PipeName` from it and use it in `Instances` in place of `PipeName(appName, 0)[..^1]`.
7. `Commandeer.Cmd/CommandeerAttach.cs`: update `TryRunClientAsync`'s returns doc (the reply timeout, busy instance,
   unreadable script).
8. Tests in `Commandeer.Cmd.Tests` (`AttachClientTests`, `AttachPromptTests`, `ProcessRunTests`); a stub that never
   replies or replies late goes into `AttachStub` in `AttachTestKit.cs` (for example `ServeSilentAsync` and a `delay`
   parameter). Row 6 builds its busy pipe from a `NamedPipeServerStream` with `maxNumberOfServerInstances: 1` already
   connected to a first client; it may take the 5 s connect.

Nothing is deleted except the "no reply timeout" item in attach.md "Not yet" and the `[..^1]` prefix.

## Docs

* `docs/user-guide/attach.md`: the `-r` switches list and examples gain `--timeout <seconds>` (default 60, 0 for
  none, per reply, the prompt too); the exit code table gains the busy message (70), the timeout message (70) and the
  unreadable script (64); `--continue` with a closed connection keeps the first failure's code (still writes the
  closed message); the 64 misuse list gains `--timeout`; "Not yet" drops the reply timeout item but keeps
  "cancelling the handler comes later".
* `docs/user-guide/runs-and-scripts.md`: the misuse list gains the unreadable script ("Cannot read script file …")
  and `--timeout` without `-r`; say a script is read whole before the first line runs.
* `docs/commandeer-framework-design.md`: D26 shows the `int Main` form `if (await
  CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;` next to the `return;` form.
* `Commandeer.Console/README.md`: status line for F12 if the README lists closed slices (slice-close).
* `docs/commandeer-mvp-samples.md` 1.6 already states the 60 s default (D34): check it reads true, no change expected.

## Manual check

* Smoke script (plan section 8) unchanged: `dotnet run --project samples/BookingApp/ConsoleBookingApp -- -p --script
  samples/BookingApp/scripts/smoke.cmdr --continue` gives the expected output and 2 (`SmokeScriptTests` covers it).
* By hand (two terminals, no window needed): start the booking console, then
  `ConsoleBookingApp -r "Search(...)" --timeout 0` gives the reply and 0; `ConsoleBookingApp -r "X()" --timeout abc`
  gives 64. Runnable unattended through the built exe; do it if time allows, else leave as an open check.

## Notes

* Decided overnight: the misuse message for `--timeout` with `-r` is `--timeout takes a whole number of seconds, 0
  for no limit: -r "Command(...)" --timeout <seconds>.`, and without `-r` it is `--timeout works only with -r: -r
  "Command(...)" --timeout <seconds>.`, because D34 fixes the code (64) but not the wording, and these follow the
  existing `--pid` messages word for word in form.
* Decided overnight: `<reason>` in "Cannot read script file <path>: <reason>." is the exception's message without its
  trailing full stop, so the line ends in one ".", because D34 gives the form and .NET messages already end in ".".
* Decided overnight: the existing "The script file '<f>' was not found." check stays first (existing tests pin it);
  the new message covers a file that exists but cannot be read (or vanishes between the check and the read), because
  D34 adds the read failure as misuse and does not remove the existing message.
* Decided overnight: the busy message keeps "5 s" fixed (the connect timeout is a fixed 5 s in `AttachConnection`),
  because D34 gives the text with "5 s".
* Decided overnight: the reply timeout bounds only the wait for a line's reply (after the line is written); the
  prompt's idle wait for input is not bounded, because D34 says "per reply".
* Decided overnight: when the reply timeout expires with `--continue`, the client still exits 70 (it does not keep
  an earlier failure's code), because D34 says "closes the connection and exits 70" without the `--continue`
  exception it gives for a closed connection.
* Examples approved overnight: they follow the plan row, D34 and the slice rules.
* Implemented overnight: rows 5 (`-r ""` gives 2) and 11 (`--timeout 0` waits) passed at once: they pin behaviour that already existed (the server refuses the empty line; no client timeout existed before). Every other row was red first for the expected reason.
* Implemented overnight: a `TimeoutException` from the connect counts as busy only while the instance's pipe is still listed (`AttachEndpoint.Exists`); a pipe gone by then keeps the "No running ..." message, because D34 says "a listed instance still busy".
* Implemented overnight: `ProcessItem` became a sealed class with `ForLine` and `TryReadScript` (private constructor) instead of the positional record, so no script item exists without its lines read; `Line` and `ScriptPath` stay.
* Row 14 checked by reading `RemoveFrom` (`--timeout` joins `--script`, `--output`, `--pid`, which always take their value); no `CommandeerSwitches` test class exists, as the row says, and a throwaway check was not run (the night guard refuses deleting a test file).
* Manual check run overnight with the built `ConsoleBookingApp.exe` (dev environment, booking console open in a second process): `-r "Help()" --timeout 0` gave the reply and 0, `-r "Help()" --timeout 5` gave 0, `-r "X()" --timeout abc` gave the `--timeout` misuse and 64, `--timeout 5` without `-r` gave `--timeout works only with -r: ...` and 64. Smoke script: `-p --script ../scripts/smoke.cmdr --continue` exits 2 and matches `smoke.expected.txt` except the date range of the `Search` line (the test fixes the clock; the live run uses today).
* Review fix overnight: a `--timeout` above 4294967 s (the timer limit, 0xFFFFFFFE ms, about 49.7 days) means no
  limit, like `0`, instead of throwing `ArgumentOutOfRangeException` from `CancelAfter` / `WaitAsync`, because D34
  counts any whole number of 0 or more as valid; pinned by `Reply_timeout_defaults_to_60_s` (4294967, 4294968,
  int.MaxValue), documented in attach.md and D34.
* Review note (overnight): a connect `TimeoutException` counts as busy only while `AttachEndpoint.Exists` still lists
  the pipe; the other branch (pipe gone by then, "No running ..." kept) has no test. A small seam test would pin it;
  no row asks for one, so it was not added.
* Review note (overnight): the per-line linked token in `AttachClient` also covers the write, so a write blocked on a
  full pipe ends as the timeout message too (intended). The fallback for a cancelled read that returns null instead of
  throwing is untested; it is reachable only on some pipe or socket paths.
* Review note (overnight): `--timeout` is now a reserved Commandeer switch, as D34 and row 13 say: an app run without
  `-r` that passes its own `--timeout <value>` pair exits 64, as `--pid` already did. runs-and-scripts.md now says
  these switch names are Commandeer's.
* Review note (overnight): the busy message is Windows only (a Linux socket with a full accept backlog has no connect
  timeout), consistent with D34's "5 s connect"; attach.md's exit-code row now says so.
* Review note (overnight): the "Cannot read script file" reason is the exception message with `TrimEnd('.')`, which
  would also strip an ellipsis; harmless for .NET IO messages.
* Review nits fixed at close: `AttachStub.ServeOnceAsync` documents its `delay`; the `ClientArguments.ReplyTimeout`
  doc no longer breaks early; the new 64 row of attach.md's exit-code table sits next to the other 64 rows; the long
  lines added to attach.md and runs-and-scripts.md are rewrapped. Left as they are: the long `///` lines in
  `ClientArguments`, `ProcessArguments.Parse` and `CommandeerAttach.TryRunClientAsync` (cosmetic).
