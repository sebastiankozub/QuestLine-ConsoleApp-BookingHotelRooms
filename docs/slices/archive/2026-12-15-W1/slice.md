# W1 Existing DI stack first

Status: done
Plan row: | W1 Existing DI stack first | `samples/Weather/WeatherWeb` is a minimal API written first as an ordinary app: its own `IWeatherStore` singleton, options, logging, a health check and `GET /api/cities`. Then `builder.Services.AddCommandeer(typeof(ForecastQuery).Assembly).AddAttach()` is added in a few lines (D1's `AddWeatherSample()` registers the generated store and keeps a store or clock the app registered first). Handlers get the app's own registrations, so the endpoints and the commands see the same store. Decided before the M4 night run (design D35): projects `samples/Weather/WeatherWeb` (`Microsoft.NET.Sdk.Web`, net8.0) and `WeatherWebTest`, in `Commandeer.sln` and `Commandeer.Ci.slnf`; `WeatherWebTest` may use `Microsoft.AspNetCore.Mvc.Testing` 8.0.0; launchSettings and the README use `http://localhost:5280`; the `Ops` policy is `RequireRole(WeatherOptions.OpsRole)` (`Weather:OpsRole`, default `ops`); no `MapWatch` or `--watch` until R7. | M | R4, D1 | `WebApplicationFactory` tests: the endpoint and `IDispatcher` resolve the same store instance; the app's own registrations (options, logging, store) are unchanged after `AddCommandeer`; `Ops` follows `Weather:OpsRole`; the sample maps `Forecast` openly and `AddReading` behind `RequireAuthorization("Ops")` (moved here from R9's "done when"); `WeatherWeb` references Commandeer only through `Commandeer.Asp` (moved here from N4's "done when"). |

## Goal

An ASP.NET developer sees, in the weather web sample, an ordinary minimal API (its own store, options, logging,
health check and `GET /api/cities`) gain Commandeer in a few lines: `AddCommandeer(...).AddAttach()`, the requests
mapped on the attach pipe (queries open, `AddReading` behind the app's own `Ops` policy) and
`await app.RunOrProcessAsync(args)`, with the handlers using the very singletons the endpoints use.

## Out of scope

- `GET /api/forecast`, the problem responses for a failed `Result`, `UseStaticFiles` and the Chart.js page: W2.
- Starting the built app as a real process on a free port, `-r` from another process, `-p "Cities()"` with the app
  stopped as a test, the run with a role nobody has as a process test: W3 (design D35). W1 checks `-p` by hand only.
- `MapWatch<ReadingAdded>()` and `-r --watch ReadingAdded`: R7 (M9), with events (C6), design D35.
- `--app-account` against an IIS pool or service account: R11 is done; the IIS check is the owner's manual check (D35).
- Signed-in callers with tokens (`-r --login`): R10.
- Any change to the framework projects (`Commandeer.*`): W1 is a sample only.

## Segment and rules

Segment: samples (`samples/Weather/WeatherWeb`, `samples/Weather/WeatherWebTest`), plus the solution files. No
framework project changes.

- `WeatherWeb` references Commandeer only through `Commandeer.Asp` (one Commandeer `ProjectReference`) and the weather
  library `WeatherSample`; no other packages (the Web SDK brings ASP.NET Core).
- `WeatherWebTest`: NUnit as the other sample tests, `Microsoft.AspNetCore.Mvc.Testing` 8.0.0 (D35), references
  `WeatherWeb`; it may reference `WeatherSample` for the request types.
- Both projects go into `Commandeer.sln` (under the `samples` solution folder, as every other weather project:
  `dotnet sln add --in-root`, then a `NestedProjects` line, lesson) and `Commandeer.Ci.slnf` (not Windows-only).
- Handlers return expected failures as a failed `Result` (D12); the app writes nothing to the console itself beyond
  ASP.NET's own logging.
- Narrowest access: `Program` stays internal and `WeatherWebTest` sees it through `InternalsVisibleTo`; request types
  that Commandeer must find stay as public as `AddCommandeer` needs. Every type and member has `///` docs.
- Every pipe test passes `--pid` of the test process (lesson "Pipe names are machine-wide"); every test runs on both CI
  jobs and in `nightctl gate -Linux` (D35).

## Examples

Tests are in `samples/Weather/WeatherWebTest`, on a `WebApplicationFactory<Program>` (TestServer, the app's real
`Program`, its hosted services started, so the attach pipe listens in the test process). Settings are given with
`WithWebHostBuilder(b => b.UseSetting(...))`. Pipe lines go through the public `CommandeerAttach.TryRunClientAsync`
with `-r "<line>" --pid <test pid>` (the test process's entry assembly names both the pipe and the client, so no
`AppName` is needed) and `Console.SetOut`/`SetError` redirected to writers for the reply; the code is
`Environment.ExitCode`, reset after each test. "A group the test account has" is `BUILTIN\Users` on Windows and the
account's primary group name on Linux (`id -gn`), as W3 will use (D35).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | the app with default settings | `GET /api/cities` | 200, a JSON array equal to `IWeatherStore.Cities` of the store resolved from the factory's services | `WeatherWebTests.Cities_endpoint_lists_the_store_cities` || [x] |
| 2 | the app | `GET /health` | 200, body `Healthy` | `WeatherWebTests.Health_check_is_healthy` || [x] |
| 3 | the app; the `IWeatherStore` resolved from the factory's services | dispatch `AddReadingCommand(Oslo, <today 12:00>, -4, 0, 100)` through `IDispatcher` from a scope; dispatch `CitiesQuery` | the reading shows in that store's `Forecast(Oslo, 1)`; `CitiesQuery`'s value equals `GET /api/cities`; the store instance resolved from a request scope, from a dispatcher scope and from the root is the same | `SharedServicesTests.Endpoint_and_dispatcher_share_the_store` || [x] |
| 4 | the app's own `RequestCounter` singleton, incremented by `GET /api/cities` | two `GET /api/cities`, then `RequestsQuery` through `IDispatcher` | value 2: the handler in the web app's assembly got the app's counter | `SharedServicesTests.Requests_query_sees_the_counter_the_endpoint_changed` || [x] |
| 5 | the service collection after `Program`'s registrations (captured in `ConfigureTestServices`) | inspect it | `IWeatherStore` (the generated store), `TimeProvider`, `RequestCounter` and `ILoggerFactory` each have exactly one registration, all singletons, the logger factory the host's `LoggerFactory`; `IOptions<WeatherOptions>` binds `Weather` (`UseSetting("Weather:OpsRole", "night-ops")` gives `night-ops`; nothing set gives `ops`) | `RegistrationTests.App_registrations_are_unchanged_by_AddCommandeer` || [x] |
| 6 | the app with nothing set, then with `Weather:OpsRole = night-ops` | the app's `IAuthorizationService.AuthorizeAsync(principal, "Ops")` for a principal with role `ops`, one with `night-ops` | default: `ops` passes, `night-ops` fails; with the setting: `night-ops` passes, `ops` fails | `OpsPolicyTests.Ops_policy_follows_Weather_OpsRole` || [x] |
| 7 | the app with `Weather:OpsRole` a role nobody has | `-r "Forecast(Oslo, 1)"`, `-r "Cities()"`, `-r "Requests()"` | each 0 with its value on stdout (`Forecast`'s city `Oslo` and 24 hours): queries are mapped openly | `AttachMappingTests.Queries_are_open_to_any_caller` || [x] |
| 8 | the app with `Weather:OpsRole` a role nobody has | `-r "AddReading(Oslo, <today>T12:00, -4, 0, 100)"` | 1, stdout's JSON error code `Forbidden`; the store's Oslo forecast unchanged | `AttachMappingTests.AddReading_is_refused_without_the_Ops_role` || [x] |
| 9 | the app with `Weather:OpsRole` a group the test account has | the same `-r "AddReading(...)"` | 0; the reading shows in the store's Oslo forecast | `AttachMappingTests.AddReading_runs_for_a_caller_with_the_Ops_role` || [x] |
| 10 | `samples/Weather/WeatherWeb/WeatherWeb.csproj`, found by walking up from the test folder | read its `ProjectReference` items | the only `Commandeer.*` reference is `Commandeer.Asp`; the other is `WeatherSample` | `ProjectReferenceTests.WeatherWeb_references_Commandeer_only_through_Asp` || [x] |
| 11 | by hand: the app stopped | `dotnet run --project samples/Weather/WeatherWeb --no-launch-profile -- -p "Cities()"` | the cities as JSON, exit 0, no "Now listening" line | (by hand) || [x] |
| 12 | by hand: `dotnet run --project samples/Weather/WeatherWeb` (launch profile, `http://localhost:5280`) | `curl http://localhost:5280/api/cities` twice, `curl http://localhost:5280/health`, then the built `WeatherWeb -r "Requests()"` | the cities, `Healthy`, then `2` and exit 0 | (by hand) || [x] |

## Approach

1. `samples/Weather/WeatherWeb/WeatherWeb.csproj`: `Microsoft.NET.Sdk.Web`, net8.0, nullable and implicit usings,
   `GenerateDocumentationFile`, `ProjectReference` to `Commandeer.Asp` and `WeatherSample`, `InternalsVisibleTo`
   `WeatherWebTest`.
2. `samples/Weather/WeatherWeb/WeatherOptions.cs` (`OpsRole`, default `ops`, section `Weather`),
   `RequestCounter.cs` (thread-safe `Increment`/`Value`), `Requests.cs` (`RequestsQuery : IQuery<int>`,
   `Requests()`, and its handler on `RequestCounter`).
3. `samples/Weather/WeatherWeb/Program.cs`, as MVP samples 4.1 without `/api/forecast`, `MapWatch` and
   `UseStaticFiles`: `TryRunClientAsync`, `CreateBuilder(CommandeerAttach.WithoutOwnArguments(args))`, the app's own
   block (`AddWeatherSample()`, `RequestCounter`, `WeatherOptions`, `AddHealthChecks()`, `AddAuthorization` with the
   `Ops` policy taking its role from `WeatherOptions`, so a setting from configuration or the factory applies), then
   `AddCommandeer(typeof(ForecastQuery).Assembly, typeof(Program).Assembly).AddAttach()`; `GET /api/cities` (counts
   the request, returns the store's cities), `MapHealthChecks("/health")`, `MapAttachQueries()`,
   `MapAttach<AddReadingCommand>().RequireAuthorization("Ops")`, `await app.RunOrProcessAsync(args)`.
4. `samples/Weather/WeatherWeb/appsettings.json` (logging, `Weather:OpsRole` `ops`) and
   `Properties/launchSettings.json` (one profile, `http://localhost:5280`).
5. `samples/Weather/WeatherWebTest/WeatherWebTest.csproj` (NUnit packages as `WeatherSampleTest`,
   `Microsoft.AspNetCore.Mvc.Testing` 8.0.0, references `WeatherWeb`), a small factory helper (settings, the pipe
   client with redirected console, the group the test account has), and the test classes of the examples.
6. `Commandeer.sln` and `Commandeer.Ci.slnf`: both projects (`samples` solution folder in the sln).
7. Nothing is deleted.

## Docs

- `samples/Weather/README.md`: a WeatherWeb section: what the app is, the three Commandeer lines, `http://localhost:5280`,
  `-p "Cities()"`, `-r "Requests()"`, `-r "AddReading(...)"` needing the `Ops` role (`Weather:OpsRole`).
- `Commandeer.Console/README.md`: the samples' status names the weather web app (W1 in, chart page W2).
- `docs/commandeer-aspnet.md`: the line saying the weather web sample follows R4's answers points to the sample.
- No user-guide page changes: no framework behaviour changes.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate -Linux` (the pipe tests run on Linux too).
- Smoke script (plan section 8): unchanged, checked by `SmokeScriptTests`.
- Rows 11 and 12 by hand.

## Notes

- Decided overnight: `RequestCounter` and `Requests()` (MVP samples 4.1) are part of W1 and `GET /api/cities` counts
  requests (W2 will count `/api/forecast` too), because they are the app's own singleton reached by a handler in the
  web app's assembly, which is the plan row's "handlers get the app's own registrations", and W3's `-r "Requests()"`
  needs them.
- Decided overnight: the pipe tests run the public `CommandeerAttach.TryRunClientAsync` in the test process against the
  `WebApplicationFactory` host (both named after the test host's entry assembly, `--pid` of the test process), because
  a sample test may not use Cmd's internals and a separate client process would name another pipe; W3 tests the real
  processes (design D35).
- Decided overnight: the `Ops` policy reads its role through `WeatherOptions`, so a setting given to the factory
  applies, because D35 makes the role configurable precisely so tests can name a group their account has.
- Decided overnight: both projects are nested under the `samples` solution folder, because `Commandeer.sln` has no
  Weather solution folder and every other weather project (`WeatherSample`, `WeatherDesktop`, their tests) sits there.
- Decided overnight: a test that needs two apps (rows 5 and 6) builds them one after the other, because both would
  listen on this process's pipe name and the second would fail to start (`--pid` names one instance per process).
- Row 10 passed when first run: the project file was written with its references before the test (Approach 1).
- Rows 11 and 12 were run overnight on Windows: `-p "Cities()"` printed the five cities with exit 0 and no "Now
  listening" line; with the launch profile, two `curl /api/cities`, `curl /health` (`Healthy`), then
  `WeatherWeb.exe -r "Requests()"` gave `2` and exit 0, and `-r "AddReading(...)"` with the default role gave
  `Forbidden` and exit 1.
- Open manual check (overnight): rows 11 and 12 on Linux (`dotnet run`, `curl`, `./WeatherWeb -r "Requests()"`).
- `nightctl gate -Linux` was run overnight and is green: `WeatherWebTest` passed 10 of 10 in WSL's Ubuntu too, so row 9
  there relies on the caller's primary group (`id -gn`) as a role, as D35 says.
- At close: the review found no blocking issue. Rows 1 to 10 each check what this file says; `docs/commandeer-aspnet.md`
  now names the README's "The web app" section as it is written; `using Commandeer.Console;` in `Program.cs` stays,
  because `AddCommandeer` lives there.
- Known and not blocking (test code only): rows 3, 8 and 9 read the local date twice (`Noon()` and the store), so a run
  that crosses midnight between the two reads could fail now and then; and if `Remote.RunAsync`'s
  `WaitAsync(Patience)` times out, the client task may still write to a disposed `StringWriter`, which only matters
  once a test has already failed.
