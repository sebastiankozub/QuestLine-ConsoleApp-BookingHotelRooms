# F19 Host review leftovers

Status: done
Plan row: | F19 Host review leftovers | Findings from the R4 review (2026-12-15), in Asp. `AttachHostedService.Listen` runs `setup.StartAsync(hosted)` inside an `ApplicationStarted` callback, and .NET 8's `ApplicationLifetime.NotifyStarted` catches callback exceptions and only logs "An error occurred starting the application": an `IOException` from `AttachEndpoint.Listen` (for example F11's too-long Linux socket path) is swallowed and the host runs on without a pipe, where a console app fails at start; check the socket path in `StartAsync` (which can fail the start) or stop the application on that error, and say which in hosting.md. `StopAsync` awaits `session.DisposeAsync().AsTask().WaitAsync(cancellationToken)`, which throws `OperationCanceledException` when a remote line outlives `ShutdownTimeout`; `Host.StopAsync` rethrows it in an `AggregateException`, so `host.RunAsync()` and `RunOrProcessAsync` throw on shutdown instead of returning 0, while hosting.md says only that the stop waits "up to its shutdown timeout": catch and log the timeout, or document the throw; no test covers it. A `-p` run in a host without `AddAttach()` has no `ICaller` (`Caller.Register` runs only in `AddAttach`, while the console's `RunOrProcessAsync` always registers it), so a handler taking `ICaller` fails to resolve under `-p` although D32 gives `-p` lines the process's own user: register `ICaller` on the host path of `AddCommandeer`, or document that `ICaller` needs `AddAttach()`. With `Commandeer:Attach:Enabled=false`, `Listen` still creates a session over the container's sinks, which get an exit outcome on stop although no pipe ran: create the session only when the pipe listens. Nits: `HostMappingTests.Mapping_a_non_command_fails_before_running` has a needless `await Task.Delay(100)`; the members of the internal helpers in `Commandeer.Asp.Tests/HostTestKit.cs` have no `///` docs (as `AttachTestKit.cs`). | S | R4 | tests: a pipe that cannot listen fails the host's start or stops it, as hosting.md says; a remote line outliving `ShutdownTimeout` gives the documented result; a `-p` handler taking `ICaller` without `AddAttach()` resolves (or the docs say it needs `AddAttach()`); a switched-off pipe gives the container's sinks no exit outcome; each nit fixed or dropped with a reason. |

## Goal

A generic-host or ASP.NET app whose attach pipe cannot open stops instead of running on without it, its shutdown
returns normally when a remote line outlives the shutdown timeout, a switched-off pipe leaves the container's outputs
alone, and the docs say exactly where `ICaller` comes from.

## Out of scope

- `RequireAuthorization(...)` and signed-in callers on a mapping (R9).
- Registering `ICaller` from Console's `AddCommandeer`: Console sits below Cmd (design 2.2) and cannot see `Caller`;
  see Notes.
- Cutting off a remote line that outlives the shutdown timeout: as F18 says, the line keeps running with its caller
  until it ends; only the host's stop stops waiting for it.
- Routing the host's console logger off stdout in a `-p` run (left for W3 or later, R4's Notes).
- `RunMode` in a host's container (R4's Out of scope).

## Segment and rules

App segment, in the Asp package (`AttachHostedService`, `CommandeerHostExtensions`), with one internal seam in Cmd
(`AttachSetup`: whether the pipe would listen).

- Package graph (design 2.2): Asp references Cmd and below plus `Microsoft.Extensions.Hosting` only; nothing below
  references Asp.
- Bad declarations and a pipe that cannot open fail at startup, not when typed; a console app fails at start on the
  same `IOException` (F11).
- Look at the layer below before adding a guard (lesson "Read the layer below"): the cancellation caught in
  `StopAsync` is only the one of the stop's own token, filtered on `cancellationToken.IsCancellationRequested`.
- The framework never writes to the console itself; the listen failure and the stop timeout go to the host's
  `ILoggerFactory`, category `Commandeer.Attach` (the audit's category, design D32).
- Every public and internal member gets `///` docs; classes sealed. Framework tests do not reference `samples/`.
- Pipe tests pass `--pid` of the test process (lesson "Pipe names are machine-wide"); every test runs on both CI
  jobs and in `nightctl gate -Linux`.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | the test host with `MapAttach<CountQuery>()`, and an attach listener for the same app name and this process's pid already open (`AttachEndpoint.Listen`) | `RunOrProcessAsync(host, [])` | the host stops by itself (it does not run on without a pipe); `RunOrProcessAsync` throws the listener's `IOException` ("exists already") once the host has stopped; an `Error` event in category `Commandeer.Attach` names the exception; the container's recording sink gets no outcome | `HostedAttachTests.Pipe_that_cannot_listen_stops_the_host` | [x] |
| 2 | as row 1, started with `host.StartAsync()` and run with `host.WaitForShutdownAsync()` (no `RunOrProcessAsync`) | the host starts | `StartAsync` returns, then the host stops by itself (`ApplicationStopping` fires, `WaitForShutdownAsync` completes) and the error is logged as in row 1 | `HostedAttachTests.Pipe_that_cannot_listen_stops_a_plain_host` | [x] |
| 3 | the test host with a short `HostOptions.ShutdownTimeout` (200 ms), started, `Hold(x)` mapped and running for a remote client | `host.StopAsync()` while `Hold` still waits on its gate | `StopAsync` completes without an exception within the patience; a `Warning` event in category `Commandeer.Attach` says the stop stopped waiting for the running line; once released, the line still ends with its caller (F18) | `HostedAttachTests.Line_outliving_the_shutdown_timeout_does_not_fail_the_stop` | [x] |
| 4 | as row 3, run with `RunOrProcessAsync(host, [])` and stopped with `StopApplication()` | the line outlives the timeout | `RunOrProcessAsync` returns 0 | `HostedAttachTests.Run_returns_0_when_a_line_outlives_the_shutdown_timeout` | [x] |
| 5 | the test host with `Commandeer:Attach:Enabled=false` and a recording `IOutputSink` in the container | the host starts, then stops | no pipe; the recording sink got no outcome at all (no exit outcome) | `HostedAttachTests.Switched_off_pipe_gives_the_sinks_no_exit_outcome` | [x] |
| 6 | dropped by the owner (2026-12-15): a host's pipe session is disposed on stop and gives its sinks no exit outcome (design D25), so this row would check what row 5 checks | – | – | – | – |
| 7 | a host built with `AddCommandeer(...)` only, no `AddAttach()`, whose app has a query taking `ICaller` | `-p "WhoAmI()"` | as hosting.md now says: exit 70 (the handler cannot be resolved), and the guide says a handler taking `ICaller` needs `AddAttach()`; with `AddAttach()` and `Commandeer:Attach:Enabled=false`, the same line gives 0 and the process's own user (`IsRemote` false) | `HostProcessTests.Caller_needs_add_attach` | [x] |
| 8 | `HostMappingTests.Mapping_a_non_command_fails_before_running` | the needless `await Task.Delay(100)` is removed | the test still passes | (the test itself) | [x] |
| 9 | `Commandeer.Asp.Tests/HostTestKit.cs` | the internal helpers' members get `///` docs | `nightctl gate` style check passes | (by reading; style check) | [x] |

Row 7's `WhoAmI()` is a new public query in the test assembly (lesson "Test assemblies are scanned as apps"): its
handler takes `ICaller`. Before writing it, check that no app test scanning the Asp test assembly breaks once a
handler needs `ICaller` (the hosts there all call `AddAttach()` except row 7's).

## Approach

1. `Commandeer.Cmd/Attach/AttachSetup.cs`: an internal `IsOn` (enabled and not switched off by configuration), used
   by `StartAsync` and by the hosted service; docs.
2. `Commandeer.Asp/AttachHostedService.cs`:
   - `Listen` returns at once when `!setup.IsOn`: no session is created (row 5).
   - `Listen` catches the exception from `setup.StartAsync`, disposes the session it created, logs it as `Error`
     (category `Commandeer.Attach`), keeps it as `ListenFailure` and calls `lifetime.StopApplication()` (rows 1, 2).
   - `StopAsync` catches the `OperationCanceledException` of its own token while waiting for the session, logs a
     `Warning` and returns (rows 3, 4); the session's dispose goes on in the background as F18 lets the line end.
   - takes `ILoggerFactory` from the services (null logger when none).
3. `Commandeer.Asp/CommandeerHostExtensions.cs`: without `-p`, after `host.RunAsync()` returns, rethrow the hosted
   pipe's `ListenFailure` (kept with `ExceptionDispatchInfo`), so `RunOrProcessAsync` fails as a console app's start
   does (row 1); docs of `RunOrProcessAsync` name the `IOException`.
4. `Commandeer.Asp/AttachServiceCollectionExtensions.cs`: docs of `AddAttach` say that it registers `ICaller` for
   `-p` too, and that a host without it has none.
5. Tests: `Commandeer.Asp.Tests/HostedAttachTests.cs` (rows 1-5), `HostProcessTests.cs` and `HostTestApp.cs`
   (row 7, `WhoAmI()`), `HostMappingTests.cs` (row 8), `HostTestKit.cs` (row 9).
6. Docs: `docs/user-guide/hosting.md`, `docs/commandeer-aspnet.md` point 6, design doc (app row of 2.x and D35 if it
   names the stop).

Nothing is deleted.

## Docs

- `docs/user-guide/hosting.md`: "The attach pipe in a host" says a pipe that cannot open (exists already, socket path
  too long) is logged and stops the host, and `RunOrProcessAsync` then throws that `IOException`; the shutdown bullet
  says the stop waits for a running line up to the shutdown timeout, then logs a warning and returns (the line goes on
  until it ends); the `RunOrProcessAsync` table's last row mentions the throw; a handler taking `ICaller` needs
  `AddAttach()` (also for `-p`; switch the pipe off with configuration if the app wants none).
- `docs/commandeer-aspnet.md` point 6: the stop timeout.
- `docs/commandeer-framework-design.md`: the app row's generic-host part (listen failure stops the host, stop timeout
  logged).
- `Commandeer.Console/README.md`: only if its status lists R4's hosted pipe behaviour.

## Manual check

- `dotnet build`, `dotnet test`, `pwsh scripts/night/nightctl.ps1 gate -Linux` (row 1's Linux socket "exists already
  and is in use" path).
- Smoke script (plan section 8): unchanged, the booking sample is not touched.
- Nothing needs a window.

## Notes

- Decided overnight: a pipe that cannot listen stops the application (logged as an error in `Commandeer.Attach`), and
  `RunOrProcessAsync` rethrows its `IOException` once the host has stopped, instead of checking the socket path in
  `StartAsync`, because the plan row offers both and only stopping also covers a pipe that exists already (the other
  `IOException` of `AttachEndpoint.Listen`), and the rethrow matches "a console app fails at start" (F11) while design
  6.11/D35 keep the pipe from listening before `ApplicationStarted`.
- Decided overnight: a remote line outliving the shutdown timeout is caught and logged as a warning, and the stop
  returns, because hosting.md's `RunOrProcessAsync` table promises 0 once the host has stopped and F18 (D34) already
  lets the line run on with its caller.
- Decided overnight: hosting.md documents that `ICaller` needs `AddAttach()` (for `-p` too) instead of registering it
  from `AddCommandeer`, because `AddCommandeer` is in Console, below Cmd where `Caller` lives (design 2.2,
  `Commandeer.Architecture.Tests`), so the host path has no place to register it before `Build()` except `AddAttach()`;
  an app that wants `ICaller` without a pipe calls `AddAttach()` and sets `Commandeer:Attach:Enabled=false`. The
  owner may prefer an Asp-level registration later (for example `AddCommandeer` in Asp), which would be a new public
  API.
- Decided overnight: row 7 checks the documented result (70 without `AddAttach()`) rather than leaving it untested,
  because the plan row's "done when" accepts "or the docs say it needs `AddAttach()`".

- Owner decided (2026-12-15), after the night run blocked here: option (a), as D25 says. A host's pipe session
  gives its sinks no exit outcome when the host stops; row 6 and its test are dropped, the code is unchanged.
- Row 6 was open and blocked the slice: its test fails on R4's code and on this change alike, because disposing a
  session gives its outputs no exit outcome (design D25, H3: "disposing closes the session without an exit outcome";
  `CommandSession.DisposeAsync` delivers nothing). The R4 review's premise that the container's sinks "get an exit
  outcome on stop although no pipe ran" does not hold, so row 5 passed before any change (red step skipped: the
  behaviour already existed); `Listen` now creates no session when the pipe is off, as Approach 2 says.
- Row 7 passed at once: it checks the documented result (70 without `AddAttach()`, 0 with it and the pipe off).
- Beyond Approach 2: the stop's wait under the shutdown timeout covers the attach server's own stop as well as the
  session's, since `AttachServer.DisposeAsync` waits up to `StopWait` (5 s) for a running line and the timeout would
  otherwise only start counting after it. The hosted service is registered once as a singleton and as the
  `IHostedService`, so `RunOrProcessAsync` can read its `ListenFailure` before `RunAsync` disposes the services.
- Manual check done (overnight, 2026-12-15): `nightctl gate -Linux` green, 0 warnings, style clean, so row 1's Linux
  path ("exists already and is in use") passes in WSL's Ubuntu. Smoke script not rerun: the booking sample is not
  touched (Manual check).

- Closed overnight (2026-12-15): `dotnet build` 0 warnings; `dotnet test` green (Cqrs.Abstractions 25, Console 151,
  Cmd 244, Asp 29, Architecture 21, BookingApp 4, ConsoleBookingApp 87 with `SmokeScriptTests`, WeatherSample 29,
  WeatherDesktop 20).
- Review: `Listen` catches any exception from `setup.StartAsync` (for example `UnauthorizedAccessException`), not only
  `IOException`, keeps it as `ListenFailure` and `RunOrProcessAsync` rethrows it. Kept as is; the `RunOrProcessAsync`
  docs and hosting.md now say any other exception that kept the pipe from listening is handled the same way.
- Review: after the shutdown timeout, `StopPipeAsync` goes on in the background and nothing observes it, so an
  exception from the server's or the session's dispose at that point is lost, and the dispose may run after the host
  has disposed its root services. This follows F18 (the line runs on) and Out of scope; worth a look if a later slice
  needs the stop to be observed.
- Review: row 5's test passed before the change (D25: disposing a session gives no exit outcome), so it cannot tell
  whether `Listen` created a session; the `if (!setup.IsOn) return;` guard is checked only by reading the code.
- Review: row 1's test proves the host stopped only indirectly (`RunOrProcessAsync` returns and throws within the
  patience); row 2 checks `ApplicationStopping` explicitly.
- Review nits, fixed at close: Approach step 5 now reads rows 1-5; the design doc's 6.11 paragraph rewrapped;
  `SecretCommandHandler` in `Commandeer.Asp.Tests/HostTestApp.cs` (undocumented before F19) got its `///` docs.
