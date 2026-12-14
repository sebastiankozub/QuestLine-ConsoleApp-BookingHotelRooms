# F11 Attach review leftovers

Status: done
Plan row: | F11 Attach review leftovers | Minor findings from the R1 review (2026-12-14), all in Cmd's attach server. The accept loop catches only cancellation, `ObjectDisposedException` and `IOException`: any other exception from the listener (for example `NamedPipeServerStreamAcl.Create` failing with `UnauthorizedAccessException`) quietly stops accepting, and `await _accepting` in `DisposeAsync` then rethrows, skips disposing the listener and makes `CommandSession.DisposeAsync` throw before it disposes the provider: end the loop on any exception and do not rethrow on stop. `AppName` (empty, or holding `/` or `\`) is checked only when the session starts, after the `OnStart` actions ran: check it with the other declarations. A Linux socket path over about 108 bytes (long `AppName` or `XDG_RUNTIME_DIR`) fails at `Bind` with a bare `SocketException`: give a clear message. A request `{"line":""}` or whitespace gets kind `blank` and is audited `Succeeded` with no request type: refuse it or audit it as such. Requests are read without BOM detection, so a client whose first write is a UTF-8 BOM (Windows PowerShell 5's `StreamWriter`) is refused on its first line: skip a leading BOM. At the prompt, a remote outcome's text can land between a typed line's output and its prompt (cosmetic): serialise the two writes. | S | R1 | tests: a listener that throws stops the server cleanly and the session disposes; a bad `AppName` fails before `OnStart`; a too-long socket path names the path; a BOM-prefixed request runs; each other item fixed or dropped with a reason. |

## Goal

An app developer whose app enables attach gets a pipe that fails cleanly and early: a listener fault no longer
breaks disposing the session, a bad `AttachOptions.AppName` stops the app before any `OnStart` action, a socket
path too long for Linux is named in the error, an empty remote line is refused instead of passing as a success,
a client that starts with a UTF-8 BOM is understood, and at the prompt a remote outcome never splits a typed
line's output from its prompt.

## Out of scope

- The `-r` client, finding instances, `--pid` (R2); its interactive prompt (R3).
- `MaxLineLength`, `LineTimeout`, `IdleTimeout`, the `TooLong` and `TimedOut` audit outcomes, the caller in the
  audit, `Require(...)` and the operators group (R8, design D31, D32).
- Logging the listener fault that ends the accept loop: the audit event is one per request (D32), and no other
  log is promised; the loop just ends and the pipe stays closed for new clients until the session closes.
- UTF-16 or other BOMs: only a UTF-8 BOM at the start of a connection is skipped; the wire format stays UTF-8 (D31).
- Shortening or hashing a long socket path so it fits: the app gets a clear error and picks a shorter `AppName`
  (or `XDG_RUNTIME_DIR`).

## Segment and rules

Segment cmd (Commandeer.Cmd's attach server, `AttachServer`, `AttachSetup`, `AttachEndpoint`), with one internal
change in app (Commandeer.Console's `HostedSession` and `ConsoleHost`) for the prompt ordering.

- Bad declarations fail at startup, not when typed: the `AppName` check moves next to the mapping check in
  `ISessionHook.Check`, before `OnStart`.
- Persistence and display stay in the app; the framework never writes to the console itself (the prompt is the
  console host's, as today).
- params and cqrs never reference each other; nothing here touches them.
- Framework tests do not reference `samples/`.
- Design D30 (pipe, prompt written again), D31 (wire format: UTF-8 JSON lines), D32 (audit outcomes `Succeeded`,
  `Failed`, `Refused`, `Unmapped`, ...).
- `Commandeer.Architecture.Tests`: Cmd stays above Console; no new package or reference.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app with attach on, a listener whose `AcceptAsync` throws `UnauthorizedAccessException` (test seam on `AttachSetup`) | the session is built, then disposed | building succeeds, disposing completes without an exception, the listener is disposed, and the session's services are disposed | `AttachTests.Listener_that_throws_stops_the_server_cleanly` | [x] |
| 2 | `EnableAttach(o => o.AppName = "")`, `"  "`, `"a/b"` or `"a\\b"`, and an `OnStart` action that records it ran | `BuildSessionAsync` | `InvalidOperationException` naming `AttachOptions.AppName`; the `OnStart` action did not run; no pipe opened | `AttachTests.Bad_app_name_fails_before_OnStart` (TestCase per name) | [x] |
| 3 | a bad `AppName` and `Commandeer:Attach:Enabled = false` in configuration | `BuildSessionAsync` | still fails: the declaration is bad in code whatever the configuration says | `AttachTests.Bad_app_name_fails_even_when_switched_off` | [x] |
| 4 | a socket path whose UTF-8 length is over the Unix limit (an `AppName` of 120 characters, or a long runtime directory) | the endpoint checks the path (pure helper, runs on every OS) | `IOException` whose message holds the full path and says it is too long, suggesting a shorter `AppName`; a path at the limit passes | `AttachEndpointTests.Too_long_socket_path_names_the_path` | [x] |
| 5 | Linux, an app whose `AppName` makes the socket path too long | the session is built | the `IOException` of row 4, before any `Bind` (Linux CI only) | `AttachEndpointTests.Linux_too_long_socket_path_fails_before_bind` (`[Platform("Linux")]`) | [x] |
| 6 | a connected client | it sends `{"line":""}` or `{"line":"   "}` | reply is a `parseError` with code `Validation` and "The request's line is empty."; audit `Refused` with no request type; the app's outputs see nothing; the connection stays open and the next line `Note(x)` is answered | `AttachTests.Blank_line_is_refused_and_audited` (TestCase per line) | [x] |
| 7 | a connected client | its first request is a UTF-8 BOM followed by `{"line":"Note(x)"}` | it runs as `Note(x)`: a normal reply, audited `Succeeded` | `AttachTests.Bom_prefixed_first_request_runs` | [x] |
| 8 | a connected client whose first request was answered | a later request starts with a BOM | refused as malformed, as today (only the start of the connection is skipped) | `AttachTests.Bom_later_in_the_connection_is_malformed` | [x] |
| 9 | the prompt `> `, a typed command whose handler waits on a gate, and a client that sends `Note(x)` while it waits | the gate opens | the console output is `> ` + the typed outcome + newline + `> ` + the remote outcome + newline + `> `: the remote outcome never lands between the typed outcome and its prompt | `AttachTests.Remote_outcome_waits_for_the_typed_lines_prompt` | [x] |
| 10 | the prompt with a remote line waiting behind a typed one (as in row 9) | the typed line is `Exit()` | the app ends promptly (well under the 5 s stop wait): the waiting connection is cancelled, not stuck | `AttachTests.Exit_typed_while_a_remote_line_waits_ends_promptly` | [x] |

Existing tests that must stay green unchanged: `Console_prompt_is_written_again_after_a_remote_line`,
`Remote_lines_run_one_at_a_time_on_the_captured_context`, `Malformed_request_is_refused_and_closes`,
`Every_remote_line_is_audited`, `Server_stops_with_the_session`.

## Approach

1. `Commandeer.Cmd/Attach/AttachServer.cs`: in `AcceptAsync`, keep `IOException` as "next client"; any other
   exception ends the loop (cancellation and `ObjectDisposedException` as today, anything else too). In
   `DisposeAsync`, await the accept task without rethrowing, and always dispose the listener (try/finally), then
   wait for the connections as today.
2. `Commandeer.Cmd/Attach/AttachSetup.cs`: add an internal seam `Func<string, int, AttachListener> Listen`
   (default `AttachEndpoint.Listen`) for row 1. Move the `AppName` check from `StartAsync` into `Check`, run when
   `Enabled` (whatever the configuration switch says), with the same message; `StartAsync` keeps no check.
   Update the `<exception>` docs of both members.
3. `Commandeer.Cmd/Attach/AttachEndpoint.cs`: a pure internal helper (for example
   `CheckSocketPath(string path)`, limit 107 UTF-8 bytes: `sun_path` is 108 with its terminating NUL on Linux)
   that throws `IOException` naming the path; `SocketListener` calls it before creating the folder or binding.
4. `Commandeer.Cmd/Attach/AttachServer.cs`: in `AnswerAsync`, after `ReadLine`, a line that is empty or
   whitespace gets a `ParseError` outcome with `Error.Validation("The request's line is empty.")` (an internal
   const next to `MalformedMessage`), audited `Refused` with no request type, and the connection stays open; it
   never reaches the session. Update the `AttachOutcome.Refused` doc in `AttachAudit.cs`.
5. `Commandeer.Cmd/Attach/AttachServer.cs`: in `ServeAsync`, strip one leading `U+FEFF` from the first request
   of the connection only. Write the BOM in tests and code as the escape `﻿`, and check the bytes after
   editing (lessons: "Unicode escapes in edits").
6. `Commandeer.Console/Core/HostedSession.cs` and `ConsoleHost.cs`, `CommandeerApp.cs`: replace
   `OutcomeWrittenElsewhere` with a member that runs a line from elsewhere under the host's write lock, for
   example `Func<Func<Task<SessionOutcome>>, CancellationToken, Task<SessionOutcome>> RunElsewhere` (identity for
   an embedded host). `ConsoleHost.RunAsync` holds its `_writing` lock from executing the typed line through
   writing the next prompt (released before `ReadLine`); `ConsoleHost.RunElsewhereAsync` takes the lock with the
   connection's cancellation token, runs the line, writes the prompt again when the loop waits and the outcome is
   not blank, then releases. Lock order is always `_writing`, then the session's gate. `AttachServer` calls it
   around `RunOnHostAsync`, passing `stopping`, so stopping the server cancels a waiting connection (row 10).
7. Tests in `Commandeer.Cmd.Tests/AttachTests.cs` and `AttachEndpointTests.cs` (helpers in `AttachTestKit.cs`:
   a throwing listener, a gated handler).
8. Nothing is deleted except the `AppName` check in `StartAsync` and `HostedSession.OutcomeWrittenElsewhere`.

## Docs

- `docs/user-guide/attach.md`: a bad `AppName` stops the app when it is built, before `OnStart` (with the
  mapping check); a too-long socket path on Linux fails with an `IOException` naming it; an empty line is
  refused (`parseError`, `Validation`, the connection stays open) and audited `Refused`; a leading UTF-8 BOM is
  skipped; the audit table's `Refused` row.
- `docs/commandeer-framework-design.md`: the R1 summary row (status) mentions the empty-line refusal and the
  checks at build; no decision changes.
- `Commandeer.Console/README.md`: status line, if it lists the attach pipe's behaviour.

## Manual check

- Smoke script (plan section 8) piped into the booking sample: output unchanged (the sample does not enable
  attach yet).
- By hand on Windows, if a console sample enables attach: from Windows PowerShell 5 send a BOM-prefixed request
  with a `StreamWriter` on a `NamedPipeClientStream` and see a normal reply.

## Notes

- Decided overnight: an empty or whitespace remote line is refused (`parseError`, code `Validation`, audited
  `Refused`) and the connection stays open, because the plan row offers "refuse it", D32's audit outcomes have no
  `Blank`, and unlike a malformed request the client did speak the protocol.
- Decided overnight: the `AppName` check runs in `Check` whenever `EnableAttach` was called, also for `-p` runs
  and when configuration switches attach off, because "bad declarations fail at startup" (slice rules) and the
  mapping check already runs that way.
- Decided overnight: only a UTF-8 BOM at the very start of a connection is skipped, because D31 fixes the wire
  format as UTF-8 JSON lines and the plan row names that case only.
- Decided overnight: the prompt ordering is fixed (not dropped) with a write lock around a remote line in the
  console host, because the plan row asks to serialise the two writes and the host already has that lock.
- Decided overnight: the listener fault that ends the accept loop is not logged, because D32 promises one audit
  event per request and nothing else; recorded under Out of scope.
- Examples approved overnight against the plan row, D30-D32 and the slice rules.
- Implemented overnight: rows 8 (BOM later in the connection) and 10 (Exit typed while a remote line waits) passed
  before the change; they guard behaviour the change could break (row 10 guards the new write lock against a
  deadlock until the 5 s stop wait). Row 9 passed at first because an in-memory writer won the race; its test now
  writes the console through a writer that is slow on every prompt after the first, and fails as the plan row
  describes when the lock is taken out (checked by hand, then restored).
- Implemented overnight: the smoke script piped into the booking sample gives the expected output, unchanged.
- Open manual check (overnight): on Windows, from Windows PowerShell 5, connect a `NamedPipeClientStream` to an app
  with attach on, send `{"line":"Help()"}` with a default `StreamWriter` (which writes a UTF-8 BOM first) and see a
  normal reply. No console sample enables attach yet.
- Open manual check (overnight): row 5 (`Linux_too_long_socket_path_fails_before_bind`) runs on the Linux CI only;
  it is skipped on Windows.
- Closed overnight (2026-12-14): build 0 warnings, all tests green (Commandeer.Cmd.Tests 72 passed, 2 Linux-only
  skipped on Windows; Commandeer.Console.Tests 151; Architecture 16; Cqrs.Abstractions 25; samples 4, 77, 12, 29);
  the smoke script piped into the booking sample gives the expected output.
- Review (overnight): rows 1-10 each have a matching test that checks what the row says; row 9's
  `SlowPromptWriter` forces the race, and row 1's `ThrowingListener` throws synchronously from `AcceptAsync`.
- Review (overnight), follow-up: `AttachServer.AcceptAsync` still treats every `IOException` from the listener as
  "next client", so a persistent one (a pipe name taken, a broken socket) loops without end. Kept on purpose in
  this slice; a back-off or a limit on failures in a row is added to R8's row in the plan.
- Review (overnight), follow-up: `ConsoleHost` holds `_writing` while a typed line's handler runs, so a remote line
  waits without limit behind a slow typed command until R8's line timeout. Intended; noted in the user guide
  ("One at a time") and in R8's row.
- Review (overnight), nit: `AttachEndpoint.MaxSocketPathBytes = 107` is the Linux limit. macOS's `sun_path` is 104
  bytes, so a path of 104-107 bytes would pass the check and fail in `UnixDomainSocketEndPoint` with an
  `ArgumentOutOfRangeException`. Only matters if macOS becomes a target; the docs say Linux.
- Review (overnight), nit: in row 10 the waiting remote line can take `_writing` after `RunAsync` returns and before
  the session's dispose cancels `stopping`; it then runs `ExecuteAsync` on the closed session and `ServeAsync`'s
  `InvalidOperationException when IsClosed` filter absorbs it. The row's assertion holds, but the path depends on
  that filter; a comment in `RunElsewhereAsync` or `AnswerAsync` would make it explicit.
- Review (overnight), nit: the BOM handling relies on `AttachServer`'s encoding being `new UTF8Encoding(false)`
  (an empty preamble makes `StreamReader` pass U+FEFF through as a char). Switching to `Encoding.UTF8` would strip
  the BOM silently on every connection; row 8 guards this.
- Review (overnight), nit: some members of the new test helpers in `Commandeer.Cmd.Tests/AttachTestKit.cs` have no
  `///` docs (`ThrowingListener.Disposed`, `AcceptAsync`, `DisposeAsync`; `DisposalProbe.Disposed`, `Dispose`;
  `SlowPromptWriter`'s overrides).
- Closed overnight: the user guide said a too-long socket path fails when the app is "built"; it fails when the
  session starts (after `OnStart`), unlike a bad `AppName`. The wording in `docs/user-guide/attach.md` now says so.
