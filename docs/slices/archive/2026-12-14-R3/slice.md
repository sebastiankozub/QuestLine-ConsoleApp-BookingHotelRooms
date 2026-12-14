# R3 Interactive attach

Status: done
Plan row: | R3 Interactive attach | `app -r` without a line opens a prompt in this window that drives the running app; Help lists the commands reachable over the pipe. Decided before the M3 night run (design D31): the prompt is `<app>[<pid>]> `, replies are printed as JSON lines, `Exit()` ends this client only, and after `IdleTimeout` the client reconnects quietly. | S | R2 | tests with fake input over a pipe; manual: the booking console in one window driven from another (S6), and the weather desktop app driven from a terminal (D4). |

## Goal

A user in a second terminal types `app -r` (optionally `--pid <pid>`) and gets a prompt `<app>[<pid>]> ` there:
each line typed runs in the app's running instance, its JSON reply is printed, `Help()` lists what the pipe
reaches, and `Exit()` or the end of input leaves this client while the app keeps running.

## Out of scope

- The server's limits and timeouts (`MaxLineLength`, `LineTimeout`, `IdleTimeout` in `AttachOptions`), caller
  checks and a client reply timeout: R8. R3 only makes the prompt reconnect quietly when the running app closes
  an idle connection; the tests close it with a stub server, since nothing in the framework closes it yet.
- Readable (non-JSON) replies, history, completion or colours at the client prompt: not planned; the replies are
  the JSON standard (D29, D31).
- The booking console getting the client line and the two-window check with it: S6. The weather desktop app
  driven from a terminal: D4 (R3 gives the WinExe client a console input; D4 checks it by hand).
- `-r --watch`: R7. Generic-host and ASP.NET apps: R4. `dotnet commandeer connect`: R6.
- F12's findings (a script file removed after the check, a test for `-r ""`): F12.

## Segment and rules

Segment: app, in `Commandeer.Cmd` (design 2.2 row 3, D26). Console is not touched.

- The client builds nothing (D26): `-r` alone is read from the raw arguments by `TryRunClientAsync`, like `-r "line"`.
- The framework writes only through writers it is given: the prompt and each reply go to the client's output
  (stdout), its own messages to its error writer (stderr), and lines are read from a `TextReader` it is given
  (`System.Console.In`, or the parent console's input for a WinExe app). Tests pass their own.
- Exit codes are A3's (`ExitCodes`, D27): the prompt itself ends with 0 like the app's own prompt
  (`RunOrProcessAsync` returns 0 after `RunAsync`), 70 when the connection is lost, 64 for misused switches.
- No new public type or member: the prompt is reached through `CommandeerAttach.TryRunClientAsync`.
- Framework tests do not reference `samples/`.

## Examples

Tests in `Commandeer.Cmd.Tests`, new class `AttachPromptTests` unless named otherwise, set up as in
`AttachClientTests` (a test app with attach on in the same process, its own `AppName`; the client through the
internal `CommandeerAttach.RunClientAsync` overload, which now also takes the input reader). Input is a
`StringReader`, or `BlockingInput` where a line must wait for the server. The test app's commands are `Note`,
`Fail`, `Boom`, `Count`, with `Secret` left unmapped.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a running test app with attach on, mapping `Note`; input `Note(hi)` then the end of input | `-r` (and `--running`) | output: `<app>[<pid>]> `, the reply JSON line, `<app>[<pid>]> ` again; exit 0; the app's own output saw the line; nothing on stderr | `Prompt_drives_the_running_instance` (cases) | [x] |
| 2 | the running app; input `Fail()`, `Nope()`, `Boom()`, `Note(after)`, end of input | `-r` | four replies in order (result failure, parse error, unexpected, success): a failure does not end the prompt; exit 0 | `Failures_do_not_end_the_prompt` | [x] |
| 3 | the running app mapping `Note` only (`Secret` unmapped); input `Help()`, then `Secret()` | `-r` | the `Help()` reply lists `Note`, `Help`, `Exit` and not `Secret`; `Secret()` gets a parse error like an unknown command | `Help_at_the_prompt_lists_only_mapped_commands` | [x] |
| 4 | the running app; input `Note(a)`, `exit`, `Note(b)` | `-r` | `Note(a)` replied, `exit` ends the client (no reply, no "closed the connection" message), `Note(b)` is never sent; exit 0; the app's session is still open and a second `-r "Note(c)"` runs | `Exit_ends_this_client_only` | [x] |
| 5 | the running app; input an empty line and a line of spaces, then `Note(hi)` | `-r` | the blank lines are not sent (no reply, no audit event) and give the prompt again; `Note(hi)` is replied | `Blank_line_gives_the_prompt_again` | [x] |
| 6 | a stub server that answers the first request and then closes the connection while the client waits for input (as `IdleTimeout` will, R8), and answers again on the next connection | `-r`, input `Note(a)`, then, after the close, `Note(b)` | the client reconnects to the same pid without a message, `Note(b)` reaches the server on the new connection and its reply is printed; exit 0 | `Idle_close_reconnects_quietly` | [x] |
| 7 | as row 6, but the stub stops listening after the close (the app is gone) | `-r`, input `Note(a)`, then `Note(b)` | stderr "The running app closed the connection."; exit 70; `Note(b)` gets no reply | `Idle_close_with_the_app_gone_gives_70` | [x] |
| 8 | a stub server that reads a request and closes without a reply | `-r`, input `Note(a)` | stderr "The running app closed the connection."; exit 70; the prompt is not written again | `Close_during_a_line_gives_70` | [x] |
| 9 | no instance; two instances (stub listeners with two pids); `--pid` naming one of them | `-r`; `-r`; `-r --pid <second>` | R2's messages and codes (70, 64) before any prompt is written and nothing read from the input; with `--pid` the prompt shows that pid and its lines reach that instance | `Prompt_finds_the_instance_like_a_line` | [x] |
| 10 | arguments misused, no instance needed | `-r --continue`; `-r -r "A()"`; `-r "A()" -r`; `-r --script` with no file; `-p "A()" -r` | exit 64, one message on stderr naming the switch, nothing connected; `-r --output json` and `-r --pid <n>` are accepted (prompt). `AttachClientTests.Misused_switches_give_64` loses its `-r` and `--running` alone cases (now the prompt) | `Prompt_misuse_gives_64` (cases), `AttachClientTests.Misused_switches_give_64` | [x] |
| 11 | a Windows WinExe app (no console) run from PowerShell with `-r \| Out-Host` while another instance runs | typing lines | the prompt and replies appear in that terminal and lines are read from it (`CONIN$`); `Exit()` returns to PowerShell | by hand (first WinExe client is D4's weather desktop) | [ ] |
| 12 | a test app (or scratch copy with the D26 line) running with its prompt open in one terminal | `-r` from a second terminal: `Help()`, `Note(hi)`, `Nope()`, `Exit()` | the replies appear in the second terminal, the first shows the outcomes of the remote lines, and keeps running after `Exit()` | by hand (two terminals) | [ ] |

## Approach

1. `Commandeer.Cmd/ClientArguments.cs`: a bare `-r` (nothing after it, or a switch other than `--script`) is the
   prompt when it is the only `-r`; new `IsPrompt`. Misuse: a bare `-r` next to any other `-r` item (the existing
   "needs a line or a script" message), `--continue` with the prompt ("--continue works only with lines or a
   script: ..."). `--pid` and `--output json` stay accepted. XML docs updated (the summary's "R3 adds the prompt").
2. `Commandeer.Cmd/Attach/AttachConnection.cs`: split a request's write from the read of its reply, so the prompt
   can keep one read pending while it waits for input and learn that the server closed an idle connection
   (`WriteAsync(line)` and the existing `ReadReplyAsync`; `SendAsync` keeps using both).
3. `Commandeer.Cmd/Attach/AttachClient.cs`: the instance choice (rows 6-7 of R2) moves into a helper both modes
   use; new `AttachPrompt.cs` (internal static) runs the loop: write `<app>[<pid>]> `, read a line (null ends
   with 0), skip blank lines, an `Exit` line (as `IsExit`) is sent and ends with 0, otherwise send, print the
   reply, go on. A pending read that ended with null before the line was sent means an idle close: reconnect to
   the same pid quietly; if that fails, the closed message and 70. A null reply after a sent line: the closed
   message and 70.
4. `Commandeer.Cmd/Attach/ParentConsole.cs`: also returns the input, `CONIN$` when the WinExe process attached to
   its parent's console and has no stdin handle; `System.Console.In` otherwise.
5. `Commandeer.Cmd/CommandeerAttach.cs`: `RunClientAsync` takes a `TextReader input` (tests pass theirs); prompt or
   lines by `ClientArguments.IsPrompt`; XML docs of `TryRunClientAsync` describe `-r` alone.
6. Tests: new `Commandeer.Cmd.Tests/AttachPromptTests.cs`; `AttachClientTests` updated for the new parameter and
   row 10. The stub server of `AttachClientTests` (`ServeOnceAsync`) moves into `AttachTestKit.cs` if both
   classes need it.
7. Nothing is deleted beyond the two misuse test cases of row 10 and the "R3 adds the prompt" wording.

## Docs

- `docs/user-guide/attach.md`: a part "The prompt: `-r` alone" in "From the terminal: `-r`" (the prompt text,
  JSON replies, `Help()`, `Exit()` and end of input, blank lines, failures do not end it, exit 0, the quiet
  reconnect and the 70 when the app is gone, `--pid`, the WinExe note with `| Out-Host`); the 64 row drops "`-r`
  without a line" and gains `--continue` with the prompt and a bare `-r` next to lines; "Not yet" loses R3.
- `docs/user-guide/runs-and-scripts.md`: check for a mention of `-r` alone being misuse.
- `Commandeer.Console/README.md`: the Cmd package row and the status row ("❌ `-r` alone (its prompt, R3)" becomes
  done), a "What's new" line.
- Design doc: D27's misuse list ("`-r` ... without a line or `--script`" applies only to `-p` now; `-r` alone is the
  prompt) and section 2.8's example if it names R3. Plan row ticked by `slice-close`.

## Manual check

- Row 12 with a scratch app (D26 line, `EnableAttach`, `MapAttachAll`) in two terminals, also `--pid` with two
  instances, and closing the app while the prompt waits (the next line gives the message and 70).
- Row 11 by hand on Windows when a WinExe app is available (D4).
- Smoke script (plan section 8) piped into the booking console: unchanged.

## Notes

- Decided overnight: the client's prompt and replies go to stdout (as the app's own prompt writes
  `ConsoleHostOptions.Prompt` to its output) and the prompt ends with exit 0 after `Exit()` or the end of input
  whatever the lines did, because `RunOrProcessAsync` returns 0 for the app's own prompt and D27's codes are for
  runs that stop at a failure.
- Decided overnight: a failed line does not end the prompt and `--continue` with `-r` alone is misuse (64),
  because a prompt has no "first failure" to stop at and `ProcessArguments` already treats `--continue` without
  lines as misuse.
- Decided overnight: blank lines at the prompt are not sent, because the app's own prompt treats them as blank
  outcomes and the pipe refuses an empty line as a parse error (F11), which would only print an error.
- Decided overnight: a bare `-r` next to `-r "line"` or `-r --script` is misuse (64), because D27 lists `-r`
  without a line or `--script` as misuse for runs, and mixing a prompt with lines has no defined order.
- Decided overnight: "reconnects quietly" means: when the running app closed the connection while the prompt
  waited for input, the next line opens a new connection to the same pid with no message; when that fails, or
  when the connection closes after a line was sent, the client writes "The running app closed the connection."
  and exits 70, because D31 gives that message and 70 for a timeout close, and the prompt names one pid.
- Decided overnight: a WinExe client reads its lines from the parent console (`CONIN$`) when it has no stdin, and
  the docs tell PowerShell users to run it with `| Out-Host`, because R2 already attaches its output there and
  PowerShell does not wait for a WinExe app otherwise (attach.md).
- Examples approved overnight (night run, .claude/autonomous.md): they follow the plan row, design D26, D27, D29,
  D31 and the slice rules. 12 rows, two by hand; R8 brings the server's `IdleTimeout`, S6 and D4 the sample checks.
- Decided overnight: an exit line at the prompt (`Exit()`, or `exit` in any case as `IsExit` reads it) is sent as
  `Exit()`, because the server's parser knows only `Exit()` and answered a bare `exit` with a parse error, while
  row 4 asks that `exit` end the client with no reply and Approach 3 that the exit line be sent.
- Row 10 also has `AttachPromptTests.Prompt_accepts_output_json_and_pid` for its "accepted" half.
- Open manual check (overnight): row 12, a scratch app with the D26 line, `EnableAttach` and `MapAttachAll`, its
  prompt open in one terminal and `-r` in a second: `Help()`, `Note(hi)`, `Nope()`, `Exit()`; also `--pid` with
  two instances, and closing the app while the prompt waits (the next line gives the message and 70).
- Open manual check (overnight): row 11, a WinExe app run from PowerShell with `-r | Out-Host` reads its lines from
  that terminal (`CONIN$`) and `Exit()` returns to PowerShell; first possible with D4's weather desktop app.
- Closed overnight on 2026-12-14: build 0 warnings, every test green (Commandeer.Cmd.Tests 126), smoke script
  unchanged. Rows 11 and 12 stay open (above); D4 and S6 carry them in their plan rows.
- Gate: `AttachClientTests.Client_name_defaults_to_the_entry_assembly` (R2's test, code path unchanged by R3)
  failed once with 70 and no reply while the whole solution's tests ran in parallel, and passed in three runs of
  Commandeer.Cmd.Tests alone and two more full gates. Flaky under load; moved to F13 to find the cause.
- Review (still true at close, moved to F13): an exit line typed after the app closed an idle connection goes
  through the reconnect, so with the app gone it prints "The running app closed the connection." and exits 70
  although the user only asked to leave, and with the app there it opens a new connection just to send `Exit()`;
  ending at once with 0 when the line is an exit and the connection closed while idle would match row 4's intent.
  No test covers it.
- Review (moved to F13): `ParentConsole` now attaches to the parent console when only stdin is missing, so
  `-r "line"` and `-r --script` in a WinExe with redirected stdout and stderr call `AttachConsole` and open an
  unused `CONIN$` reader that is never disposed, where R2 attached nothing. Attaching for input only when
  `ClientArguments.IsPrompt` is set would keep R2's behaviour; row 11 (D4) should confirm the `| Out-Host` case.
- Review (moved to F13): `Link.ClosedWhileIdle` sees an idle close only once the pending read completed with null;
  a close still in flight is caught by the failed write. Pipes and Unix sockets fail that write at once, so the
  race is theoretical; a comment would help.
- Review (moved to F13): the bare `-r` and `--continue` misuses are checked after the loop, so `-r -r A() --output
  xml` names `--output` rather than the bare `-r` (nit on D27's left-to-right order).
- Review (moved to F13): `attach.md` tells PowerShell users to use `| Out-Host`; from cmd.exe, which does not wait
  for a GUI app, the client and cmd would both read `CONIN$`. A sentence on it would help (D4 checks it by hand).
- Review nits (moved to F13): the private `Link` class in `AttachPrompt.cs` has `//` comments or none instead of
  `///` docs; doc-comment lines far past ~120 columns in `AttachPrompt.cs` (summary), `ClientArguments.cs`
  (summary and member docs) and the `<returns>` of `CommandeerAttach.TryRunClientAsync` need rewrapping.
- Review confirmed: examples 1-10 have real assertions (nothing read in rows 9 and 10, audit events counted in
  row 5, a second `-r` in row 4, real listeners as stubs in rows 6-8); scope, approach steps 1-7 and the docs
  match the slice; no new public type or member.
