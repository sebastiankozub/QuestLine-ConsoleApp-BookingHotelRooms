# R8 Caller identity and audit

Status: done (closed in the night run 2026-12-14); open manual checks and review findings under Notes
Plan row: | R8 Caller identity and audit | In Cmd, for every host: the caller is read from the pipe (Windows: the client's `WindowsIdentity`; Linux: the peer's uid and groups via `SO_PEERCRED`) and becomes a `ClaimsPrincipal`; an anonymous caller is refused. The app can admit an operators group besides its own account (pipe ACL, socket file group), which also covers IIS. `MapAttach<T>().Require(principal => ...)` and the same on `MapAttachQueries()` and `MapAttachAll()`; `ICaller` gives handlers the caller. Every attempt, refused ones included, is a structured audit event (caller, line, request type, outcome, duration) through `ILogger`. The pipe takes one line with a size limit and a read timeout. The user guide gets a security page: threat model, trust boundary, defaults, production checklist (design 6.13). Decided before the M3 night run (design D30–D33): `ICaller { Principal, IsRemote }` lives in Cmd and gives local lines the process's own user; Windows groups and Linux group names (`SO_PEERCRED` plus `getgrouplist`) become roles; anonymous callers and failed checks get `Forbidden` (exit 1), unmapped requests are refused like unknown commands; `AttachOptions.OperatorsGroup` admits the group (pipe ACL, socket file group 0660); `AttachChecks.SameUser`; limits 64 KiB, 10 s per line, 10 min idle; audit category `Commandeer.Attach` with D32's fields; a `token` field in a request is refused until R10; Windows-only tests (ACL denies NETWORK, `WindowsIdentity`) run in the new Windows CI job. From the R1 review: a remote line that ends because the session closed or was cancelled gets no reply and no audit event yet; audit it (`Failed` or `Refused`, next to `TimedOut`), since every line received is logged. From the F11 review: the accept loop treats every `IOException` from the listener as "next client", so a persistent one (a pipe name taken, a broken socket) loops without end: add a short back-off or a limit on failures in a row; a remote line waiting behind a slow typed command waits without limit until the line timeout covers it (`ConsoleHost` holds its write lock while a typed line runs). From the R2 review: the `-r` client never checks who owns the pipe it connects to, and Windows pipe names are visible machine-wide, so another local user can create `commandeer.<app>.<pid>` with an ACL open to everyone: with the real app running `-r` sees two instances and exits 64 (blocked), with it not running the user's lines go to the other user's pipe; after connecting, check that `GetNamedPipeServerProcessId` is the pid and/or that the pipe's owner is the current user (Linux: the peer's uid). The client has no reply timeout either: a session blocked by a modal dialog or a long handler leaves `-r` waiting for ever. | M | R2 | tests named after the guarantees: `Attach_is_off_by_default`, `Unmapped_request_is_refused`, `Anonymous_caller_is_refused`, `Caller_failing_the_check_is_refused`, `Refused_attempt_is_audited`, `Oversized_line_is_refused`, `Configuration_cannot_widen_attach`; the booking console maps its commands with a check. |

## Goal

An app developer maps each attach request with its own check (`MapAttach<T>().Require(principal => ...)`,
`AttachChecks.SameUser`) and, optionally, admits an operators group; every remote caller is then identified from
the pipe itself, refused when anonymous or failing the check, bounded by a size limit and timeouts, audited with
its name on every attempt, and visible to handlers through `ICaller`; the user guide has a security page a
reviewer can sign off.

## Out of scope

- ASP.NET authorization policies (`RequireAuthorization("Policy")`, `MapAttach` on `IHost`): R9.
- Tokens (`app -r --login`, `COMMANDEER_TOKEN`): R10. R8 only refuses a request that carries a `token` field.
- `MapWatch<TEvent>()` and `-r --watch`: R7 (it reuses R8's checks and audit).
- The booking console's `TryRunClientAsync` line, the smoke script and the two-process end-to-end tests: S6.
  R8 only turns attach on in the booking console and maps its commands with a check.
- The weather desktop's attach (`MapAttachAll()`, no extra check): D4.
- Cancelling a long-running handler from the client (Ctrl+C sent to the app): A2.
- F12 and F13 leftovers (script file race, `-r ""`, exit after idle close, `ParentConsole`): their own slices.
- `SECURITY.md` and links from package READMEs: N6.

## Segment and rules

Segment: app, in `Commandeer.Cmd` only (design 2.2 row 3, 6.13 "Packages"). The CQRS core, Abstractions, App and
Console do not change (`Error.Forbidden` exists already).

- Bad declarations fail at startup: `Require(null)`, `OperatorsGroup` naming no group the system knows.
- Configuration can switch attach off, never widen it (no key maps, no key changes limits or the group).
- Handlers return expected failures as a failed `Result`; a refused caller is an expected failure
  (`Forbidden`, kind result, exit 1), not an exception.
- The framework never writes to the console; the audit goes through the app's `ILoggerFactory`.
- Framework tests do not reference `samples/`. OS-specific tests use `[Platform("Win")]` / `[Platform("Linux")]`
  (D33); the Windows CI job already exists.
- Public surface added (all named by design 6.13, D31, D32 and the plan row except the one under Notes):
  `ICaller { ClaimsPrincipal Principal; bool IsRemote; }`, `AttachChecks.SameUser`, `Require(Func<ClaimsPrincipal,
  bool>)` on what `MapAttach<T>()`, `MapAttachQueries()` and `MapAttachAll()` return, and `AttachOptions
  { OperatorsGroup, MaxLineLength, LineTimeout, IdleTimeout }`. Everything else is `internal`.

## Examples

Tests in `Commandeer.Cmd.Tests`, class `AttachSecurityTests` unless named otherwise (the guarantee names come
from the plan row). The server is a test app in the same process, as in `AttachTests`; the client is
`AttachConnection` or the internal `AttachClient.RunAsync`. The caller reader is an internal seam
(`AttachSetup.ReadCaller`), so a test can give an anonymous or foreign caller on any OS.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app that maps requests but never calls `EnableAttach()`, with `Commandeer:Attach:Enabled = true` in configuration | the prompt or an embedded session is built | no pipe exists (`AttachEndpoint.Exists` false) | `Attach_is_off_by_default` | [x] |
| 2 | an app with `EnableAttach()` and `MapAttach<Echo>()` only; configuration sets `Commandeer:Attach:Enabled = true`, `Commandeer:Attach:MapAll = true`, `Commandeer:Attach:MaxLineLength = 999999`, `Commandeer:Attach:OperatorsGroup = x` | a client sends `Secret()` and a 100 KiB line | `Secret()` is refused as unmapped, the long line as too long: configuration changed nothing | `Configuration_cannot_widen_attach` | [x] |
| 3 | `MapAttach<Echo>()` only | `Secret()` and `Ech()` | unknown-command parse error, "did you mean" `Echo` only; audited `Unmapped` with the caller | `Unmapped_request_is_refused` (the existing R1 test renamed) | [x] |
| 4 | a handler that takes `ICaller` and returns `Principal.Identity.Name` and `IsRemote` | the line is sent through the pipe; the same line typed into the session; the same line run with `-p` | remote: the current user's name (Windows `DOMAIN\user`; Linux the user name, `NameIdentifier` = uid), `IsRemote` true; typed and `-p`: the process's own user, `IsRemote` false | `Handler_sees_the_caller` (+ `[Platform]` cases) | [x] |
| 5 | Windows: a remote line; Linux: a remote line | the caller is read | Windows: a `WindowsPrincipal` whose `IsInRole("BUILTIN\Users")` is true; Linux: a `Role` claim per group name of the user (primary from `SO_PEERCRED`, the rest from `getgrouplist`), so `IsInRole(<primary group name>)` is true | `Windows_caller_has_its_groups_as_roles` (`[Platform("Win")]`), `Linux_caller_has_its_groups_as_roles` (`[Platform("Linux")]`) | [x] |
| 6 | the caller reader gives no identity (anonymous, or it throws) | any mapped line, `Help()` included | reply: kind result, code `Forbidden`, message "The caller could not be identified."; the line never reaches the session (the app's sinks see nothing); audited `Anonymous`; the connection stays open; the `-r` client exits 1 | `Anonymous_caller_is_refused` | [x] |
| 7 | `MapAttach<Echo>().Require(p => p.IsInRole("ops"))`, `MapAttachQueries().Require(...)`, `MapAttachAll().Require(...)` and a caller without the role; then one with it | a mapped line | without: `Forbidden` "<Command> is not allowed for <caller>.", nothing reaches the session, audited `Refused`; with: it runs. Two `Require` calls on one mapping must both pass; a request mapped twice (one by one and by `MapAttachAll`) must pass every check that applies to it. `Help()` and `Exit()` need no check; `Help()` lists only what the caller may run | `Caller_failing_the_check_is_refused` (cases) | [x] |
| 8 | `AttachChecks.SameUser` | a principal of the app's own SID or uid; one of another SID or uid; an unauthenticated one | true; false; false | `SameUser_admits_only_the_apps_account` | [x] |
| 9 | a list logger | an accepted line, a failed line, an unmapped, an anonymous, a refused, a too-long and a timed-out one | one event each on category `Commandeer.Attach` with `Caller`, `Line`, `RequestType`, `Outcome` (`Succeeded`, `Failed`, `Unmapped`, `Anonymous`, `Refused`, `TooLong`, `TimedOut`), `DurationMs`; a refused attempt is written before its reply | `Refused_attempt_is_audited` (with `Every_remote_line_is_audited` extended by `Caller`) | [x] |
| 10 | `MaxLineLength` 64 KiB by default (a test app sets 1 KiB) | a line one byte over the limit, without and with its newline | `parseError` code `Validation` "The request is longer than <n> bytes.", the connection closes, audited `TooLong` with the line cut to the limit; the `-r` client exits 2; the server never buffers more than the limit | `Oversized_line_is_refused` | [x] |
| 11 | `LineTimeout` (test: 200 ms) | a client writes part of a request and stops; separately, a remote line waits behind a typed command that runs longer than the timeout | first: the connection closes, audited `TimedOut`, the `-r` client prints "The running app closed the connection." and exits 70; second: the waiting line is dropped before it runs, `TimedOut`, connection closed, the typed command is unaffected | `Line_timeout_closes_the_connection` | [x] |
| 12 | `IdleTimeout` (test: 200 ms) | a client connects and sends nothing, or sends one line and then nothing | the connection closes quietly (no audit event: no line was received); a line sent within the timeout keeps it open; the `-r` prompt reconnects as R3 does | `Idle_connection_is_closed` | [x] |
| 13 | a request with a `token` field (`{"line":"Echo(a)","token":"x"}`) | it is sent | `parseError` `Validation` "Tokens are not supported yet."; the connection closes; audited `Refused`; the line does not run | `Token_field_is_refused` | [x] |
| 14 | a remote line waiting for its turn or running when the session closes or its run is cancelled | the session closes | the client gets no reply (connection closed, 70) and the line is audited `Failed` (it was running) or `Refused` (it never ran), never left out | `Line_ended_by_closing_session_is_audited` | [x] |
| 15 | a listener whose `AcceptAsync` throws `IOException` every time | the server runs for 1 s | it retries with a back-off (no busy loop: at most a handful of calls), stops after 10 failures in a row and the session keeps running; one successful accept resets the count | `Persistent_listener_fault_backs_off` | [x] |
| 16 | Windows: a pipe `commandeer.<app>.<pid>` created by this test with an ACL open to everyone, whose server process is not `<pid>`; Linux: a socket whose peer uid is not the user (seam: the owner check is given another uid) | `-r "Echo(a)"` and `-r "Echo(a)" --pid <pid>` | the client does not send the line: stderr "The attach pipe of <app> (pid <pid>) is not owned by that process; nothing was sent.", exit 70; a pipe whose server pid is `<pid>` and whose owner is the user works as before | `Client_refuses_a_pipe_it_does_not_trust` (`[Platform]` cases) | [x] |
| 17 | `AttachOptions.OperatorsGroup = <group>` | the pipe opens | Windows: the ACL allows the current user and the group, denies NETWORK (S-1-5-2), nothing else; Linux: folder 0750 and socket 0660 with the group as their group; a group the system does not know fails at startup naming it; without the option the pipe is as in R1 (user only, 0700/0600) | `Operators_group_is_admitted` (`[Platform]` cases), `Unknown_operators_group_fails_at_startup` | [x] |
| 18 | the Windows pipe of a running app | its ACL is read back | it has a deny rule for NETWORK and an allow rule for the current user only | `Pipe_denies_network` (`[Platform("Win")]`) | [x] |
| 19 | the booking console | it starts | `EnableAttach()` and `MapAttachAll().Require(AttachChecks.SameUser)` in its setup (MVP samples 1.5, D32); the booking tests still pass | `ConsoleBookingAppTest` (existing tests) and by hand in S6 | [x] |
| 20 | the user guide | read `docs/user-guide/security.md` | threat model, trust boundary, defaults, the guarantees with their test names, a production checklist (design 6.13); `attach.md` links it and drops "come with R8" | by hand | [x] |

## Approach

1. `Commandeer.Cmd/ICaller.cs` (public) and an internal `Caller` record; registered per session scope so a
   handler can take it: local lines get the process's user (Windows `WindowsIdentity.GetCurrent()`, Linux uid,
   user name and groups), remote lines the pipe's caller. Check how the session builds scopes in
   `Commandeer.Console` (`HostedSession`, `ISessionHook`) and pass the caller through an `AsyncLocal` set by
   `AttachServer` around `ExecuteAsync`, so Console is not touched.
2. `Commandeer.Cmd/Attach/AttachCaller.cs` (new, internal): reads the caller of a connected stream. Windows:
   `NamedPipeServerStream.RunAsClient(() => WindowsIdentity.GetCurrent(TokenAccessLevels.Query))`, a
   `WindowsPrincipal`; Linux: `SO_PEERCRED` through `Socket.GetRawSocketOption`, `getpwuid_r`/`getgrgid_r` and
   `getgrouplist` P/Invoke into libc, a `ClaimsPrincipal` with `Name`, `NameIdentifier`, a `Role` per group.
   `AttachListener.AcceptAsync` returns the stream with its caller.
3. `Commandeer.Cmd/AttachChecks.cs` (public static): `SameUser(ClaimsPrincipal)`.
4. `Commandeer.Cmd/AttachExtensions.cs` and `AttachSetup.cs`: `MapAttach*` return the mapping builder
   `AttachRequestBuilder` (public sealed class, decided by the owner) with `Require(Func<ClaimsPrincipal, bool>)`; `AttachSetup` keeps checks per request type and for the
   query and all groups.
5. `Commandeer.Cmd/AttachOptions.cs`: `OperatorsGroup`, `MaxLineLength` (65536), `LineTimeout` (10 s),
   `IdleTimeout` (10 min), checked at startup.
6. `Commandeer.Cmd/Attach/AttachServer.cs`: own bounded line reader (size limit, line and idle timeouts), the
   caller per connection, the `token` refusal, the check before the session, the audit of every attempt including
   session-closed and timed-out lines, the accept back-off.
7. `Commandeer.Cmd/Attach/AttachAudit.cs`: `Caller` field and the new outcomes.
8. `Commandeer.Cmd/Attach/AttachEndpoint.cs`: operators group in the ACL and in the Linux folder and socket modes
   (`chown` via libc for the group); the client-side owner check (`GetNamedPipeServerProcessId` and the pipe's
   owner SID on Windows, `SO_PEERCRED` uid on Linux), used by `AttachConnection.ConnectAsync`.
9. `Commandeer.Cmd/Attach/AttachClient.cs`: the untrusted-pipe message (row 16).
10. `samples/BookingApp/ConsoleBookingApp/ConsoleBookingAppEntry.cs` (where the app is configured): `EnableAttach()` and
    `MapAttachAll().Require(AttachChecks.SameUser)`.
11. Tests: `Commandeer.Cmd.Tests/AttachSecurityTests.cs` (new); `AttachTests` renamed rows 1 and 3 and the
    audit test updated for `Caller`.

Nothing is deleted except the R1 test names that become the plan's guarantee names.

## Docs

- `docs/user-guide/security.md` (new): threat model, trust boundary, defaults, guarantees and their tests,
  production checklist; `docs/user-guide/README.md` lists it; `attach.md` gets `Require`, `ICaller`,
  `OperatorsGroup`, the limits and the audit fields, and links the security page.
- `Commandeer.Console/README.md`: status line for R8.
- Design doc: 6.13 and D32 only if the implementation differs (it should not).

## Manual check

- Smoke script (plan section 8) piped into the booking console: unchanged output.
- Two terminals: the booking console with its prompt open; in the other, an `AttachConnection` test client or
  (after S6) `ConsoleBookingApp -r "Help()"`; read the audit event in the log with the caller's name.
- Windows: `Get-Acl \\.\pipe\commandeer.ConsoleBookingApp.<pid>` shows the user and the NETWORK deny.

## Notes

- Decided overnight: the line timeout runs from a line's first byte until the line starts running, so it also
  bounds a remote line waiting behind a slow typed command (R1/F11 review) and a form whose UI thread is blocked
  by a modal dialog; a handler that is running is not cut off. Because D31 says "`LineTimeout` 10 s from a line's
  first byte" and the R8 row asks that the line timeout cover the wait.
- Decided overnight: the `-r` client gets no reply timeout of its own: with the server bounding the wait (above),
  only a long-running handler keeps it waiting, which is legitimate and ends with Ctrl+C in the client;
  cancelling the handler itself is A2. Because a client timeout would need a public option or a number the docs
  do not give.
- Decided overnight: an anonymous caller and a failed check keep the connection open (the client spoke the
  protocol, as with an empty line in F11), while an oversized line, a timeout and a `token` field close it,
  because D31 closes the connection for oversized lines and timeouts and a token is a protocol the server does
  not speak yet.
- Decided overnight: `Help()` lists only the commands the caller passes the checks for, because D31 says
  `Help()` lists only what the client can reach.
- Decided by the owner (2026-12-14, after the night run blocked here): the type that `MapAttach<T>()`,
  `MapAttachQueries()` and `MapAttachAll()` return and that carries `Require(...)` (and, in R9,
  `RequireAuthorization(...)` from Asp, as an extension method) is **`AttachRequestBuilder`**, a public sealed
  class in `Commandeer.Cmd`, named like ASP.NET's `RouteHandlerBuilder` (design D32). The slice stays whole:
  its plan row is M and the examples do not depend on a split.
- Decided overnight: a remote line that is already running when the session closes is let finish by the session
  (it waits for the running line before the pipe stops), so its client gets no reply and it is audited `Failed`;
  a line that waited for its turn ends as cancelled or as "session closed" and is audited `Refused`. Because row 14
  asks for exactly these two outcomes and the session's dispose order (design D30) makes them the only ones.
- Decided overnight: the Windows caller is read after the connection's first bytes, not when it is accepted,
  because `ImpersonateNamedPipeClient` fails until the server has read from the pipe. So `AttachListener.AcceptAsync`
  still returns the stream alone, and `AttachServer` reads the caller through `AttachSetup.ReadCaller` (the seam the
  examples name) on the first request; Approach 2 said "returns the stream with its caller".
- Decided overnight: the Windows pipe is now created with the current user as its explicit owner, so the `-r`
  client's owner check (row 16) also holds for an app that runs elevated (whose default owner would be
  Administrators). Because D30 and the R2 review ask the client to check that the pipe's owner is the user.
- Decided overnight: an anonymous caller is refused before its line is parsed, so it learns nothing about what is
  mapped (unmapped lines get `Forbidden` too); a mapped command the caller may not run is refused by name
  (`Forbidden`, audited `Refused` with its request type), and "did you mean" only suggests what the caller may run.
  Because D32 refuses anonymous callers outright and D31 says `Help()` lists only what the client can reach.
- Decided overnight: a check given to `Require` that throws refuses the caller, and the operators group gets read
  and write on the Windows pipe but never `CreateNewInstance`, so a member cannot stand in for the app. Because a
  check that cannot decide must not open anything (design 6.13).
- Decided overnight: `AttachConnection.SendAsync` starts reading the reply before it writes the request: with a
  request over the limit, the Windows pipe (no buffer) otherwise holds the client in its write while the server
  holds in writing the refusal. Because row 10 asks the `-r` client to exit 2 on such a line.
- Decided overnight: `MaxLineLength` counts the request's bytes without its newline; a `\r\n` line exactly at the
  limit is refused (its `\r` is one byte over). The accept back-off starts at 50 ms from the second failure in a
  row and doubles up to a second; ten failures in a row stop accepting.
- Decided overnight (after review): `OperatorsGroup` admits the group on the server side only (pipe ACL, socket
  group and modes, as the plan row's "(pipe ACL, socket file group)" names); the `-r` client keeps trusting only a
  pipe that its own account owns (row 16), so a member running `-r` against an app under another account (the IIS
  case) is refused with row 16's message and exit 70, and operators need a client of their own for now. Because
  the alternative the review offered, trusting a pipe whose owner is its server process's user, lets the squatter
  of row 16 through (its pipe is owned by its own process's user), and trusting a named app account needs a public
  option whose name no doc gives (an owner decision). On Linux the app's socket must sit where the group can
  traverse (no `XDG_RUNTIME_DIR`, or one the group can open): the default `/run/user/<uid>` is 0700. Recorded in
  design D30 and D32 and stated in `security.md`, `attach.md`, the README and `AttachOptions.OperatorsGroup`'s docs.
- Open for the owner (overnight): whether a later slice gives `-r` a way to trust a named app account (an option
  such as the app account's name, and the Linux socket path of another user's app), so operators can use `-r`.
- Changed overnight, tests: `AttachClientTests.Several_instances_need_pid` and
  `AttachPromptTests.Prompt_finds_the_instance_like_a_line` chose a second listener whose name carried a pid that
  is not this process's; with row 16 the client rightly refuses such a pipe. Both now choose the listener named
  after this process's pid (the other carries the made-up pid), and their expected "pids: ..." message lists the
  two in ascending order as before; what they check (64 without `--pid`, the chosen pid reached) is unchanged.
  `AttachEndpointTests.Windows_pipe_admits_only_the_user_and_denies_network` became `Pipe_denies_network` (the
  plan's guarantee name) and also checks the owner.
- Open manual check (overnight): two terminals, the booking console with its prompt open; from the other, an
  `AttachConnection` client or (after S6) `ConsoleBookingApp -r "Help()"`; read the audit event with the caller's
  name in the log.
- Open manual check (overnight): Windows, `Get-Acl \\.\pipe\commandeer.ConsoleBookingApp.<pid>` shows the user as
  owner and allowed, and the NETWORK deny.
- Open manual check (overnight): the Linux tests (`[Platform("Linux")]`: peer credentials, group names as roles,
  operators group modes and `chown`, the socket trust check) were not run here (Windows machine); they run in the
  Linux CI job.
- Left open (overnight): another user's pipe named after a pid of their own still counts as an instance while the
  app runs, so `-r` without `--pid` sees two and exits 64 (row 16 expects the untrusted pipe to be found and
  refused with its message, so the listing does not filter it); `--pid` reaches the app, and nothing is ever sent
  to the other pipe.
- Review (night run, for the owner): the findings below are still true at close and are planned as F14.
  - Line timeout in embedded sessions: `turn.TryStart()` in `AttachServer` counts as started once the delegate
    runs, but `CommandSession.ExecuteAsync` then waits on its own gate, so in an embedded session (no host, or a
    form whose async handler gave the UI thread back) a remote line can wait behind a running line without
    limit. The Note above says the timeout bounds the wait "wherever it waited"; row 11's test covers only the
    `ConsoleHost` prompt, where it holds.
  - `Require` checks are evaluated once per connection (`AttachMap.For` when the client is read) and cached for
    its life (up to 10 min idle, longer while active), while `AttachRequestBuilder.Require`'s docs say the check
    runs before a remote line of the mapping; a time- or state-dependent check goes stale, and one
    `MapAttachAll().Require(...)` check runs once per covered request type at connect.
  - `AttachOptions.MaxLineLength` has no upper bound: `AttachLineReader` allocates `maxLength + 1` bytes per
    connection up front, so `int.MaxValue` overflows (`OverflowException`, not caught by `ServeAsync`, every
    connection dies with no audit event) and a large value pre-allocates that much per connection.
  - `AttachLineReader.ReadAsync` times a pipelined request's leftover bytes from when the reader resumed, not
    from their first byte (lenient, not unsafe).
  - The `WindowsIdentity` behind each remote `WindowsPrincipal` (`AttachCaller.ReadWindows`) is never disposed;
    only the finalizer releases the token handle.
  - `Caller.Current` is an `AsyncLocal`: a task, timer or loop a handler starts during a remote line keeps
    seeing the remote caller (`IsRemote` true); worth a sentence in `ICaller`'s docs.
  - Platforms: on macOS `PeerCredentials` returns null, so every remote caller is anonymous and `-r` refuses
    every socket; the docs do not say that only Windows and Linux are targets.
    `Operators_group_is_admitted_on_Linux` uses the user's primary group, so `chown` is barely exercised; row 16
    on Linux is covered only through the `IsTrusted` seam, not through the `-r` message and exit 70.
  - With `OperatorsGroup`, the Linux socket folder is shared by all of the user's apps; a later app started
    without the option resets it to 0700 and silently locks operators out of the first app's socket.
  - Nit: members of the private `PipeListener`, `SocketListener` (`AttachEndpoint.cs`) and `Turn`
    (`AttachServer.cs`) classes have no `///` docs (not required by CLAUDE.md for private types).
  - Confirmed by the review: scope matches this slice; the new public surface is exactly `ICaller`,
    `AttachChecks`, `AttachRequestBuilder` and the four `AttachOptions` properties; every guarantee test exists;
    the docs (`security.md`, `attach.md`, README, design D30/D32) are complete.
