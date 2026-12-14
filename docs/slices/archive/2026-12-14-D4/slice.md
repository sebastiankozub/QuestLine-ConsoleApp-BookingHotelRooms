# D4 Driven from a terminal

Status: done
Plan row: | D4 Driven from a terminal | The desktop app turns on attach with `AddReading` allowed. `WeatherDesktop.exe -r "Forecast(Bergen, 5)"` redraws the running app's chart, and `-r "AddReading(...)"` changes the next forecast. Decided before the M3 night run (design D26, D30, D33): `Program.Main` starts with `TryRunClientAsync(args)` before any form exists (the client attaches to the parent console, which Cmd does for WinExe apps); the form maps everything (`MapAttachAll()`, no extra check: the pipe admits only the app's account); remote lines run on the UI thread through the captured context; the README shows `WeatherDesktop.exe -r "..." \| Out-Host` so the shell waits and sets the exit code. | S | D2, R3 | manual check with two windows, written down in the sample README; it includes R3's open manual check: `WeatherDesktop.exe -r \| Out-Host` opens the prompt in that terminal, reads its lines (`CONIN$`) and `Exit()` returns to PowerShell. |

## Goal

A user with the weather desktop window open types `WeatherDesktop.exe -r "Forecast(Bergen, 5)" | Out-Host` (or
`-r "AddReading(...)"`, or `-r` alone for a prompt) in a terminal and the running window redraws its chart and logs
the line, while the terminal prints the JSON reply and sets `$LASTEXITCODE`.

## Out of scope

- `-r --watch ReadingAdded` and `app.MapWatchAll()` (MVP samples 3.1 and 3.3 show them): **R7**. There is no
  `ReadingAdded` event yet either.
- Any change to the `-r` client, the pipe or `ParentConsole` (all in `Commandeer.Cmd` since R1 to R3, R8). Known
  leftovers there, such as `ParentConsole` attaching when only stdin is missing: **F13**.
- A check on the desktop's mappings (`Require(...)`, R9's `RequireAuthorization`): D32 and D33 decided the desktop
  maps everything with no extra check.
- Closing the window from the terminal: a remote `Exit()` ends that client only (D31).
- The weather web app and its `-r`: **W1 to W3**.
- Showing a remote line in the form's text box, or any other new UI: the form already logs and draws every
  outcome its event output sees.

## Segment and rules

Segment: the weather desktop sample only (`samples/Weather/WeatherDesktop`, `WeatherDesktopTest`, the sample
README). No change to `Commandeer.*` projects or `WeatherSample`.

- `Program.Main` is D26's shape for a WinForms app (MVP samples 3.1): the client line first, before
  `ApplicationConfiguration.Initialize()` and before any form, so `-r` builds nothing of the app.
- Everything is mapped with `app.MapAttachAll()` and no `Require` (D32, D33): the pipe's ACL admits only the app's
  own account (D30).
- Remote lines run on the context captured when the session was built, the form's UI thread (D30), so the form's
  `Show` runs for them as for a typed line; a remote `Exit()` never closes the window (D31).
- Persistence and display stay in the app; the framework never writes to the console itself. Framework tests do
  not reference `samples/`.
- Every public and internal member gets `///` docs; new seams in the sample are `internal` and classes `sealed`
  (or `static`).
- OS-specific: `WeatherDesktop` and its tests are `net8.0-windows`, built and tested by the Windows CI job only
  (D33), not by `Commandeer.Ci.slnf`.

## Examples

Tests in `samples/Weather/WeatherDesktopTest`, class `DrivenFromTerminalTests`. The running app is the test process
itself: the session is built in the test from `WeatherDesktopApp.Create(args)` (the same builder the form uses),
with a fixed clock registered after it, `EnableAttach(o => o.AppName = "WeatherDesktop")` so its pipe has the name
the client looks for, and the event output's `Written` outcomes collected in a list. The client is the built
`WeatherDesktop.dll` run as a real process (`dotnet WeatherDesktop.dll -r ... --pid <test process id>`, stdout and
stderr redirected, a timeout and a kill in `finally`), so no window ever opens in CI.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | no instance needed | a real process `WeatherDesktop -r --continue` | exit 64, stderr names `--continue`, the process ends without opening a window: the client line comes before any form | `DrivenFromTerminalTests.Client_line_runs_before_any_form_exists` | [x] |
| 2 | the session built from `WeatherDesktopApp.Create` with attach on | `-r "Forecast(Bergen, 5)" --pid <pid>` | the client exits 0 with one JSON line on stdout, `"kind":"result"` and the line `Forecast(Bergen, 5)`; the event output saw one outcome for it, and `ForecastChartModel.TryFrom` gives a model for Bergen with 5 × 24 hours (what the form draws) | `DrivenFromTerminalTests.Remote_forecast_reaches_the_chart` | [x] |
| 3 | as row 2, fixed clock on 2027-01-10 | `-r "AddReading(Bergen, 2027-01-10T12:00, 3.5, 0.2, 80)" -r "Forecast(Bergen, 1)" --pid <pid>` | exit 0, two JSON lines; the forecast the event output saw has 3.5 °C, 0.2 mm and 80 % at 12:00: `AddReading` is reachable and changes the next forecast | `DrivenFromTerminalTests.Remote_reading_changes_the_next_forecast` | [x] |
| 4 | as row 2 | `-r "Forecast(Atlantis, 3)" --pid <pid>` | exit 1, the JSON reply's error code is `NotFound`; the event output saw a failed outcome and `ForecastChartModel.TryFrom` gives null (the chart is kept) | `DrivenFromTerminalTests.Remote_failure_keeps_the_chart` | [x] |
| 5 | as row 2 | `-r "Help()" --pid <pid>` | exit 0; the reply lists `Forecast`, `Cities` and `AddReading`: everything is mapped | `DrivenFromTerminalTests.Help_lists_every_weather_command` | [x] |
| 6 | as row 2 | `-r "Exit()" --pid <pid>` | exit 0; the session is not closed and the event output saw no `Exit` outcome, so the window would stay open | `DrivenFromTerminalTests.Remote_exit_leaves_the_app_running` | [x] |
| 7 | the window open (`dotnet run --project samples/Weather/WeatherDesktop`) | in a terminal, from the build output, `.\WeatherDesktop.exe -r "Forecast(Bergen, 5)" \| Out-Host; $LASTEXITCODE` | the JSON reply and `0` in the terminal; the window's chart redraws Bergen for five days and the log shows the line | by hand (two windows) | [ ] |
| 8 | as row 7 | `.\WeatherDesktop.exe -r "AddReading(Bergen, <today>T12:00, 3.5, 0.2, 80)" \| Out-Host`, then `Forecast(Bergen, 1)` typed in the window | the chart shows 3.5 °C, 0.2 mm and 80 % at 12:00 | by hand | [ ] |
| 9 | as row 7 | `.\WeatherDesktop.exe -r \| Out-Host`, then `Help()`, `Forecast(Oslo, 3)`, `Forecast(Atlantis, 3)`, `Exit()` (R3's open manual check, row 11) | the prompt `WeatherDesktop[<pid>]> ` in that terminal, its lines read there (`CONIN$`), a JSON reply per line, the chart redraws for Oslo and keeps it for Atlantis, and `Exit()` returns to PowerShell with the window still open | by hand | [ ] |
| 10 | the window closed | `.\WeatherDesktop.exe -r "Cities()" \| Out-Host; $LASTEXITCODE` | the no-instance message and 70 | by hand | [ ] |
| 11 | the sample README | read as written | its "Driven from a terminal" part shows rows 7 to 10 (`\| Out-Host` and why, `-r` alone, `--pid`, `Exit()` leaves the window open, same user only) and each command runs as written from the folder it names | by hand | [ ] |

## Approach

1. `samples/Weather/WeatherDesktop/WeatherDesktop.csproj`: add a project reference to
   `Commandeer.Cmd/Commandeer.Cmd.csproj`.
2. `samples/Weather/WeatherDesktop/WeatherDesktopApp.cs` (new, `internal static`): `Create(string[] args)` builds the
   `CommandeerApp` the form runs: `AddWeatherSample()`, `EnableAttach()`, `MapAttachAll()`, `AddEventOutput()`;
   returns the app and its `EventSink` so the form (and the tests) subscribe to `Written`.
3. `samples/Weather/WeatherDesktop/ForecastForm.cs`: `BuildSessionAsync` uses `WeatherDesktopApp.Create(args)`; the
   rest of the form stays as it is (`Show` already handles outcomes on the UI thread and closes only on a local
   `Exit()`).
4. `samples/Weather/WeatherDesktop/Program.cs`: `private static int Main(string[] args)` starting with
   `if (CommandeerAttach.TryRunClientAsync(args).GetAwaiter().GetResult()) return Environment.ExitCode;`, then the
   window as today, `return 0`.
5. `samples/Weather/WeatherDesktopTest/DrivenFromTerminalTests.cs` (new) and a small process helper (like
   `ConsoleBookingAppTest/AppProcess.cs`, written for this project: tests do not reference other samples' tests):
   rows 1 to 6 test-first. Check that `WeatherDesktop.dll` and its `.runtimeconfig.json` are in the test output
   (else run it from `WeatherDesktop`'s own output folder). A fixed clock as in `WeatherSampleTest/Fakes.cs`,
   registered after `Create` (last registration wins); no new package.
6. `samples/Weather/README.md`: a "Driven from a terminal" part under "The desktop app" (row 11).

Nothing is deleted.

## Docs

- `samples/Weather/README.md` (step 6).
- `docs/user-guide/attach.md` already shows `WeatherDesktop.exe -r ... | Out-Host` for WinExe apps; check that it
  still reads true, change nothing else (no public framework behaviour changes).
- No change to `Commandeer.Console/README.md`, the design doc or the CQRS doc; ticking D4 and the M3 row, and the
  README status line, are `slice-close`'s.

## Manual check

- `dotnet build`, `dotnet test` (0 warnings), the Windows gate (`pwsh scripts/night/nightctl.ps1 gate`).
- Close any running `WeatherDesktop` before building (lessons: a running sample locks its `bin`).
- Rows 7 to 10 with two windows; row 11 by reading the README against them.

## Notes

- Decided overnight: `Main` stays synchronous with `[STAThread]` and calls
  `TryRunClientAsync(args).GetAwaiter().GetResult()`, because MVP samples 3.1 shows that form and an `async Main`
  would leave the STA thread at its first await before the form runs; no form or `SynchronizationContext` exists yet,
  so blocking cannot deadlock.
- Decided overnight: the desktop keeps the default `AppName` (the entry assembly, `WeatherDesktop`), because D32
  gives no other name; the tests set `AppName = "WeatherDesktop"` on the session they build, since in the test
  process the entry assembly is the test host.
- Decided overnight: the running app in rows 2 to 6 is the session built in the test process, not a second real
  `WeatherDesktop` process, because that would open a window on the CI runner; the client is the real built exe, so
  `Main`'s client line and argument handling are tested as S6 tested the booking console's (D33).
- Examples approved overnight (night run, .claude/autonomous.md): they follow the plan row, design D26, D30, D31,
  D32 and D33, MVP samples 3.1 and 3.3, and the slice rules. 11 rows, five by hand (rows 7 to 11), within the S
  size since the by-hand rows are R3's and the plan row's two-window check.
- Rows 3 to 6 passed as soon as they were written: `WeatherDesktopApp.Create` (row 2's green) already maps everything.
  Checked that they test the mapping: with `MapAttachQueries()` in place of `MapAttachAll()`, rows 3 and 5 fail.
- Checked overnight with the real window (Git Bash, which waits for a WinExe): `WeatherDesktop.exe -r` sent
  `Forecast(Bergen, 5)` (exit 0), `AddReading(Bergen, <today>T12:00, 3.5, 0.2, 80)` (exit 0), `Forecast(Atlantis, 3)`
  (exit 1, `NotFound`), `Exit()` (exit 0) and then `Help()` (exit 0: the window still ran); once it was closed,
  `-r "Cities()"` wrote the no-instance message and exited 70. Not seen: the chart and the log.
- Open manual check (overnight): row 7, in PowerShell, `.\WeatherDesktop.exe -r "Forecast(Bergen, 5)" | Out-Host; $LASTEXITCODE`
  prints the reply and `0`, and the window's chart redraws Bergen for five days with the line in its log.
- Open manual check (overnight): row 8, the reading sent with the README's `AddReading(...)` command shows 3.5 °C,
  0.2 mm and 80 % at 12:00 after `Forecast(Bergen, 1)` is typed in the window.
- Open manual check (overnight): row 9 (with R3's row 11), `.\WeatherDesktop.exe -r | Out-Host` opens the prompt
  `WeatherDesktop[<pid>]> ` in that terminal, reads its lines there (`CONIN$`), redraws for Oslo, keeps Oslo for
  Atlantis, and `Exit()` returns to PowerShell with the window still open.
- Open manual check (overnight): row 10 in PowerShell, `-r "Cities()" | Out-Host; $LASTEXITCODE` with the window
  closed gives the no-instance message and 70.
- Open manual check (overnight): row 11, the sample README's "Driven from a terminal" part, each command run as
  written from `samples/Weather/WeatherDesktop/bin/Debug/net8.0-windows`.
- Closed overnight (2026-12-14): the gate is green with 0 warnings (Architecture 16, Cqrs.Abstractions 25,
  WeatherSample 29, WeatherDesktop 18, BookingApp 4, Console 151, ConsoleBookingApp 82 with the smoke script,
  Cmd 149). Rows 7 to 11 stay open as the manual checks above; the slice closes with them open, as
  `.claude/autonomous.md` allows.
- Review (overnight), checked and correct: `Main` runs the client before `ApplicationConfiguration.Initialize()`
  and returns `Environment.ExitCode`, which `TryRunClientAsync` sets; the tests' second `EnableAttach` adds to the
  setup from `Create`; the event output is written before the server writes the reply, so reading it right after
  the client exits does not race; `CommandeerApp` captures `SynchronizationContext.Current` before its first await,
  so the form's `OnLoad` path captures the UI context; the README's exit codes match `ExitCodes`; forecast days
  start at local midnight, so row 8's reading shows after `Forecast(Bergen, 1)`. Scope, approach steps 1 to 6 and
  the conventions hold; `docs/user-guide/attach.md` still reads true.
- Review (overnight): row 6 (`Remote_exit_leaves_the_app_running`) passes almost by construction, since the attach
  server intercepts a remote `Exit()` before the session; it guards against a framework regression, not the
  desktop's own code.
- Review (overnight): the automated tests build the session with no `SynchronizationContext`, so remote lines run on
  the thread pool there; only rows 7 to 9 check that remote lines reach the form's UI thread and redraw the chart.
  Likewise the tests start `dotnet WeatherDesktop.dll`, a console process, so the WinExe parent-console attach is
  checked only by hand.
- Review nit (overnight): `ForecastForm.BuildSessionAsync`'s "built on the UI thread" holds because `StartSession`
  runs synchronously from `OnLoad` and the framework captures the context before any await.
- Review nit (overnight): `WeatherDesktopTest/Clock.cs` holds `FakeTimeProvider` as well as `Clock`, both copied from
  `WeatherSampleTest/Fakes.cs` on purpose (tests do not reference other test projects); the file name hides
  `FakeTimeProvider`. The public `SetUp`/`TearDown` in `DrivenFromTerminalTests` have no `///` docs, as in the
  booking sample's `SmokeScriptTests`.
- Fixed at close (review nits): `ClientProcess` now keeps the raw output and turns `\r\n` into `\n` when `Output`
  or `Error` is read, so a line ending split across two reads is handled and the buffer is not rescanned per chunk;
  the sample README's long lines about `WeatherDesktopApp.Create` and the remote `Exit()` are re-wrapped.
