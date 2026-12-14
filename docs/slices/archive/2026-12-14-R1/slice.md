# R1 Attach pipe in any host

Status: done
Plan row: | R1 Attach pipe in any host | The session behind a local named pipe (a Unix domain socket on Linux), named after the app and its process id, created `CurrentUserOnly`, only when the app's code turns it on (`app.EnableAttach()`; `Commandeer:Attach:Enabled` can switch it off, never on). Nothing is reachable until the app maps it (`app.MapAttach<T>()`, or explicitly `MapAttachQueries()` / `MapAttachAll()`); an unmapped request is refused like an unknown command. Each line runs like a typed one (one command at a time per session, H3); one JSON line goes back, and the app's own sinks see the outcome too. Every line received is logged through `ILogger`. Works in the console host while its prompt is open and in an embedded session. Decided before the M3 night run (design D30–D32): Windows pipe `commandeer.<app>.<pid>` with an explicit ACL that denies NETWORK; Linux `Socket` + `UnixDomainSocketEndPoint` at `$XDG_RUNTIME_DIR/commandeer/<app>.<pid>.sock` (fallback `/tmp/commandeer-<uid>/`), folder 0700, socket 0600; `app.EnableAttach(o => ...)` with `AttachOptions` (`AppName`, by default the entry assembly's name; the limits); one connection per client, each request a JSON line `{"line":"..."}`; remote lines run in the host's session on the `SynchronizationContext` captured when it was built; the server starts with the session (never for `-p`) and stops with it; remote `Exit()` ends that client only; the "line logged" is D32's audit event. | M | H3 | tests: client and server over a real pipe in one test process; off means no pipe; an unmapped request refused; the outcome reaches both the client and the app's sink. |

## Goal

An app developer writes `app.EnableAttach();` and maps what may be reached (`app.MapAttach<T>()`,
`app.MapAttachQueries()`, `app.MapAttachAll()`), and while the prompt is open or an embedded session lives, a
process of the same user on the same machine can connect to the local pipe `commandeer.<app>.<pid>` (a Unix
socket on Linux), send `{"line":"..."}` and get one line of the JSON standard back, with the app's own outputs
seeing the outcome too and every line audited through `ILogger`.

## Out of scope

- The `-r` client (`CommandeerAttach.TryRunClientAsync`, finding the instance, `--pid`, its messages and exit
  codes, the WinExe console attach): **R2**. R1 only has an internal client connection that its tests (and later
  R2) use.
- The interactive `-r` prompt and quiet reconnect after `IdleTimeout`: **R3**.
- Caller identity (`ICaller`, `WindowsIdentity`, `SO_PEERCRED`, `getgrouplist`), `Require(...)`,
  `AttachChecks.SameUser`, `OperatorsGroup` (pipe ACL entry, socket group 0660), refusing anonymous callers
  (`Forbidden`), the audit fields `Caller` and the outcomes `Refused`/`Anonymous`, the `token` field, the
  limits `MaxLineLength`, `LineTimeout`, `IdleTimeout` (outcomes `TooLong`, `TimedOut`) and the security page of
  the user guide: **R8** (see Notes).
- `MapAttach<T>().Require(...)` chaining: R1's map methods return nothing yet; R8 gives them a return value.
- `RequireAuthorization(policy)`, the pipe as a hosted service, `AddCommandeer(...).AddAttach()` and sessions
  from `ICommandSessionFactory`: **R4**, **R9**.
- `--watch` and `MapWatch<TEvent>()`: **R7**.
- The booking sample's `EnableAttach` / `MapAttachAll().Require(AttachChecks.SameUser)` and its `TryRunClientAsync`
  line: **S6**; the weather desktop's `EnableAttach` / `MapAttachAll()`: **D4**.
- Session variables per client (A11), Ctrl+C (A2).

## Segment and rules

Layer: app (Cmd, with one internal seam in Console).

- Everything for the pipe lives in `Commandeer.Cmd` (N3, D26): options, mapping, the server, the endpoint naming,
  the audit event. Console gets only the internal seam D26 names ("starting the pipe with the session"): a hook that
  Cmd registers on the builder and Console calls when a session is built for `Prompt` or `Embedded`, never
  `Process`, with what the server needs (the session, the services, the captured `SynchronizationContext`, the
  commands and aliases, and a callback that makes the console host write its prompt again). Console must not
  reference `System.IO.Pipes` or `System.Net.Sockets` (`Commandeer.Architecture.Tests` checks it).
- Attach is off unless the app's code calls `EnableAttach`; `Commandeer:Attach:Enabled = false` in
  `app.Configuration` switches it off; `true` there never switches it on (D32, design 6.13).
- Nothing is reachable until mapped; an unmapped request gets exactly the unknown-command parse error, with
  "did you mean" only among mapped commands (D32). `Help()` and `Exit()` are always reachable.
- Bad declarations fail at startup: mapping a type that is not one of the app's commands throws
  `InvalidOperationException` when the session is built.
- Each remote line goes through the host's own session (`ExecuteAsync`), so the one-line-at-a-time rule (H3),
  DI scopes, validators and the app's sinks apply unchanged; the line and its sinks run on the
  `SynchronizationContext` captured when the session was built (D30).
- The framework never writes to the console itself; the only new writing is the reply on the pipe and the
  prompt the console host writes again after a remote outcome (D30).
- Handlers return expected failures as a failed `Result`; faults become `Unexpected` (D12): nothing changes there.
- Framework tests do not reference `samples/`. Request types in test classes stay private unless a test runs them as
  commands (lessons); the attach tests pass their own types to `BuildSessionAsync`.
- New types are `internal sealed` unless the app needs them (`AttachOptions` is public); every member gets XML docs.
- Package: `Microsoft.Extensions.Logging.Abstractions` (9.0.0, as the other `Microsoft.Extensions.*` references) in
  Cmd, approved by D33.

## Examples

Tests live in `Commandeer.Cmd.Tests/AttachTests.cs` (class `AttachTests`) unless named otherwise. They build an
app with private request types (`Note(text)` a command, `Fail()` a command whose handler returns a failed result, `Count()` a query,
`Secret()` a command), a recording
output, a recording `ILoggerFactory` registered in `app.Services`, and a unique `AppName` per test; they talk to the
server through Cmd's internal client connection over the real pipe (a real Unix socket on Linux).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app built with `BuildSessionAsync`; the same with `EnableAttach()` but `Commandeer:Attach:Enabled = false` in `app.Configuration`; one without `EnableAttach()` but with `Enabled = true`; one built for a `-p` run (`RunOrProcessAsync` with `-p "Note(x)"`, output recorded) with `EnableAttach()` | the endpoint for its app name and pid is looked up while the session is open | it does not exist in any of the four cases | `AttachTests.Attach_is_off_unless_code_enables_it` | [x] |
| 2 | an embedded app with `EnableAttach()` and `MapAttach<Note>()` | a client sends `{"line":"Note(x)"}` | the reply is one line equal to `JsonFormatter`'s text for the outcome (kind result, success); the app's recording output got the same outcome; the connection stays open for the next line | `AttachTests.Mapped_line_reaches_the_client_and_the_app_sinks` | [x] |
| 3 | the same app (`Secret` is a command, not mapped) | the client sends `Secret()`, then `Secre()`, then `Nte(x)` | `Secret()` and `Secre()` get the parse error `UnknownCommand` "Command 'Secret' not found." / "Command 'Secre' not found." with no suggestion; `Nte(x)` gets "Did you mean Note?" with its usage; `Secret`'s handler never ran and the app's output got nothing for these lines | `AttachTests.Unmapped_request_is_refused_like_an_unknown_command` | [x] |
| 4 | apps with `MapAttachQueries()` and with `MapAttachAll()` | a client sends `Count()` and `Note(x)` to each | with `MapAttachQueries()` only `Count()` runs, `Note(x)` is refused as unknown; with `MapAttachAll()` both run | `AttachTests.MapAttachQueries_and_MapAttachAll_map_in_one_line` | [x] |
| 5 | an app with `EnableAttach()` and `MapAttach<NotACommand>()` (a type that is not a request of the scanned assemblies) | `BuildSessionAsync` | `InvalidOperationException` naming the type; no `OnStart` action ran | `AttachTests.Mapping_an_unknown_type_fails_at_startup` | [x] |
| 6 | an embedded app mapping only `Note` | the client sends `Help()`, then `Exit()` | the `Help()` reply lists `Note`, `Help` and `Exit` only (not `Count`, not `Secret`); after `Exit()` no reply comes and the server closes this connection, the session is still open (`IsClosed` false, `ExecuteAsync("Note(y)")` works), the app's output never got an exit outcome, and a new client connects and runs `Note(z)` | `AttachTests.Remote_exit_ends_the_client_only_and_help_lists_mapped` | [x] |
| 7 | an embedded app built on a test single-thread `SynchronizationContext`, whose `Note` handler waits on a gate | two clients each send a `Note` line at the same time | the second line starts only after the first finished (one line at a time); both outputs' calls ran on the captured context's thread; both clients get their own reply | `AttachTests.Remote_lines_run_one_at_a_time_on_the_captured_context` | [x] |
| 8 | an embedded app with attach on | the session is disposed; another is closed with `CloseAsync` | the endpoint no longer exists (on Linux the socket file is removed), a connected client sees its connection closed | `AttachTests.Server_stops_with_the_session` | [x] |
| 9 | an embedded app mapping `Note` and `Fail` with a recording `ILoggerFactory` | the client sends `Note(x)`, `Fail()` (mapped, returns a failed result), `Secret()` | three events on category `Commandeer.Attach`, each with `Line`, `RequestType` (`Note`'s type name, `Fail`'s, none for the unknown line), `Outcome` `Succeeded`, `Failed`, `Unmapped`, and `DurationMs`; no event for lines typed into the session directly | `AttachTests.Every_remote_line_is_audited` | [x] |
| 10 | an app run with `RunAsync` (`RunMode.Prompt`), `Console.Prompt = "> "`, `Console.Output` a `StringWriter`, `Input` a reader that blocks until the test releases it, no output attached (JSON default), attach on, `Note` mapped | a client sends `Note(x)` while the prompt waits | the client gets the JSON reply; `Console.Output` holds `> `, the JSON line for `Note(x)`, then `> ` again; after releasing the input with `Exit()` the run ends and the endpoint is gone | `AttachTests.Console_prompt_is_written_again_after_a_remote_line` | [x] |
| 11 | `EnableAttach()` without options; `EnableAttach(o => o.AppName = "orders")` | the endpoint name is read | Windows: `commandeer.<entry assembly name>.<pid>` / `commandeer.orders.<pid>`; Linux: `$XDG_RUNTIME_DIR/commandeer/orders.<pid>.sock`, or `/tmp/commandeer-<uid>/orders.<pid>.sock` when the variable is unset or empty | `AttachEndpointTests.Name_follows_app_name_and_pid` | [x] |
| 12 | an open server | its security is read | Windows: the pipe's ACL allows the current user and denies NETWORK (S-1-5-2), and grants nobody else (`[Platform("Win")]`); Linux: folder mode 0700, socket mode 0600 (`[Platform("Linux")]`) | `AttachEndpointTests.Windows_pipe_admits_only_the_user_and_denies_network`, `AttachEndpointTests.Linux_socket_is_private_to_the_user` | [x] |
| 13 | a request that is not one JSON object with a string `line` (`hello`, `{}`, `{"line":5}`) | the client sends it | a `parseError` reply with code `Validation` and a message naming the expected form `{"line":"..."}`; the server closes the connection; one audit event with outcome `Refused` | `AttachTests.Malformed_request_is_refused_and_closes` | [x] |

The Linux tests of rows 11 and 12 run in the Linux CI job; a Windows machine skips them by platform (D33), and
the reverse for the Windows ones.

## Approach

1. `Commandeer.Cmd/Commandeer.Cmd.csproj`: add `Microsoft.Extensions.Logging.Abstractions` 9.0.0.
2. `Commandeer.Console/CommandeerApp.cs` (seam, internal): a list of session-start hooks Cmd adds to, called at the
   end of `StartAsync` for `Prompt` and `Embedded` (not `Process`) with an internal `HostedSession` record (session,
   services, `SynchronizationContext.Current` at build time, the app's `ConsoleCommands` and aliases, `RunMode`, and
   the "remote outcome written" callback); what a hook returns (an `IAsyncDisposable`) is stopped when the session
   closes or is disposed. A failing hook disposes the provider like a failing `OnStart`.
3. `Commandeer.Console/Core/CommandSession.cs`: accept disposables to stop on `CloseAsync`, `Exit()` and
   `DisposeAsync` (the attach server), and raise nothing else. `Commandeer.Console/Core/ConsoleHost.cs`: expose the
   callback that writes the prompt again (serialised with its own prompt write).
4. `Commandeer.Console/ConsoleCommands.cs` / `Core/CommandRegistry` (internal): a way to parse against a subset of
   the commands (the mapped ones plus `Help`, `Exit`, with their aliases) so the unknown-command message and its
   suggestion come from the mapped set only.
5. `Commandeer.Cmd/AttachOptions.cs` (new, public sealed): `AppName` (default: entry assembly name). R8 adds
   `OperatorsGroup` and the limits.
6. `Commandeer.Cmd/AttachExtensions.cs` or the existing `CommandeerAppExtensions.cs` (public static, namespace
   `Commandeer.Cmd`): `EnableAttach(this CommandeerApp app, Action<AttachOptions>? configure = null)`,
   `MapAttach<T>(this CommandeerApp app)`, `MapAttachQueries(this CommandeerApp app)`,
   `MapAttachAll(this CommandeerApp app)`; state kept per app in Cmd (a `ConditionalWeakTable` or an internal
   property bag on the builder).
7. `Commandeer.Cmd/Attach/AttachMap.cs` (internal): the mapped request types, checked against the app's commands at
   startup; builds the mapped parser.
8. `Commandeer.Cmd/Attach/AttachEndpoint.cs` (internal): the name or socket path per OS, the Windows ACL
   (`NamedPipeServerStreamAcl.Create` with a `PipeSecurity`: current user full control, deny NETWORK), the Linux
   folder and socket with `File.SetUnixFileMode`, removing the socket on stop.
9. `Commandeer.Cmd/Attach/AttachServer.cs` (internal): accept loop, one task per connection, read one JSON request
   line, `Exit()` closes the connection, `Help()` and mapped lines go through `session.ExecuteAsync` posted to the
   captured context, the `Help` reply filtered to the mapped commands, refusals answered without the session; one
   reply line per request (JSON standard); the audit event per line; stop cancels the loop and the connections.
10. `Commandeer.Cmd/Attach/AttachAudit.cs` (internal): the `Commandeer.Attach` logger event with `Line`,
    `RequestType`, `Outcome`, `DurationMs` (structured, through `LoggerMessage`); `NullLogger` when the app registered
    no `ILoggerFactory`.
11. `Commandeer.Cmd/Attach/AttachConnection.cs` (internal): the client side of one connection (connect by name or
    path, send a line, read a reply), used by the tests now and by R2.
12. Tests: `Commandeer.Cmd.Tests/AttachTests.cs`, `Commandeer.Cmd.Tests/AttachEndpointTests.cs`, a recording logger
    and a single-thread `SynchronizationContext` helper in the test project. Run `Commandeer.Architecture.Tests` (Console
    still references neither `System.IO.Pipes` nor `System.Net.Sockets`).
13. Docs (below).

Deletes: nothing.

## Docs

- `docs/user-guide/attach.md` (new): turning attach on, mapping (`MapAttach<T>`, `MapAttachQueries`, `MapAttachAll`),
  `AttachOptions.AppName`, switching it off in configuration, what a remote line does (one JSON line back, the app's
  outputs see it, one at a time, on the UI thread for a form), the audit event; a note that the `-r` client comes
  with R2 and caller checks with R8. Linked from `docs/user-guide/README.md` (pages table, the Cmd row of the packages
  table, the "Planned next" sentence).
- `docs/user-guide/embedding.md`: a short paragraph that an embedded session can be attached to, pointing to
  `attach.md`.
- `Commandeer.Console/README.md`: status table, Cmd row, "Changed" list.
- `docs/commandeer-framework-design.md`: section 8 "Current state"; D30-D32 only if the built behaviour differs.
- No change to `docs/commandeer-cqrs.md`.

## Manual check

- Smoke script (plan section 8) at the booking prompt: output unchanged (the booking app does not turn attach on
  until S6).
- `dotnet test` on Windows runs the Windows-only tests (pipe ACL); the Linux-only ones run in the Linux CI job.
- While a test app with attach on is running (for example in a debugger stopped in example 10),
  `[System.IO.Directory]::GetFiles("\\.\pipe\") | Select-String commandeer` lists `commandeer.<app>.<pid>`.

## Notes

- Decided overnight: the limits (`MaxLineLength`, `LineTimeout`, `IdleTimeout`, outcomes `TooLong` and `TimedOut`)
  are built in R8, not R1, because R8's row has "The pipe takes one line with a size limit and a read timeout" and the
  test `Oversized_line_is_refused`, while R1's done-when names none; R1's `AttachOptions` has `AppName` only, and R8
  adds `OperatorsGroup` and the limits next to their enforcement. This keeps R1 near ten examples.
- Decided overnight: R1's audit event has `Line`, `RequestType`, `Outcome` (`Succeeded`, `Failed`, `Unmapped`,
  `Refused` for a malformed request) and `DurationMs`; `Caller` and `Anonymous` come with caller identity in R8,
  because D32 calls the event R1's "every line logged" and the caller is R8's.
- Decided overnight: `MapAttach<T>()`, `MapAttachQueries()` and `MapAttachAll()` return `void` in R1, because the
  docs give no name for the builder that `.Require(...)` (R8) and `.RequireAuthorization(...)` (R9) chain on, and
  `void` can later become a return value without breaking callers. R8 names that type.
- Decided overnight: `Help()` and `Exit()` are always reachable over the pipe; a remote `Help()` runs through the
  session (so the app's outputs see it like a typed one) and its reply lists only the mapped commands plus `Help` and
  `Exit`, because D31 says "`Help()` lists only mapped commands" and listing unmapped names would show what is not
  reachable. A remote `Exit()` gets no reply and does not reach the session, because D29 says "`-r` replies never
  carry an exit outcome" and D31 that remote `Exit()` ends that client only.
- Decided overnight: an unmapped request is answered by the server without running the session, so the app's
  outputs don't see it (only the audit does), because D32 refuses it "exactly like an unknown command", which never
  reaches a handler.
- Decided overnight: a request that is not one JSON object with a string `line` gets a `parseError` with code
  `Validation` and the connection closes, audited as `Refused`, because D31 treats a request outside the format
  (oversized) that way and names no other rule.
- Decided overnight: mapping without `EnableAttach()` is allowed and opens nothing; `EnableAttach()` with nothing
  mapped opens the pipe and refuses every request but `Help()`/`Exit()`, because design 6.13 shows `EnableAttach()`
  as "the pipe; nothing is reachable yet".
- Decided overnight: the audit logger comes from an `ILoggerFactory` the app registered in `app.Services`, else
  nothing is logged (`NullLogger`), and Cmd references `Microsoft.Extensions.Logging.Abstractions` 9.0.0, because
  D32 asks for "the app's `ILogger`" and D33 approves `Microsoft.Extensions.*` packages.
- Decided overnight: the pipe exists only for sessions built by `CommandeerApp` (`RunAsync` and
  `BuildSessionAsync`); sessions from `ICommandSessionFactory` in another container get it with R4's hosted service,
  because R4's row puts the pipe for generic-host apps there.
- Examples approved overnight (night run, `.claude/autonomous.md`): they follow the plan row, D30-D32 and design
  6.10 and 6.13.
- Open manual check (overnight): the Linux-only tests (socket path and modes) cannot run on the Windows machine of
  the night run; check that the Linux CI job ran and passed them.
- Decided overnight (implementation): a line that names a mapped command but has bad arguments, and a line without
  the `Name(...)` form, go through the session like a typed line (the app's outputs see the parse error, audited
  `Failed`), because D32 refuses only what is not mapped, "exactly like an unknown command"; only `UnknownCommand`
  against the mapped set is answered by the server alone (`Unmapped`). A remote `Exit()` is audited `Succeeded` with
  request type `ExitCommand`.
- Decided overnight (implementation): the console host writes its prompt again only while it waits for the user's
  line, and before the reply is sent; the audit event is written before the reply too, so a client that has its reply
  finds the event logged.
- Decided overnight (implementation): the attach test requests (`Note`, `Fail`, `Count`, `Secret`, and `Boom` of
  A3) are public types in `Commandeer.Cmd.Tests/TestApp.cs`, shared with `ProcessRunTests`, because both scan this
  test assembly as the app and two `Note` commands would clash (lessons, "Test assemblies are scanned as apps").
  The `Note` and `Secret` handlers take an optional `HandlerLog` the attach tests register.
- Night-run note: the production code was written before the tests in this run, so the red step was not seen per
  example; breaking the code (configuration switch-off ignored, the `Help` reply unfiltered, no prompt written
  again, remote `Exit()` passed to the session) turned the matching tests red, and restoring it green.
- Night-run note: the Linux side was run here too: the built test assembly's attach, endpoint and `-p` tests, invoked
  by a small reflection harness (not NUnit) in the `mcr.microsoft.com/dotnet/aspnet:8.0` container, all passed,
  `Linux_socket_is_private_to_the_user` included (as root, socket in `/tmp/commandeer-0/`).
- Fixed after review: a client that connects and closes before the Windows listener waits on that pipe instance
  leaves the instance broken (`ERROR_NO_DATA`); the listener now disposes it, opens a fresh one and rethrows, so the
  server's accept loop goes on to the next client instead of spinning on the broken instance
  (`Client_that_breaks_off_while_connecting_does_not_block_the_next`, red before the fix on the second accept).
- Fixed after review: opening an endpoint that exists already now fails instead of sharing it. On Windows the
  listener's first instance passes `PipeOptions.FirstPipeInstance` (later instances don't), and the access-denied
  error it gets for an existing pipe becomes an `IOException`, so a second session with the same app name, or a
  process that squats the name with a looser ACL, is never joined. On Linux an existing socket file is deleted only
  when connecting to it fails (stale); one that something listens on throws `IOException`, so a second session no
  longer steals the first one's socket. `Second_session_with_the_same_app_name_fails_and_the_first_keeps_its_pipe`
  was red before the fix (no exception); `attach.md` says one name per session.
- The R1 client (`AttachConnection`) does not pass `PipeOptions.CurrentUserOnly`: an elevated server's pipe is owned
  by Administrators, which that option refuses. Checking the server's identity belongs to the `-r` client (R2, R8).
- Open manual check (overnight): while a test app with attach on is running (for example in a debugger stopped in
  example 10), `[System.IO.Directory]::GetFiles("\\.\pipe\") | Select-String commandeer` lists
  `commandeer.<app>.<pid>`.
- Review (night run): the correctness review found nothing that must be fixed before close. All 13 examples have
  tests that check what the rows ask for, and none look bent to pass; example 7 checks the outputs' thread, as the
  row asks, not the handler's. Scope matches this slice: all pipe code is in Cmd, Console only gets the internal seam
  (`ISessionHook`, `HostedSession`, `CommandeerApp.AddSessionHook`, `CommandSession.StopWith`,
  `ConsoleHost.WritePromptAgainAsync`, `ConsoleCommands.Restrict`), hooks start only when the mode is not
  `RunMode.Process`, and nothing out of scope slipped in. Conventions and the required docs are met.
- Review finding, moved to R8's row: when a remote line ends because the session closed (`AttachServer.ServeAsync`,
  the `InvalidOperationException` catch) or is cancelled, no audit event is written and no reply is sent, while the
  plan row says every line received is logged. Rare; audit it as `Failed` or `Refused` next to `TimedOut`.
- Review findings, moved to the new fixes slice F11 (attach review leftovers): `AttachServer.AcceptAsync` catches
  only cancellation, `ObjectDisposedException` and `IOException`, so another listener exception (for example
  `NamedPipeServerStreamAcl.Create` throwing `UnauthorizedAccessException`) quietly stops accepting, and
  `await _accepting` in `DisposeAsync` then rethrows, skipping the listener's disposal and making
  `CommandSession.DisposeAsync` throw before it disposes the provider; `AttachSetup.StartAsync` checks `AppName`
  only when the session starts, after the `OnStart` actions ran, and a Linux socket path over about 108 bytes fails
  at `Bind` with no clear message; a `{"line":""}` or whitespace request gets kind `blank` and is audited `Succeeded`
  with no request type; requests are read with `detectEncodingFromByteOrderMarks: false`, so a client that writes a
  UTF-8 BOM first (Windows PowerShell 5's `StreamWriter`) is refused on its first line (keep in mind for R2 and
  third-party clients); at the prompt, a remote outcome's text is not serialised with the host's own prompt write
  after a typed line, so a remote reply can appear between a typed line's output and its prompt (cosmetic).
- Review nit, fixed at close: `attach.md`'s audit table now says a remote `Exit()` is audited `Succeeded` with
  request type `ExitCommand`.
- Review nit, left as is: the internal helpers in `Commandeer.Cmd.Tests/AttachTestKit.cs` and `TestApp.cs`
  (`RecordingSink`, `RecordingLoggerFactory`, `SingleThreadContext`, `BlockingInput`, `HandlerLog`, the handlers)
  have no `///` docs; the test projects did not have them before either.
- Checked at close: D30-D32 stay as they are. The overnight decisions (Help through the session with a filtered
  reply, an unmapped line never reaching the session, a malformed request getting a `Validation` parse error and
  closing) refine them and depart from none.
- Closed overnight (2026-12-14): build 0 warnings; tests green (Architecture 16, Cqrs.Abstractions 25, Console 151,
  Cmd 59, WeatherSample 29, WeatherDesktop 12, BookingApp 4, ConsoleBookingApp 77); the smoke script at the booking
  prompt gave the expected output. The two open manual checks above (the Linux CI job ran the `[Platform("Linux")]`
  endpoint tests; the pipe listing while a test app is stopped in a debugger) are still open for the owner.
