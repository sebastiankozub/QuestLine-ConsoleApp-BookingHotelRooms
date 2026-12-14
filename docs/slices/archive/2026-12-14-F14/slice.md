# F14 Security review leftovers

Status: done
Plan row: | F14 Security review leftovers | Findings from the R8 review (2026-12-14), in Cmd's attach server and endpoint. `AttachOptions.MaxLineLength` has no upper bound: `AttachLineReader` allocates `maxLength + 1` bytes per connection up front, so `int.MaxValue` overflows to an `OverflowException` that `ServeAsync` does not catch (every connection dies with no audit event) and a large value pre-allocates that much per connection: bound it in `AttachSetup.Check` (or grow the buffer). In an embedded session the line timeout stops at `turn.TryStart()`, but `CommandSession.ExecuteAsync` then waits on its own gate, so a remote line behind a line already running in the app (no host, or a form whose async handler gave the UI thread back) waits without limit: bound that wait too, or narrow the docs. `Require` checks are evaluated once per connection (`AttachMap.For` when the client is read) and cached for its life, while the docs say a check runs before each line; a `MapAttachAll().Require(...)` check also runs once per covered request type at connect: evaluate per line, or say so in the docs. The `WindowsIdentity` behind each remote `WindowsPrincipal` (`AttachCaller.ReadWindows`) is never disposed. With `OperatorsGroup`, the Linux socket folder is shared by all of the user's apps, and a later app started without the option resets it to 0700, locking operators out of the first app's socket. `AttachLineReader` times a pipelined request's leftover bytes from when the reader resumed, not from its first byte (lenient). `Caller.Current` is an `AsyncLocal`, so a task or timer a handler starts during a remote line keeps seeing the remote caller: one sentence in `ICaller`'s docs. Docs: say that only Windows and Linux are targets (on macOS every caller is anonymous and `-r` refuses every socket). Tests: `Operators_group_is_admitted_on_Linux` uses the user's primary group, so `chown` is barely exercised; row 16 on Linux is covered only through the `IsTrusted` seam, not through the `-r` message and exit 70. Nits: members of the private `PipeListener`, `SocketListener` and `Turn` classes have no `///` docs. Decided before the M3 night run (design D34): `MaxLineLength` is 1 byte to 16 MiB, checked in `AttachSetup.Check` before `OnStart`, and the reader grows its buffer; `Require` checks run per line for that line's type only; an embedded line's wait for the session gate counts against `LineTimeout` (audited `TimedOut`, client 70); the Linux socket folder is created 0700 or 0750 but an existing folder of the user's own is never tightened; the Linux group test uses a secondary group from `getgrouplist` (a clear failure when there is none), and row 16 stays on the `IsTrusted` seam plus a test of its message and 70 (no `sudo`, no workflow change). | S | R8 | tests: a huge `MaxLineLength` fails at startup; an embedded remote line behind a running line times out; a check sees each line (or the docs say per connection); each other item fixed or dropped with a reason; a `MaxLineLength` over 16 MiB fails at startup and a long line within it is read; a later app without `OperatorsGroup` leaves the folder's mode alone. |

## Goal

An app that turns attach on gets limits that cannot break the server (`MaxLineLength` from 1 byte to 16 MiB,
checked at startup, with a buffer that grows only as bytes arrive), `Require(...)` checks that run for each remote
line, a `LineTimeout` that also bounds an embedded line's wait for the session, a Linux socket folder that a later
app never tightens, released Windows caller tokens, and docs that say what holds on which system.

## Out of scope

* `--timeout` and the other client leftovers of the R2 review: F12 (closed).
* `=` switch forms, undocumented `-p` and `Exit()` behaviour: F16.
* The two-process tests of the `-r` prompt and the window-free manual checks of S6 and R3: F17.
* A way for `-r` to trust a named app account, so operators can use the framework's client: R11.
* Cancelling a running handler when the client gives up: later (attach.md "Not yet").
* macOS support: the docs say only Windows and Linux are targets; nothing is built for macOS.
* Two apps with different operators groups sharing one Linux socket folder: the folder takes the group of the
  last app started with one (as today); see Notes.
* A `sudo` or second-user test of row 16 on Linux, and any change to `.github/workflows/` (D34).

## Segment and rules

Segment: Cmd (`Commandeer.Cmd`: `AttachOptions.cs`, `AttachRequestBuilder.cs`, `ICaller.cs`, `Attach/AttachSetup.cs`,
`Attach/AttachLineReader.cs`, `Attach/AttachMap.cs`, `Attach/AttachServer.cs`, `Attach/AttachCaller.cs`,
`Attach/AttachEndpoint.cs`) and its tests; one internal seam in Console's core (`Core/CommandSession.cs`,
`Core/HostedSession.cs`) so the server can bound the wait for the session's gate; `docs/user-guide/attach.md` and
`security.md`.

Rules:

* Design D34 (F14 part) is the spec; D31 (limits, `LineTimeout` from a line's first byte until it starts running,
  a line that runs is never cut off) and D32 (checks, anonymous callers) still hold.
* Bad declarations fail at startup, before any `OnStart` action, not when a client connects: `MaxLineLength`
  outside 1 .. 16 MiB throws `ArgumentOutOfRangeException` naming `AttachOptions.MaxLineLength`.
* No new public type or member. `MaxLineLength`'s default stays 64 KiB. Configuration still never widens attach.
* Cmd may use Console's internals (`InternalsVisibleTo`); Console never references Cmd. The CQRS core is untouched.
* The framework never writes to the console itself.
* Framework tests do not reference `samples/`. OS-specific tests use `[Platform("Win")]` / `[Platform("Linux")]`
  (D33); the Linux tests run only in the Linux CI job (this machine is Windows).
* Never change a test only to make it pass; a test whose fixture breaks under the new behaviour (row 11) is
  changed for that reason, written under Notes.
* Every new or changed member gets `///` docs, private ones included (the nit); doc lines wrap at about 120 columns.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app with attach on and an `OnStart` action | `MaxLineLength` is `0`, `-1`, `16 MiB + 1` or `int.MaxValue` and the session is built | `ArgumentOutOfRangeException` whose message names `AttachOptions.MaxLineLength` and the range; no `OnStart` action ran; no pipe exists | `AttachSecurityTests.MaxLineLength_out_of_range_fails_at_startup` (test cases) | [x] |
| 2 | an app with `MaxLineLength = 16 MiB` (the top of the range) | a client sends a 1 MiB request, then a 16-byte one | both are answered (the long one's `Note` text is whole); the session's line count is 2 | `AttachSecurityTests.Long_line_within_a_large_limit_is_read` | [x] |
| 3 | an `AttachLineReader` with `maxLength` 16 MiB over a stream that gives one short line | it reads that line | its buffer is far below 16 MiB (it starts small and grows only as bytes arrive); a line of `maxLength + 1` bytes is still `TooLong` | `AttachLineReaderTests.Buffer_grows_as_bytes_arrive` | [x] |
| 4 | a mapping `MapAttach<Count>().Require(check)` whose check admits the first call and refuses the second | one connection sends `Count()` twice | the first runs, the second is `Forbidden` ("Count is not allowed for alice.") and audited `Refused`; the check ran once per line, none at connect | `AttachSecurityTests.Check_runs_for_each_line` | [x] |
| 5 | `MapAttachAll().Require(counting check)` over several mapped types | a client connects, sends `Note(a)`, then `Exit()` | the check ran exactly once (for `Note`'s line), not once per covered type at connect, not for `Exit()` | `AttachSecurityTests.MapAttachAll_check_runs_only_for_the_lines_type` | [x] |
| 6 | the existing checks tests | they run with checks per line | unchanged results: refusal by name, every applying check must pass, a throwing check refuses, `Help()` lists only what the caller passes now, "did you mean" only suggests those | existing `Caller_failing_the_check_is_refused`, `Every_check_that_applies_must_pass` | [x] |
| 7 | an embedded session (no host), `LineTimeout` 200 ms, a local line `Note(typed)` whose handler waits until released | a remote `-r "Note(remote)"` arrives while it runs, and the local line is released after 500 ms | `-r` exits 70 with "The running app closed the connection."; `Note(remote)` never ran; the audit's last event is `TimedOut` with that line; the local line's outcome is unaffected | `AttachSecurityTests.Embedded_line_waiting_for_the_session_times_out` | [x] |
| 8 | an embedded session, `LineTimeout` 200 ms, a local line that is released after 50 ms | a remote line arrives while it runs | the remote line runs after it and is answered (a wait within the timeout still runs; a started line is never cut off) | same test class, `Embedded_line_waiting_briefly_runs` | [x] |
| 9 | a principal from the caller reader whose identity is disposable (a test identity standing for `WindowsIdentity`) | a connection sends `Note(a)` and closes | the identity is disposed once the connection ended; an anonymous (null) caller disposes nothing | `AttachSecurityTests.Caller_identity_is_disposed_with_its_connection` | [x] |
| 10 | Linux: the socket folder exists already, 0750, made by an app with an operators group | an app without `OperatorsGroup` starts on that folder | the folder stays 0750 (never tightened); this app's socket is 0600 | `AttachEndpointTests.Later_app_leaves_the_folders_mode_alone` (`[Platform("Linux")]`) | [x] |
| 11 | Linux: no socket folder yet | an app without `OperatorsGroup` starts | the folder is created 0700 and the socket is 0600 (the existing test, now on a runtime folder of its own so an earlier test's 0750 folder does not count) | `AttachEndpointTests.Linux_socket_is_private_to_the_user` | [x] |
| 12 | Linux: the runner user has a secondary group (from `getgrouplist`) | an app with that group as `OperatorsGroup` starts | folder 0750 and socket 0660, both `chown`ed to that group (not the primary one); with no secondary group the test fails with a message saying so | `AttachSecurityTests.Operators_group_is_admitted_on_Linux` | [x] |
| 13 | Linux: the client's trust check sees a peer of another user (the fake owner check of D34) | `-r "Note(a)"` | exit 70 and the untrusted-pipe message ("... nothing was sent"); `Note` never ran | `AttachSecurityTests.Client_refuses_a_socket_of_another_user` (`[Platform("Linux")]`) | [x] |
| 14 | the pipelined case of the review (leftover bytes timed from when the reader resumes) | reading `AttachLineReader` and `AttachOptions.LineTimeout` | dropped with a reason (Notes): the reader's `///` docs say a pipelined request's clock starts when the server reads on for it | by hand (docs) | [x] |
| 15 | the docs and the nits | reading `ICaller`, `attach.md`, `security.md`, `AttachEndpoint.cs`, `AttachServer.cs` | `ICaller` says a task or timer a handler starts keeps the remote caller; attach.md and security.md say only Windows and Linux are targets (macOS: every caller anonymous, `-r` refuses every socket), checks run for each line, `MaxLineLength` is 1 byte to 16 MiB, the folder is never tightened; the private `PipeListener`, `SocketListener` and `Turn` members have `///` docs | by hand (build stays warning-free) | [x] |

## Approach

1. `AttachSetup.Check`: `MaxLineLength` outside 1 .. 16 MiB (`16 * 1024 * 1024`) throws
   `ArgumentOutOfRangeException` (parameter name `AttachOptions.MaxLineLength`), replacing the "must be positive"
   check; update `Check`'s, `ISessionHook.Check`'s and `AttachOptions.MaxLineLength`'s docs (rows 1, 2).
2. `AttachLineReader`: start with a small buffer (`Math.Min(maxLength + 1, 4096)`) and double it, up to
   `maxLength + 1`, only when it is full and no newline is in it; expose the buffer's length internally for row 3;
   its docs say a pipelined request is timed from when the reader reads on for it (row 14). New test class
   `Commandeer.Cmd.Tests/AttachLineReaderTests.cs` (add nothing to the solution: same project).
3. `AttachMap` / `AttachServer`: drop the per-connection `Client.Commands`/`Help` cache. Parse a line against the
   map's commands; for a mapped type other than `Help`/`Exit`, run `Admits` of that type's covering mappings now
   (refused by name as today). `Help()` and an unknown line's "did you mean" build the caller's commands at that
   line (`AttachMap.For`), so they still list and suggest only what the caller passes (rows 4-6).
   `AttachRequestBuilder.Require`'s docs say the check runs before each remote line of its mapping.
4. `CommandSession`: an internal overload of `ExecuteAsync` taking a start check and a wait token: the wait token
   bounds only the gate wait; once the gate is held, the start check (the server's `Turn.TryStart`) decides, and a
   line whose turn was dropped releases the gate and ends as cancelled without running or reaching a sink.
   `HostedSession` carries it (a delegate built in `CommandeerApp`), so `AttachServer.RunAsync` passes its
   `waiting` token and `turn.TryStart` and the `TryDrop` path audits `TimedOut` for the embedded wait too
   (rows 7, 8). The console host's path (`RunElsewhere`) is unchanged.
5. `AttachServer`: the connection's caller is disposed when the connection ends (`Identity as IDisposable`), so
   `AttachCaller.ReadWindows`'s `WindowsIdentity` is released; `Caller.Current` holds the principal only while the
   line runs (row 9). `///` docs on `Turn`'s members.
6. `AttachEndpoint.SocketListener`: create a missing folder 0700 (0750 + group with operators); for an existing
   folder re-apply its own mode unchanged (which still fails for a folder that is not the user's own, as today),
   and with operators give it the group and widen it to 0750, never tighten it; the socket file keeps 0600/0660.
   An internal seam for the runtime folder (as `SocketPath` already takes one) lets rows 10-12 use a folder of
   their own. `///` docs on `PipeListener`'s and `SocketListener`'s members.
7. Tests' kit: `CurrentUser.SecondaryGroupName` from `getgrouplist` (through `id -Gn` or libc), failing with a clear
   message when there is none (row 12). Row 13: an internal seam for the user id the `-r` client's trust check
   expects (`AttachEndpoint.UserId` replaced in the test), so the Linux client sees a socket of "another user"
   and gives the message and 70.
8. Docs: `ICaller` (AsyncLocal sentence), `attach.md` (Limits table: range; checks per line; Linux folder never
   tightened; platforms), `security.md` (platforms; checks per line; limits range). Design D34 already holds the
   decisions; update D31/D32 text only where it says otherwise.

Deletes: the per-connection check cache in `AttachServer.Client`, and the "must be positive" check of
`MaxLineLength`.

## Docs

* `docs/user-guide/attach.md`, `docs/user-guide/security.md` (public behaviour changes).
* `Commandeer.Console/README.md`: the attach status line, if it names the limits or the per-connection checks.
* `docs/commandeer-framework-design.md`: D34 already decides; check D31 and D32 for "per connection" wording.
* `docs/commandeer-implementation-plan.md`: tick F14 at close (slice-close).

## Manual check

* `pwsh scripts/night/nightctl.ps1 gate` (build and every test) green on this Windows machine.
* The booking smoke script (plan section 8) piped into `ConsoleBookingApp` still runs as before.
* Two terminals: the booking console with its prompt open; from the other, `ConsoleBookingApp -r "Help()"` and a
  line still answer (checks per line with `AttachChecks.SameUser`).

## Notes

* Decided overnight: `MaxLineLength` 0 and negative values also throw `ArgumentOutOfRangeException` (one range,
  1 byte to 16 MiB) instead of R8's `InvalidOperationException`, because D34 names the exception for the range
  and a single rule reads better than two.
* Decided overnight: `Help()` and an unknown command's "did you mean" still evaluate the checks of the commands
  they would list, at that line, while a line of a mapped type runs only its own type's checks. Because D31 and
  R8 say `Help()` lists only what the caller can reach, and D34's "for that line's request type only" contrasts with
  running every covered type's checks at connect.
* Decided overnight: the review's pipelining finding (row 14) is dropped with a reason: bytes of the next request
  can wait in the OS pipe buffer while a line runs, and their arrival time is unknown to the server, so timing
  only the bytes that happened to arrive in the same read from their arrival would make the rule depend on chunking
  and would drop a pipelined line behind any line that ran longer than `LineTimeout`. The rule stays "from when the
  server reads on for it" for every pipelined request, and the reader's docs say so.
* Decided overnight: an existing socket folder gets its own mode re-applied rather than skipped, so a folder that
  is not the user's own still fails at startup (as `SetUnixFileMode` does today) instead of being used silently;
  with an operators group it is given that group and widened to 0750 (D34 forbids only tightening).
* Left open (overnight): two apps of the same user with different operators groups share the socket folder, which
  takes the group of the last one started; operators of the first then cannot traverse it. Not in D34; a folder
  per app or per group would change the socket path that D30 and attach.md give.
* Decided overnight: the slice keeps 15 rows (more than about ten) without a split, because its plan row is S,
  lists these items as one slice, and rows 6, 14 and 15 are checks of existing tests and docs.
* Implemented overnight: rows 2 (a 16 MiB limit already worked with the up-front buffer) and 8 (a short wait already
  ran) passed as soon as they were written; they stay as guards of the growing buffer and of the gate wait.
* Implemented overnight: row 2's short request is `{"line":"Note(a...)"}` of 20 bytes, since no `Note` request fits
  in 16 bytes.
* Implemented overnight: a line naming a mapped command with bad arguments is refused by the command's name
  (`Count is not allowed ...`) rather than the name as typed, since the type is now found from the map
  (`AttachMap.TypeOf`).
* Implemented overnight: `Commandeer.Console/README.md` is unchanged: its attach line names neither the limits nor
  the checks.
* Implemented overnight: the booking smoke script gives its expected output (exit 2), and the booking console with
  redirected stdin answered `-r "Help()"` and `-r "Hotels()"` (exit 0) with `AttachChecks.SameUser` per line.
* Open manual check (overnight): rows 10-13 are `[Platform("Linux")]` tests that this Windows machine skips; the
  Linux CI job must run them green (row 12 needs a secondary group for the runner user, such as `adm`).
* Open manual check (overnight): the two-terminal check above with a real console prompt (the scripted run used
  redirected stdin).
* Review (overnight): every row was checked against the code and tests, rows 10-13 included (Linux-only, skipped
  on Windows); no test was bent to pass. The only rewritten tests are `Linux_socket_is_private_to_the_user` (its own
  runtime folder, row 11) and `Operators_group_is_admitted_on_Linux` (row 12's intended change).
* Review (overnight): when the server stops while a started remote line is still running, `AttachServer.RunAsync`
  returns without awaiting it, so `ServeAsync`'s `finally` releases the caller's `WindowsIdentity` while the handler
  may still run as that caller. Only at shutdown. Filed as F18 in the plan's fixes track.
* Review (overnight): an existing socket folder of the user's own keeps its mode, so one looser than 0700 (such as
  0777 under `/tmp/commandeer-<uid>`) is no longer reset to 0700. D34 accepts this and the client's peer-uid check
  still protects `-r`; security.md now says such a folder is the user's to fix.
* Review (overnight): `AttachMap.For` now runs once per `Help()` line and once per unknown-command line, evaluating
  every mapped check and building restricted commands each time. Correct and as decided above; more work per line
  than the old per-connection cache.
* Review (overnight): `AttachEndpoint.TrustedUserId` is a mutable static seam in production code; its only test user
  is `[NonParallelizable]` and restores it in a `finally`. Keep any future user of the seam non-parallel.
* Closed overnight: the review's docs nit was fixed at close: `AttachLineReader.InitialBufferLength` (now declared
  first) and `Grow`, `AttachMap._single`, `AttachServer.ReadCaller` and `Release` have `///` docs.
* Closed overnight: gate green with 0 warnings (Architecture 16, Cqrs.Abstractions 25, WeatherSample 29,
  WeatherDesktop 18, BookingApp 4, Console 151, ConsoleBookingApp 82, Cmd 208); the smoke script by hand gives the
  expected output and exit 2.
