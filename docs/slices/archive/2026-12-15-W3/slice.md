# W3 `-r` and `-p` tests

Status: done
Plan row: | W3 `-r` and `-p` tests | Integration tests start the web app on a free port and drive it from outside. `-r "AddReading(Oslo, ...)"` followed by `GET /api/forecast` shows the reading. `-r "Requests()"` sees an in-memory counter that the HTTP calls changed. `-p "Cities()"` works with the app down and starts no web server, so the port stays free. Exit codes follow A3. The README shows the two-window commands. Decided before the M4 night run (design D35): a free port (`TcpListener` on 0, then released); the built apphost started with `--urls http://127.0.0.1:<port>` and `Weather__OpsRole` set to a group the test account has (Windows `BUILTIN\Users`, Linux its primary group name); ready when `GET /health` returns 200 (30 s at most); every `-r` passes `--pid <child pid>`; `-p "Cities()"` with the app stopped writes no "Now listening" and leaves the port free to bind. | M | W2, R2 | the integration tests pass on Windows and Linux; manual check with the README's commands; a role nobody has refuses `AddReading` with `Forbidden` and 1; the tests also pass in `nightctl gate -Linux`. |

## Goal

A developer of the weather web sample sees, in tests that run the built `WeatherWeb` as real processes on both CI jobs,
that a second process questions the running web app with `-r` (a reading it adds shows in the next
`GET /api/forecast`, `Requests()` sees the counter the HTTP calls changed, a role nobody has refuses `AddReading`) and
that `-p` runs a line with the app stopped without starting a web server, with A3's exit codes throughout; and the
Weather README gives the two-window commands to do the same by hand.

## Out of scope

- `MapWatch<ReadingAdded>()` and `-r --watch`: R7 (M9), with events (C6), design D35.
- The chart page in a browser (W2's rows 11 and 12) and an IIS pool driven with `--app-account`: the owner's manual
  checks (D35), not tests here.
- `-r` against the app under another account (`--app-account`): R11's tests already cover it with the framework's own
  test host; W3 runs the web app as the test's own account only.
- `-r` alone (the interactive prompt) against the web app, and picking between two running web apps without `--pid`:
  covered for the booking console by S6/F17; W3 always passes `--pid`.
- Any change to the framework projects (`Commandeer.*`), to `WeatherSample` or to `WeatherWeb`'s `Program.cs`: W3 adds
  tests and docs only. If a test shows a framework bug, that is a finding for a fix slice, not a change here.
- A shared helper project for the process wrappers across sample test projects: the test projects do not reference each
  other (as F17's `ClientProcess` says), so W3 has its own copy of the stream reader.

## Segment and rules

Segment: samples (`samples/Weather/WeatherWebTest`, `samples/Weather/README.md`). No framework project changes, no
`WeatherWeb` code change, no new NuGet package.

- Framework tests do not reference `samples/` (unchanged: only the sample's own test project is touched).
- Exit codes are A3's (design D27): 0 success, 1 a failed result (`Forbidden` and `NotFound` included), 2 a line that
  does not parse, 70 unexpected (no instance with that pid).
- Every `-r` passes `--pid <child pid>` (lesson "Pipe names are machine-wide", D35); the web app is the built apphost
  (`WeatherWeb.exe` on Windows, `WeatherWeb` on Linux) from the test output folder, working folder that folder, so it
  reads the copied `appsettings.json`.
- Readiness is `GET /health` returning 200 within 30 s (D35), never a fixed delay or "Now listening" on stdout.
- Every started process is killed on dispose (with its tree), so a failed test never leaves a web app holding the
  build output (lesson "A running sample locks the build").
- No `[Platform]` attribute: every test runs on both CI jobs and in `nightctl gate -Linux` (D35).
- Narrowest access, `///` docs on every type and member, classes sealed (as W1, W2).

## Examples

Tests are in `samples/Weather/WeatherWebTest/WeatherWebProcessTests.cs`. "The app" is the built `WeatherWeb` apphost
started by `WeatherWebProcess.StartAsync(opsRole)` with `--urls http://127.0.0.1:<free port>` and
`Weather__OpsRole=<opsRole>` (by default the test account's group, `Remote.GroupOfTheTestAccount()`), ready when
`GET /health` is 200. "`-r`" and "`-p`" are the same apphost run as a second process by `Cli.RunAsync(args)`, which
returns the exit code, stdout and stderr. "Today 12:00" is the local date of the machine (the app and the test share
it).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a free port from `TcpListener` on 0, then released | `WeatherWebProcess.StartAsync()` | `GET /health` answers 200 `Healthy` within 30 s on that port; disposing it ends the process | `WeatherWebProcessTests.Started_app_answers_health_on_its_free_port` | [x] |
| 2 | the app | `-r "Cities()" --pid <app pid>` | 0; stdout is one JSON reply whose `value` contains `Oslo` | `WeatherWebProcessTests.R_runs_a_query_in_the_running_app` | [x] |
| 3 | the app; two `GET /api/cities` sent over HTTP | `-r "Requests()" --pid <app pid>` | 0; the reply's `value` is 2: the counter the HTTP calls changed, in the running process | `WeatherWebProcessTests.R_sees_the_counter_the_http_calls_changed` | [x] |
| 4 | the app (its `Ops` role a group the test account has) | `-r "AddReading(Oslo, <today>T12:00, -4, 0, 100)" --pid <app pid>`, then `GET /api/forecast?city=Oslo&days=1` | 0; the forecast's hour at today 12:00 has `temperatureC` -4, `rainMm` 0, `cloudCoverPercent` 100 | `WeatherWebProcessTests.Reading_added_with_r_shows_in_the_next_forecast` | [x] |
| 5 | the app started with `Weather__OpsRole` a role nobody has (`a-role-nobody-has-<guid>`) | the same `-r "AddReading(...)"`, then `GET /api/forecast?city=Oslo&days=1` | 1; the reply's `error.code` is `Forbidden`; the forecast's 12:00 hour is unchanged from before the line | `WeatherWebProcessTests.AddReading_without_the_Ops_role_is_forbidden` | [x] |
| 6 | the app | `-r "Forecast(Atlantis, 1)" --pid <app pid>` | 1; the reply's `error.code` is `NotFound` | `WeatherWebProcessTests.R_failed_result_exits_1` | [x] |
| 7 | the app | `-r "Forecast(Oslo" --pid <app pid>` | 2: the line does not parse; the app keeps running (`GET /health` still 200) | `WeatherWebProcessTests.R_parse_error_exits_2` | [x] |
| 8 | the app started, then disposed (its process ended) | `-r "Cities()" --pid <its old pid>` | 70; stderr says `No WeatherWeb with pid <pid> accepts -r.` | `WeatherWebProcessTests.R_without_a_running_app_exits_70` | [x] |
| 9 | no app running; a free port | `-p "Cities()" --urls http://127.0.0.1:<port>` | 0; stdout has a JSON reply whose `value` contains `Oslo` and no `Now listening`; afterwards a `TcpListener` binds that port | `WeatherWebProcessTests.P_runs_with_the_app_stopped_and_starts_no_web_server` | [x] |
| 10 | no app running | `-p "Forecast(Atlantis, 1)"` | 1, as A3 for `-p` | `WeatherWebProcessTests.P_failed_result_exits_1` | [x] |
| 11 | by hand: the README's "From another window" commands as written, on Windows (PowerShell) | run them in two terminals | the replies and exit codes the README says | (by hand) | [ ] |

## Approach

1. `samples/Weather/WeatherWebTest/WeatherWebProcess.cs` (internal sealed, `IAsyncDisposable`): `FreePort()`
   (`TcpListener` on `IPAddress.Loopback`, port 0, read, stop); `StartAsync(string? opsRole = null)` starts the apphost
   from `TestContext.CurrentContext.TestDirectory` with `--urls http://127.0.0.1:<port>`, `Weather__OpsRole`, its
   stdout and stderr read as they come (the `\r\n` reader of `ClientProcess`, copied), stdin closed; polls
   `GET /health` every 100 ms until 200 (30 s, then a `TimeoutException` with the output; also when the process ended
   first). Exposes `Id`, `Port`, an `HttpClient Http` on the base address, `Output`, `Error`. `DisposeAsync` kills
   the tree if it runs and waits for the exit. When the environment has no `DOTNET_ROOT` (on any OS), the start sets
   it to the folder of the runtime running the tests (derived from `typeof(object).Assembly.Location`), which is how
   an apphost finds a user-local install, such as the Linux one under WSL; elsewhere it is harmless.
2. `samples/Weather/WeatherWebTest/Cli.cs` (internal static): `RunAsync(params string[] args)` runs the same apphost
   with the args, stdin closed, waits up to 60 s, returns `(int Code, string Out, string Error)`; a `-r` call site
   always adds `--pid`.
3. `samples/Weather/WeatherWebTest/WeatherWebProcessTests.cs`: rows 1–10, each with its own app (the counter in row 3
   must start at 0); the reply parsed with W1's `Remote.Reply` (the JSON line of stdout), the role from
   `Remote.GroupOfTheTestAccount()`.
4. Nothing is deleted; `WeatherWeb`'s code is unchanged.

## Docs

- `samples/Weather/README.md`, "The web app": a "From another window" part with the two-window commands as they run:
  window 1 starts the app with `Weather__OpsRole` set to a group the account has (PowerShell `$env:Weather__OpsRole =
  'BUILTIN\Users'`; bash `Weather__OpsRole=$(id -gn)`), window 2 goes to the build output and runs `-r "Requests()"`,
  `-r "AddReading(...)"`, a failing line and its exit code, and, once the app is stopped, `-p "Cities()"` and the
  70 of `-r`; the `WeatherWebTest` table row names the process tests. The existing `-p`/`-r` paragraphs are folded in,
  not repeated.
- `docs/commandeer-aspnet.md` section 4's closing paragraph: the process tests are W3's, done.
- `docs/commandeer-mvp-samples.md` 4.4: the integration test as written (`WeatherWebProcess`, `Cli`, `--pid`).
- `Commandeer.Console/README.md`: the samples' status says the weather web app is driven by `-r` and `-p` from real
  processes in tests (W3 done).
- No user-guide page changes: no framework behaviour changes.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate -Linux` (the plan row's "done when").
- Smoke script (plan section 8): unchanged, checked by `SmokeScriptTests`.
- Row 11 by hand: the README's two-window commands as written.

## Notes

- Decided overnight: the tests are in one class, `WeatherWebProcessTests`, with helpers `WeatherWebProcess` and `Cli`,
  because MVP samples 4.4 names `WeatherWebProcess.StartAsync()` and `Cli.RunAsync(...)` and W1/W2's classes already
  hold the in-process tests.
- Decided overnight: each test starts its own app (no shared fixture), because row 3 needs a counter at 0 and row 5 a
  different `Weather:OpsRole`; a start takes a few seconds, so the class stays at about ten starts.
- Decided overnight: the `-p` row also passes `--urls http://127.0.0.1:<port>`, so a web server, had it started, would
  have bound the very port the test then binds; together with "no `Now listening`" on stdout this is D35's check.
- Decided overnight: A3's codes are checked as 0 (rows 2–4, 9), 1 (rows 5, 6, 10), 2 (row 7) and 70 (row 8); 64 is
  left to R2, F16 and S6's tests, because W3's every `-r` passes a valid `--pid` (D35) and misuse is decided before
  anything app-specific runs.
- Open manual check (overnight): row 11, the README's two-window commands as written (the plan row's manual check).
  The implementing agent ran them once on Windows (window 1 as `dotnet run --no-build` in a hidden PowerShell with
  `Weather__OpsRole` set, stopped by killing it instead of Ctrl+C): `Requests()` 2 and 0, `AddReading` 0 and the
  12:00 hour -4/0/100, `Forecast(Atlantis, 1)` `NotFound` and 1, `Forecast(Oslo` 2, then `-p "Cities()"` 0 and
  `-r "Cities()"` 70. The owner's look in two real terminals is still open.
- Review (overnight), fixed at close: `Cli.RunAsync` now catches the `InvalidOperationException` of a kill that comes
  after the process ended, so the `TimeoutException` with its output is not hidden; row 4 first `Assume`s that the
  generated 12:00 hour differs from (-4, 0, 100), so the test cannot pass without the reading; Approach 1 now says
  `DOTNET_ROOT` is set on any OS when the environment has none, as the code does; the README's bash note names
  `curl` and `$(date +%F)` too; commandeer-aspnet.md marks the chart page "(done, W2)".
- Review (overnight), left as is: row 5's before == after cannot tell a refused line from one that changed nothing;
  its `Forbidden` and exit code 1 are what show the refusal. `Noon` is read again at each use, so a run that crosses
  local midnight would get different dates and fail in `Single()`; unlikely, and capturing it once per test would
  remove it.
