# R4 Generic host package

Status: done
Plan row: | R4 Generic host package | Built in the Asp package (N4; adds only `Microsoft.Extensions.Hosting`): `services.AddCommandeer(assemblies).AddAttach()` in a host app, scanning only the named assemblies with Commandeer's own dispatcher; the pipe server as a hosted service that listens after `ApplicationStarted` and stops with the host (the app passes `CommandeerAttach.WithoutOwnArguments(args)` to its builder: R0 built it in `Commandeer.Cmd`); H3 left two things for here: an options overload of `AddCommandeer` for aliases (`CommandeerApp.Aliases` uses an internal one) and sinks taken from the container (`IOutputSink` services) for a hosted session; `app.RunOrProcessAsync(args)`: `-p` runs with the app's DI and configuration without starting the host (no Kestrel, no hosted services), otherwise `app.RunAsync()`. Decided before the M4 night run (design D35): `IHost.RunOrProcessAsync(args)` returns `Task<int>` and also sets `Environment.ExitCode`; R0's points 6 and 7 are tested here; point 6 expects F18's behaviour (the connection closes at once without a reply, a started line keeps its caller until it ends and is audited `Failed`, a waiting one is dropped and audited `Refused`; no "stopping" reply), see [commandeer-aspnet.md](commandeer-aspnet.md) section 4. | M | R0, R2 | tests on a generic host: `-p` runs a query and no hosted service starts; exit codes; the app's own arguments still bind; `-r` reaches the hosted pipe; a top-level `await app.RunOrProcessAsync(args);` exits with `-p`'s code; the pipe takes no line before `ApplicationStarted`; a line running while the host stops follows F18. |

## Goal

A generic-host app (a worker, or an ASP.NET app through `IHost`) adds Commandeer to its own container with
`services.AddCommandeer(assemblies).AddAttach()`, maps what the pipe may reach with `host.MapAttach<T>()` and ends
`Program.cs` with `await host.RunOrProcessAsync(args);`, so `-p` runs a line with the app's DI and configuration
without starting the host, and `-r` reaches the running host's pipe once it has started (design 6.11, D35).

## Out of scope

- `RequireAuthorization(...)` on `AttachRequestBuilder` and `AddAuthorizationCore()` in `AddAttach()`: R9. R4's
  mappings take only Cmd's `Require(...)`.
- `--app-account` and `AttachOptions.AppAccount`: R11.
- The weather web sample (`samples/Weather/WeatherWeb`, `WebApplicationFactory`, the chart page, the W3 process
  tests): W1-W3. R4's tests use a plain `Host.CreateApplicationBuilder` host and a small test host exe; no test
  references `Microsoft.AspNetCore.App`.
- `MapWatch<TEvent>()` and `--watch`: R7.
- `RunMode` in a host app's container: D28 registers it from `RunAsync`, `RunOrProcessAsync` and
  `BuildSessionAsync` of `CommandeerApp`, but a host's container is built before `RunOrProcessAsync` runs and no
  plan row asks for it here. Left for the owner (see Notes).
- Startup work for `-p` (the aspnet doc's "registered as Commandeer startup work", for example a cache warm-up):
  no API is named for it and no row asks for it in R4. An app runs such work itself before `RunOrProcessAsync`.
- Keeping the host's console logger off stdout in a `-p` run: the generic host's default console logger writes to
  stdout, so a handler that logs puts log lines between the JSON lines. R4 does not change the app's logging (see
  Notes).
- Disposing the host after a `-p` run: `RunOrProcessAsync` returns and the app's `Main` ends; the host stays the
  app's.
- NuGet packaging (N5).

## Segment and rules

App segment, in the Asp package, with small seams in Console and Cmd.

- Package graph (design 2.2): Asp references Cmd and below plus `Microsoft.Extensions.Hosting` 9.0.0 only; no
  ASP.NET Core framework reference (N4's architecture tests keep checking it). Nothing below references Asp.
- Asp needs internal seams of Cmd (`AttachSetup`, `AttachServer`, `ProcessArguments`, `ProcessRunner`,
  `ExitCodes`, `ExitOutcomeFilter`, `Caller`) and Console (`HostedSession`, `CommandSessionFactory.Create`,
  `ConsoleCommands`): `InternalsVisibleTo("Commandeer.Asp")` in both, as Console already does for Cmd (N4 left this
  to R4 "only if its code needs an internal seam"; it does).
- params and cqrs never reference each other; the host app is where they meet, as `CommandeerApp` is for consoles.
- Handlers return expected failures as a failed `Result` and let faults throw (D12): exit codes 1 and 70 as for `-p`.
- The framework never writes to the console itself except the JSON default when no output is attached and the
  exit-64 message, as in A3/A9.
- Bad declarations fail at startup, not when typed: a mapped type that is not a command, or `MapAttach` without
  `AddAttach()`, throws before `-p` runs a line and before the pipe listens.
- Every public and internal member gets `///` docs; classes sealed; public types in namespace `Commandeer.Asp`
  (`NamingTests`). Framework tests do not reference `samples/`.
- Every test runs on both CI jobs and in `nightctl gate -Linux` (D35); pipe tests pass `--pid` of the test process
  (lesson "Pipe names are machine-wide").

## Examples

The test host in `Commandeer.Asp.Tests` is `Host.CreateApplicationBuilder(CommandeerAttach.WithoutOwnArguments(args))`
with `AddCommandeer(typeof(HostTestApp).Assembly).AddAttach()`; its public requests (the test assembly is the app,
lesson "Test assemblies are scanned as apps") are `Count()` (a query reading a singleton counter), `City()` (a query
answering `IConfiguration["city"]`), `Fail()` (failed result), `Boom()` (throws), `Hold(text)` (waits on a gate the
test holds) and `Secret()` (never mapped).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a plain `ServiceCollection` with `AddCommandeer(new Dictionary<string, string> { ["Count"] = "c" }, assembly)` | a session from `ICommandSessionFactory` runs `c()`, and another container gets an alias for a command that does not exist | `c()` runs `Count()`; the unknown alias throws `InvalidOperationException` at `AddCommandeer`, with the message `app.Aliases` gives | `CommandeerServiceCollectionTests.Alias_overload_runs_the_aliased_command`, `CommandeerServiceCollectionTests.Alias_overload_rejects_an_unknown_command` | [x] |
| 2 | the test host, built, not started, with a probe `IHostedService` registered and a recording `ApplicationStarted` callback | `RunOrProcessAsync(["-p", "Count()"])` | returns 0; one JSON line for `Count()` on the output writer and no exit outcome; the probe's `StartAsync` was never called and `ApplicationStarted` never fired; no pipe for this pid exists | `HostProcessTests.Process_runs_a_query_without_starting_the_host` | [x] |
| 3 | the test host | `-p "Fail()"`, `-p "Count("`, `-p "Boom()"`, `-p "Fail()" -p "Count()" --continue`, `-p=Count()` | 1, 2, 70, 1 (both lines ran), 64 with F16's hint on the error writer and no line run | `HostProcessTests.Process_exit_codes` (one `TestCase` per row) | [x] |
| 4 | args `--city Oslo -p "City()"`, the host built from `WithoutOwnArguments(args)` | `RunOrProcessAsync(args)` | the reply's value is `Oslo`: the app's own argument binds, Commandeer's switches stay out of configuration | `HostProcessTests.App_arguments_still_bind` | [x] |
| 5 | the test host with a recording `IOutputSink` registered in the container, and the same host once more with a `TextSink` on `Console.Out` registered | `-p "Count()"`, then `-p "Count()" --output json` on the second | the recording sink gets `Count()`'s outcome and the exit outcome, nothing goes to the JSON default; with `--output json` the console `TextSink` is replaced by the JSON line and the recording sink still runs (D29) | `HostProcessTests.Process_writes_to_sinks_from_the_container`, `HostProcessTests.Output_json_replaces_console_text_sinks` | [x] |
| 6 | the test host; `Environment.ExitCode` set to 99 before | `RunOrProcessAsync(["-p", "Fail()"])` | returns 1 and `Environment.ExitCode` is 1 (also for 64 on misuse) | `HostProcessTests.Process_sets_the_exit_code` | [x] |
| 7 | the built test host exe `Commandeer.Asp.TestHost` (top-level `await host.RunOrProcessAsync(args);`, nothing returned) | started as a real process with `-p "Fail()"`, then `-p "Count()"` | exit codes 1 and 0; stdout is the JSON line | `TestHostProcessTests.Top_level_program_exits_with_p_code` | [x] |
| 8 | the test host with `MapAttach<CountQuery>()` | `RunOrProcessAsync([])` on a task, then the host is stopped through `IHostApplicationLifetime.StopApplication()` | the probe hosted service started and stopped; `RunOrProcessAsync` returns 0 after the host stopped | `HostedAttachTests.Without_p_the_host_runs_until_stopped` | [x] |
| 9 | the started test host with `MapAttach<CountQuery>()`, a recording `IOutputSink` in the container, the counter singleton set to 5 | `-r --pid <own pid> "Count()"`, then `"Secret()"` | `Count()` replies 5 (the host's own singleton) with 0, and the recording sink saw it; `Secret()` is refused as an unknown command (2) and audited `Unmapped` through the host's `ILoggerFactory` | `HostedAttachTests.Remote_line_reaches_the_hosted_pipe`, `HostedAttachTests.Unmapped_request_is_refused` | [x] |
| 10 | a host where `MapAttach<string>()` (not a command) was called; a host without `AddAttach()` | `RunOrProcessAsync` with `-p "Count()"`, without `-p`, and `host.StartAsync()`; `MapAttach<CountQuery>()` on the second | the first throws `InvalidOperationException` before any line runs or the pipe listens, in all three; the second throws `InvalidOperationException` naming `AddAttach()` | `HostMappingTests.Mapping_a_non_command_fails_before_running`, `HostMappingTests.Map_without_add_attach_fails` | [x] |
| 11 | the test host with `Commandeer:Attach:Enabled=false` in its configuration | started | no pipe for this pid (`-r --pid` gives 70); `-p` still works | `HostedAttachTests.Configuration_switches_the_pipe_off` | [x] |
| 12 | point 7: the test host with a second hosted service, registered after `AddAttach()`, whose `StartAsync` waits on a gate | `host.StartAsync()` on a task; `-r --pid <own pid> "Count()"` while the gate is held; then the gate is released and the line is sent again | while held: no pipe exists and the client gives 70; after `ApplicationStarted`: 0 with the reply | `HostedAttachTests.Pipe_takes_no_line_before_application_started` | [x] |
| 13 | point 6: the started test host with `MapAttach<HoldCommand>()`, a recording logger factory | a `-r` client sends `Hold(x)`; once the handler runs, `host.StopAsync()`; then the gate is released | the client sees the connection close without a reply ("The running app closed the connection.", 70); the handler saw `ICaller.IsRemote` true and its caller until it ended; the attempt is audited `Failed` (F18) | `HostedAttachTests.Line_running_while_the_host_stops_follows_F18` | [x] |
| 14 | the solution | `dotnet build`, `dotnet test`, `dotnet test Commandeer.Ci.slnf`, `nightctl gate -Linux` | 0 warnings, all green; `Commandeer.Asp.TestHost` in `Commandeer.sln` and `Commandeer.Ci.slnf`; the architecture tests still pass with Asp's new references | by hand | [x] |

## Approach

1. `Commandeer.Console/CommandeerServiceCollectionExtensions.cs`: public
   `AddCommandeer(this IServiceCollection services, IReadOnlyDictionary<string, string> aliases, params Assembly[] assemblies)`
   over `AddCommandeerWithAliases` (example 1). `Commandeer.Console.csproj`: `InternalsVisibleTo` `Commandeer.Asp`.
2. `Commandeer.Cmd`: `InternalsVisibleTo` `Commandeer.Asp` and `Commandeer.Asp.Tests`. Small refactors so Asp
   reuses rather than copies: `AttachSetup` takes what it needs from the app as a `Func<IConfiguration?>` (or the
   switched-off check) instead of a `CommandeerApp`; the `--output json` replacement in
   `CommandeerAppExtensions.ProcessOutputs` becomes an internal helper taking the console writer and the outputs.
   Cmd's own tests stay green unchanged.
3. `Commandeer.Asp`:
   - `AttachServiceCollectionExtensions.AddAttach(this IServiceCollection, Action<AttachOptions>? configure = null)`:
     registers an internal host attach setup (an `AttachSetup` reading `IConfiguration`), `ICaller`
     (`Caller.Register`) and the internal `AttachHostedService`.
   - `CommandeerHostExtensions` on `IHost`: `MapAttach<T>()`, `MapAttachQueries()`, `MapAttachAll()` returning
     `AttachRequestBuilder` (mapping kept in the setup singleton), and `RunOrProcessAsync(string[] args)` returning
     `Task<int>` (internal overload with output and error writers for tests): parse with `ProcessArguments`, 64 on
     misuse, check the mapping against `ConsoleCommands`, then `-p`: a session from `CommandSessionFactory` with the
     container's `IOutputSink`s (or the JSON default through `ExitOutcomeFilter` on stdout), `ProcessRunner`, no
     host start; otherwise `host.RunAsync()` and 0. Sets `Environment.ExitCode` on the `-p` and misuse branches.
   - `AttachHostedService` (internal sealed): `StartAsync` checks the mapping and registers on
     `IHostApplicationLifetime.ApplicationStarted`, where it creates the hosted session (container sinks,
     `RunMode.Embedded` in the `HostedSession`, no `SynchronizationContext`) and starts the `AttachServer`; `StopAsync`
     disposes the server (F18), then the session.
4. `Commandeer.Asp.TestHost` (new, `Microsoft.NET.Sdk`, net8.0 Exe, top-level program, references `Commandeer.Asp`,
   `IsPackable` false): `Count()`, `Fail()`; added to `Commandeer.sln` (`--in-root`) and `Commandeer.Ci.slnf`;
   `Commandeer.Asp.Tests` references it so it is built next to the tests (example 7 runs its apphost or
   `dotnet <dll>`).
5. `Commandeer.Asp.Tests`: test requests and handlers (`HostTestApp.cs`), a small kit (recording sink, recording
   logger factory, probe hosted service), `HostProcessTests`, `HostedAttachTests`, `HostMappingTests`,
   `TestHostProcessTests`; examples 2-13 test-first.
6. Docs (below), build, gate `-Linux`.

Deletes: nothing.

## Docs

- `docs/user-guide/hosting.md` (new): generic-host and ASP.NET apps: `AddCommandeer(...).AddAttach()`,
  `WithoutOwnArguments`, `MapAttach*` on the host, `RunOrProcessAsync(args)` with its codes and
  `Environment.ExitCode`, the pipe listening after `ApplicationStarted` and stopping with the host, sinks from the
  container, what `-p` does not start (hosted services, Kestrel) and that code before `RunOrProcessAsync` runs under
  `-p` too; no `HttpContext` in handlers. `docs/user-guide/README.md`: page row, `Commandeer.Asp` package row, the
  "Version" list without generic-host hosting. `attach.md` "Not yet" and `embedding.md` (the alias overload, sinks
  from the container) updated.
- `Commandeer.Console/README.md`: Asp row and status.
- `docs/commandeer-framework-design.md`: 6.1 ("sinks from the container wait for R4"), 6.11, section 8 (state), D25's
  "until R4" wording.
- `docs/commandeer-aspnet.md`: points 6 and 7 answered by R4's tests (names), the state line.
- `docs/commandeer-implementation-plan.md`: tick R4 at close.
- Root `README.md` and `CLAUDE.md`: `Commandeer.Asp` no longer "coming with R4".

## Manual check

```powershell
cd E:\repos\Guestline
dotnet build
dotnet test
pwsh scripts/night/nightctl.ps1 gate -Linux
dotnet run --project Commandeer.Asp.TestHost -- -p "Count()"; $LASTEXITCODE        # JSON line, 0
dotnet run --project Commandeer.Asp.TestHost -- -p "Fail()"; $LASTEXITCODE         # 1
```

The smoke script (plan section 8) is unaffected (the booking console does not change) and runs in `dotnet test`
(`SmokeScriptTests`).

## Notes

- Decided overnight: the "options overload of `AddCommandeer` for aliases" is
  `AddCommandeer(IReadOnlyDictionary<string, string> aliases, params Assembly[] assemblies)`, with no new options
  type, because the plan row only asks for an overload for aliases, H3's internal overload already takes that
  dictionary, and a new options type would be a public name the docs don't give (`.claude/autonomous.md`). The owner
  may prefer an options type when more settings join it.
- Decided overnight: `MapAttach<T>()`, `MapAttachQueries()` and `MapAttachAll()` on `IHost` come with R4, because
  "`-r` reaches the hosted pipe" needs a mapping and design 6.11/6.13 name them on `app` ("an extension on `IHost`,
  so it reads the same on a `WebApplication`"); R9 then adds `RequireAuthorization` to the builder they return.
- Decided overnight: the extension classes are `AttachServiceCollectionExtensions` (`AddAttach`) and
  `CommandeerHostExtensions` (on `IHost`), in namespace `Commandeer.Asp`, following `CommandeerAppExtensions`,
  `AttachExtensions` and `CommandeerServiceCollectionExtensions` (a holder name, not an API name a caller types).
- Decided overnight: `AddAttach` takes `Action<AttachOptions>? configure = null`, the same parameter as
  `EnableAttach` (D32's options), because the docs show `AddAttach()` and D32 sets options through `EnableAttach(o =>
  ...)`.
- Decided overnight: `RunOrProcessAsync` sets `Environment.ExitCode` on the `-p` and misuse branches only; without
  `-p` it runs the host and returns 0, leaving `Environment.ExitCode` to the app and the host, because D35's reason
  is "a top-level `await app.RunOrProcessAsync(args);` exits with `-p`'s code (0, 1, 2, 70, 64)".
- Decided overnight: a mapped type that is not a command throws in `RunOrProcessAsync` before either branch and in
  the hosted service's `StartAsync`, because D35 places R9's unknown-policy check there and Cmd checks the mapping
  "when the app is built" (bad declarations fail at startup).
- Decided overnight: the hosted session runs as `RunMode.Embedded` inside its `HostedSession` (no
  `SynchronizationContext`: lines run on the pool), because a host app is an embedded host (6.1) and the session
  hook record needs a mode; `RunMode` itself is not registered in the host's container (Out of scope).
- Decided overnight: a test host exe `Commandeer.Asp.TestHost` is added, because "a top-level
  `await app.RunOrProcessAsync(args);` exits with `-p`'s code" can only be seen in a real process and framework tests
  must not reference `samples/` (the weather web sample comes only with W1). It adds no package.
- Decided overnight: 14 rows in one M slice instead of a split, because each row is a "done when" item of the plan
  row or one of the two things H3 left for it; splitting would move promised items out of R4.
- For the owner: the generic host's default console logger writes to stdout, so in a `-p` run a handler's log lines
  land between the JSON lines. R4 leaves the app's logging alone; W3 or a later slice may want `-p` to route logging
  to stderr.
- For the owner: D28's `RunMode` is not registered in a host app's container (its container is built before
  `RunOrProcessAsync` runs). Say if a host app should get it (for example through `AddAttach()` with a value set by
  `RunOrProcessAsync`).
- Decided overnight: examples approved by the night run (`.claude/autonomous.md`).
- Decided overnight: example 1's tests live in `Commandeer.Asp.Tests` (`CommandeerServiceCollectionTests`), because the
  example aliases `Count`, which is the host test app's query, and Console's own tests have no `Count`.
- Decided overnight: a second `AddAttach()` on one container throws `InvalidOperationException`, as a second
  `AddCommandeer` does, because its options would otherwise be dropped or applied twice without a word.
- Decided overnight: `RunOrProcessAsync` on a host without `AddCommandeer` throws `InvalidOperationException` naming
  `services.AddCommandeer(assemblies)`, instead of the container's own missing-service message.
- Decided overnight: the hosted service's `StopAsync` waits for a running line only up to the host's shutdown
  token (its `ShutdownTimeout`), after the attach server's own stop wait; F18 keeps the line running either way.
- Implemented test-first in spirit, not strictly: the Asp code was written before examples 2-13's tests, and each
  test was then checked red by breaking the code it covers (no `Environment.ExitCode`, no container sinks, listening
  in `StartAsync` instead of on `ApplicationStarted`, no server stop) before restoring it.
- Manual check run overnight: `dotnet run --project Commandeer.Asp.TestHost -- -p "Count()"` gave the JSON line and
  0, `-p "Fail()"` gave 1; `nightctl gate -Linux` green.
- Closed overnight on 2026-12-15: gate green (0 warnings; Commandeer.Asp.Tests 23, Commandeer.Cmd.Tests 244,
  Commandeer.Console.Tests 151, ConsoleBookingAppTest 87 with the smoke script, the rest unchanged); the runner's
  gate adds `-Linux`.
- Review (night run), still true at close and filed as F19 in the fixes track:
  - `AttachHostedService.Listen` starts the server inside an `ApplicationStarted` callback, whose exceptions .NET 8
    only logs ("An error occurred starting the application"): an `IOException` from `AttachEndpoint.Listen` (F11's
    too-long Linux socket path) leaves the host running without a pipe, where a console app fails at start.
  - `AttachHostedService.StopAsync` throws `OperationCanceledException` when a remote line outlives
    `ShutdownTimeout`, so `host.RunAsync()` and `RunOrProcessAsync` throw on shutdown rather than return 0;
    hosting.md says only that the stop waits "up to its shutdown timeout", and no test covers it.
  - A `-p` run in a host without `AddAttach()` has no `ICaller` registered (`Caller.Register` runs only in
    `AddAttach`), while the console's `RunOrProcessAsync` always registers it (D32).
  - With `Commandeer:Attach:Enabled=false`, `Listen` still creates a session over the container's sinks, which get
    an exit outcome on stop although no pipe ran (harmless; example 11 does not check it).
  - Nit: `HostMappingTests.Mapping_a_non_command_fails_before_running` has a needless `await Task.Delay(100)`.
  - Nit: the internal helpers in `Commandeer.Asp.Tests/HostTestKit.cs` have no `///` docs (as `AttachTestKit.cs`;
    test projects generate no doc files).
- Review, no change needed: example 5 registers the console `TextSink` and the recording sink on one host rather than
  "the same host once more"; that still covers D29's replacement and the recording sink, so there is no gap.
- Review nit, left: the first paragraph of `CLAUDE.md` has one line of about 170 columns; it was already over 125
  before R4 and the style check passes.
