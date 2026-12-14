# R2 `-r` client

Status: done
Plan row: | R2 `-r` client | `app -r "line"` (repeatable), `app -r --script <file> [--continue]`: the arguments are checked before anything is built (`CommandeerApp.CreateBuilder`, or `CommandeerAttach.TryRunClientAsync(args)` in other apps), so the client connects, prints the JSON reply and exits with A3's codes without starting a second copy of the app. Finds the instance by app name, or `--pid` when several run; a clear error when none listens. Decided before the M3 night run (design D26, D27, D33): every host starts `Main` with `if (await CommandeerAttach.TryRunClientAsync(args)) return;` (sets `Environment.ExitCode`; `CreateBuilder` does not run the client); messages: none listening "No running <app> accepts -r. Start it with attach enabled, or use -p to run the line in a new process." (70), several "<n> instances of <app> are running (pids: …). Choose one with --pid." (64), `--pid` not listening "No <app> with pid <pid> accepts -r." (70); on Windows the client attaches to the parent console when the process has none (WinExe apps). Since A9, Cmd's `ProcessArguments` parses `--output json` (only with `-p`) and reports a misused `--output` as soon as it sees it, so `-p X() -r Y() --output xml` names `--output` rather than the `-p`/`-r` conflict (64 either way); R2 settles `--output` with `-r` and may reorder those messages. | M | R1, A3 | tests: the client never builds the app; `--pid` needed with two instances; no instance gives a clear error and exit code 70. |

## Goal

An app developer adds `if (await CommandeerAttach.TryRunClientAsync(args)) return;` first in `Main`, and a user
in a second terminal runs `app -r "line"` (repeated, or `-r --script file [--continue]`) against the running
instance: the JSON reply of each line is printed on stdout and the process exits with A3's codes, without the
app being built a second time.

## Out of scope

- `app -r` without a line (the interactive prompt `<app>[<pid>]> `, quiet reconnect after `IdleTimeout`): R3.
  Until then `-r` alone is misuse (64) with a message that names the line or `--script` forms.
- Caller identity, `Require(...)`, limits and timeouts on the pipe, the `token` field: R8 (R10 for tokens).
- The booking console's `Main` getting the `TryRunClientAsync` line, the smoke script and the two-process
  end-to-end test per OS: S6. The weather desktop app driven from a terminal: D4.
- Generic-host and ASP.NET apps (`CommandeerAttach.WithoutOwnArguments(args)`, `AddAttach()`): R4.
- `-r --watch`: R7. `dotnet commandeer connect`: R6.

## Segment and rules

Segment: app, in `Commandeer.Cmd` (design 2.2 row 3, D26). Console is not touched beyond what it already offers
(`CommandeerSwitches` is shared through `InternalsVisibleTo`).

- The client builds nothing: no `CommandeerApp`, no DI, no scan. `TryRunClientAsync` takes only `args` and an
  optional `Action<AttachOptions>`.
- The client never writes to the app's outputs; it writes the server's reply lines to stdout and its own
  messages to stderr (the framework writes only through writers it is given; the public entry point passes
  `System.Console.Out` / `Error`, tests pass their own).
- Exit codes are A3's (`ExitCodes`, D27): 0, 1, 2, 70 from each reply, 64 for misused switches, nothing
  connected when misused.
- Framework tests do not reference `samples/`.
- Only `Commandeer.Cmd` public surface grows: `CommandeerAttach` (static class) with `TryRunClientAsync`.
  Everything else is `internal`.

## Examples

Tests in `Commandeer.Cmd.Tests`, class `AttachClientTests` unless named otherwise. The server side is a test app
with attach enabled in the same process (as in `AttachTests`), each test with its own `AppName`; the client is
called through an internal overload that takes the writers and returns the exit code.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | no `-r` or `--running` in the arguments (none, `-p "X()"`, the app's own `--hotels h.json`) | `TryRunClientAsync(args)` | returns false, writes nothing, connects to nothing, leaves `Environment.ExitCode` alone | `Without_r_the_client_does_not_run` | [x] |
| 2 | a running test app with attach on, mapping `Echo`; the client given the same name (`o => o.AppName = ...`), or none, which means the entry assembly's name as `AttachOptions` defaults | `-r "Echo(hi)"` | returns true; stdout has exactly the server's JSON reply line; exit code 0; the app's own output saw the line | `Line_runs_in_the_running_instance`, `Client_name_defaults_to_the_entry_assembly` | [x] |
| 3 | the running app, a line with a failed result / an unknown command / a handler that throws | `-r "<line>"` | exit code 1 / 2 / 70, the reply printed as it came | `Exit_code_comes_from_the_reply` (cases) | [x] |
| 4 | the running app | `-r "Echo(a)" -r "Fail()" -r "Echo(b)"`; then the same with `--continue` | lines run in order on one connection; without `--continue` it stops after `Fail()` (two replies, code 1); with it all three run and the code is still 1 | `Repeated_r_stops_at_the_first_failure_unless_continue` | [x] |
| 5 | a script file with a blank line, a `# comment`, `Fail()`, `Exit()`, `Echo(after)` | `-r --script file --continue` | blank and `#` lines skipped; `Exit()` ends the run (no reply, no "closed the connection" message), `Echo(after)` is not sent; code 1 from `Fail()`. A script `Echo(a)`, `Exit()` alone gives 0 | `Script_runs_like_p_and_Exit_ends_it` | [x] |
| 6 | no instance of the app name listens (none ever started, or one started and closed) | `-r "Echo(hi)"` | stderr "No running <app> accepts -r. Start it with attach enabled, or use -p to run the line in a new process."; exit 70; nothing on stdout | `No_running_instance_gives_70` | [x] |
| 7 | two endpoints of the same app name are listening (two listeners opened through `AttachEndpoint.Listen` with two process ids) | `-r "Echo(hi)"`, then `-r "Echo(hi)" --pid <second>` | first: stderr "2 instances of <app> are running (pids: <a>, <b>). Choose one with --pid." and 64, nothing sent; second: the line reaches the instance with that pid; `--pid <a pid nothing listens on>` gives stderr "No <app> with pid <pid> accepts -r." and 70 | `Several_instances_need_pid`, `Pid_not_listening_gives_70` | [x] |
| 8 | the running app closes the connection while a line waits for its reply (a server stub that accepts, reads the request and closes) | `-r "Echo(hi)"` | stderr "The running app closed the connection."; exit 70 | `Closed_connection_gives_70` | [x] |
| 9 | arguments misused, no instance needed | `-r` alone; `-r --script missing.cmdr`; `-r --script` with no file; `-p "A()" -r "B()"`; `-r "A()" --output xml`; `-r "A()" --pid abc`; `--script f.cmdr` not after `-r`; `-r "A()" --pid` with no value | true, exit 64, one message on stderr naming the switch, nothing connected; `-r "A()" --output json` is accepted (replies are JSON anyway) | `Misused_switches_give_64` (cases) | [x] |
| 10 | no `-r`, but `--pid 42` (with or without `-p`) | `app.RunOrProcessAsync()` | exit 64 "--pid works only with -r: ..." before anything is built (D27); `ProcessArguments` no longer passes `--pid` over | `ProcessRunTests.Pid_without_r_gives_64` | [x] |
| 11 | a `Main` shaped as D26: the client line first, then `CreateBuilder` with a `RequiredArgument` the arguments lack | run it with `-r "Echo(hi)"` against a running instance | the client answers and `Main` returns before `CreateBuilder` is called (the builder step is never reached, no startup failure) | `Client_line_returns_before_the_app_is_built` | [x] |
| 12 | Linux: a socket file `<app>.<pid>.sock` left by a process that is gone (nothing listens on it) | `-r "Echo(hi)"` | the stale file is not counted as an instance: with no other instance, row 6's message and 70 | `Stale_socket_is_not_an_instance` (`[Platform("Linux")]`) | [x] |
| 13 | Windows: a WinExe app (no console) started from a terminal | `app -r "Echo(hi)"` | the client attaches to the parent console (`AttachConsole(ATTACH_PARENT_PROCESS)`) and the reply appears there; `\| Out-Host` makes the shell wait and sets `$LASTEXITCODE` | by hand (no WinExe in the framework tests; the weather desktop gets the line in D4) | [ ] |

## Approach

1. `Commandeer.Cmd/Attach/AttachEndpoint.cs`: add `Instances(string appName)`, the process ids whose endpoint
   is open now: on Windows the names `commandeer.<app>.<pid>` listed in `\\.\pipe\` (case-insensitive, pid all
   digits); elsewhere the files `<app>.<pid>.sock` in the socket folder that accept a connection (the same
   probe as `SocketListener.IsListening`, moved to a shared helper). Pipe names are listed, not opened, so no
   instance is taken.
2. `Commandeer.Cmd/ClientArguments.cs` (new, internal): parses `-r`/`--running` lines and `-r --script file`
   items in order (reusing `ProcessItem`), `--continue`, `--output json` (accepted, nothing changes),
   `--pid <n>`; misuse messages for row 9. Only used when an `-r` is present.
3. `Commandeer.Cmd/ProcessArguments.cs`: `--pid` without `-r` becomes misuse (row 10); the existing `-r`
   message stays for apps that lack the client line. Order of checks: `-r` present is handled by the client
   first, so the `-p`/`-r` conflict with `--output xml` is reported by the client parser; record the order in
   the XML docs.
4. `Commandeer.Cmd/Attach/AttachClient.cs` (new, internal): picks the instance (rows 6–7), opens one
   `AttachConnection`, sends each line, writes each reply line to stdout, computes the code from the reply's
   `kind` and `error.code` (parse error 2, `Unexpected` 70, other failure 1), stops at the first failure
   unless `--continue`; a null reply after a line whose command name is `Exit` ends the run, any other null
   reply gives row 8's message and 70.
5. `Commandeer.Cmd/CommandeerAttach.cs` (new, public static): `TryRunClientAsync(string[] args,
   Action<AttachOptions>? configure = null)` sets `Environment.ExitCode` and returns true when `-r` is
   present; on Windows, when the process has no console window, it calls `AttachConsole(ATTACH_PARENT_PROCESS)`
   first (P/Invoke, kernel32) and reopens stdout/stderr on it. Internal overload with writers and the exit code
   for tests.
6. `ExitCodes.From` gets a sibling that reads a reply's JSON (`ExitCodes.FromReply(string json)`), so both
   runners map codes in one place.
7. Tests in `Commandeer.Cmd.Tests/AttachClientTests.cs` (new) and one in `ProcessRunTests.cs`.
8. Nothing is deleted; `AttachConnection`'s summary drops "later".

## Docs

- `docs/user-guide/attach.md`: a section "From the terminal: `-r`" (the `Main` line, `-r "line"`, repeated,
  `--script`, `--continue`, `--pid`, the messages and exit codes, JSON on stdout, the WinExe note with
  `| Out-Host`); remove `-r` from "Not yet" (keep R3's prompt there).
- `docs/user-guide/runs-and-scripts.md`: `-r` no longer exits 64 in an app with the client line; `--pid`
  without `-r` is misuse.
- `Commandeer.Console/README.md`: status rows for runs and attach (the `-r` client done; R3's prompt not yet).
- Design doc: D27 gets the note that `--output json` is accepted with `-r` and the order of misuse messages
  (see Notes). Plan row ticked by `slice-close`.

## Manual check

- Build, start a test or sample app with attach enabled and its prompt open in one terminal (until S6 adds the
  line to the booking console, a small app from the tests or a scratch copy of `Program.cs` with the D26 line);
  from a second terminal: `-r "Help()"` (JSON with the mapped commands, `$LASTEXITCODE` 0), `-r "Nope()"` (2),
  a second instance started and `-r` again (64 with both pids), `--pid` (reaches the one named), the app closed
  (70 and the message).
- Smoke script (plan section 8) piped into the booking console: unchanged.
- Row 13 (WinExe parent console) by hand on Windows.

## Notes

- Decided overnight: `TryRunClientAsync(args, o => o.AppName = ...)` takes `Action<AttachOptions>`, the same
  options type the server uses, because design D32 names the client call with `o.AppName` and `AttachOptions`
  holds `AppName` with the entry-assembly default the client must match.
- Decided overnight: `--output json` is accepted with `-r` and changes nothing; any other `--output` value is
  64, because D29 says `-r` replies are always the JSON standard and D27 lists only "`--output` other than
  `json`" as misuse.
- Decided overnight: when `-r` is present the client parser reports misuse first, so `-p X() -r Y() --output
  xml` names whichever switch the client sees first while reading left to right (here `-p` with `-r`), exit 64
  either way, because the plan row lets R2 reorder those messages and D26 runs the client line before the
  builder.
- Decided overnight: `--pid` without `-r` is 64 in `RunOrProcessAsync` (it was passed over since A3), because
  D27 lists it as misuse.
- Decided overnight: a reply that never comes after a line named `Exit` (any case, `Exit()`) ends the run with
  no failure, and after any other line it is "The running app closed the connection." with 70, because the
  server answers a remote `Exit()` by closing without a reply (R1, D31) and D27 says `Exit()` ends a script and
  adds no failure.
- Decided overnight: `-r` alone (no line, no `--script`) is 64 until R3 adds the interactive prompt, because
  D27 lists "`-r` without a line or `--script`" as misuse and R3 is out of scope here.
- Decided overnight: an instance is "listening" on Windows when its pipe name is listed in `\\.\pipe\`, on
  Linux when its socket file accepts a connection, because a Windows pipe exists only while its server lives
  and a Linux socket file can outlive its process (R1 replaces such files on start for the same reason).
- Open manual check (overnight): row 13, a WinExe app run with `-r` from PowerShell shows the reply in that
  terminal and `| Out-Host; $LASTEXITCODE` gives the code. First real WinExe client is D4's weather desktop.
- Implemented overnight: the tests use this assembly's `Note(hi)` where the rows say `Echo(hi)` (the Cmd test app's
  commands are `Note`, `Fail`, `Boom`); `Nope()` and `Bad(` give the parse errors of row 3. Rows 7 and 8 use a stub
  server on `AttachEndpoint.Listen` that skips connections without a request, because on Linux the client's
  instance probe connects first.
- Implemented overnight: a `Main` that returns an `int` (as one ending in `return await app.RunOrProcessAsync();`
  does) must write `if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;`, since D26's
  `return;` only compiles in a `void`/`Task` `Main` and returning `0` hides the client's code (seen in the
  two-process check). Documented in `attach.md`, the README and the XML docs; S6 and D4 use that form.
- Two-process check done overnight on Windows with a scratch app (D26 line, `EnableAttach`, `MapAttachAll`): none
  running 70, `Help()` 0, `Nope()` 2, two lines 0, two instances 64 with both pids, `--pid` 0, a pid that does not
  listen 70, the app closed 70, `-r` alone 64.
- Open manual check (overnight): row 12 (`Stale_socket_is_not_an_instance`) and the Linux path of rows 7 and 8 run
  only on Linux; no Linux SDK was available locally, so the Linux CI is the first run of them.
- Fixed overnight (review): on Windows `AttachEndpoint.Instances` lists machine-wide pipes, so another user's
  instance on a shared host was counted (a false 64) and its ACL made the connect throw `UnauthorizedAccessException`,
  which escaped the client. Now each listed pipe is probed (`AttachEndpoint.AdmitsUser`: connect and leave, as the
  Linux probe does) and dropped when it refuses this user, and `AttachClient.IsNotListening` maps
  `UnauthorizedAccessException` to the 70 message. Tests: `Connect_refused_or_gone_is_not_listening`,
  `Pipe_of_another_user_is_not_an_instance` (Windows, a pipe whose ACL denies this user).
- Examples approved overnight (night run, .claude/autonomous.md): they follow the plan row, design D26, D27, D29, D31
  and D33, and the slice rules. 13 rows, one by hand; R3, R8, S6 and D4 take the rest.
- Closed overnight (2026-12-14): build 0 warnings, tests green (Cqrs.Abstractions 25, Architecture 16,
  WeatherDesktopTest 12, WeatherSampleTest 29, BookingAppTest 4, ConsoleBookingAppTest 77, Console 151, Cmd 111);
  the smoke script piped into the booking console gives the expected output. The reviewers found nothing that had
  to be fixed before closing; rows 1-12 each have a test that checks what they claim.
- Open at close: row 12 and the Linux paths of rows 7 and 8 are ticked but have not run yet; the first Linux CI run
  of this branch confirms them. Row 13 stays an open manual check (above).
- Known gap (review, left to R8): the client never checks who owns the pipe it connects to. Windows pipe names
  are visible machine-wide, so another local user can create `commandeer.<app>.<pid>` with an ACL open to
  everyone: with the real app running `-r` sees two instances and exits 64; with it not running the user's lines
  go to that pipe. Fix: after connecting, compare `GetNamedPipeServerProcessId` with the pid and/or check the
  pipe owner's SID. Added to the R8 row.
- Known gap (review, left to R8): the client has no reply timeout, so a running app whose session is blocked (a
  modal dialog, a long handler) leaves `-r` waiting. Added to attach.md's "Not yet" and to the R8 row.
- Review nit, now F12: `ProcessItem.Lines` reads a script file lazily, so a file deleted or unreadable after
  `ClientArguments.Parse` checked it throws out of `TryRunClientAsync` instead of giving 64 or 70 (`-p` has the
  same race). Also in F12: a test for `-r ""`, which is sent and refused by the server as an empty-line parse
  error (2); attach.md now says so.
- Accepted by design (review): `AttachClient.IsExit` decides by the line's text (`Exit`, any case, with or
  without parentheses) while the server decides by the parsed `ExitCommand`, so a connection that really drops
  during a line named `Exit` ends the run quietly with no 70.
- Fixed at close (review): design D30 said the Linux client deletes sockets whose process is gone; the client
  only skips socket files that refuse a connection and deletes nothing (the server replaces a stale file of its
  own name when it starts, R1). D30 now says so, and that on Windows each listed pipe is probed, which approach
  step 1 ("listed, not opened") no longer matches since the review fix (`AttachEndpoint.AdmitsUser`).
- Differs from approach step 5 (review): the client does not reopen stdout/stderr on the parent console with
  `Console.SetOut`/`SetError`; `ParentConsole.Writers()` returns `CONOUT$` writers that `TryRunClientAsync` passes
  to the client, which writes only through the writers it is given.
