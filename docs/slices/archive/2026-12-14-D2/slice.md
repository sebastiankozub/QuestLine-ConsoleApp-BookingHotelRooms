# D2 Desktop shell and chart

Status: done
Plan row: | D2 Desktop shell and chart | `samples/Weather/WeatherDesktop` (net8.0-windows): a text box with Enter and a Run button, the session from `app.BuildSessionAsync()`, a log list of outcomes with errors shown inline, and auto-complete from `Commands`. A chart control subscribed to the event sink: when an outcome's value is a `WeatherForecast`, it draws temperature as a line (°C, left axis), rain as bars (mm, right axis) and cloud cover as a shaded area (%); other values go to the log. The series are built by a plain `ForecastChartModel`, so they can be tested without UI. The chart library (ScottPlot.WinForms, MIT, or GDI+ drawing) is chosen in the slice. Built on Windows only, not in the Linux CI. D3 merged in (2026-12-14): the shell alone does not reach M2's check, and most of the slice is UI checked by hand, so the L size is accepted. | L | H3, D1 | `ForecastChartModel` tests; manual on Windows: `Forecast(Oslo, 3)` draws three days, an unknown city shows the error in the log without clearing the chart; the session behaviour it relies on is covered by H3's tests. |

## Goal

A user of the weather desktop app types `Forecast(Oslo, 3)` in a text box and sees three days of
temperature, rain and cloud cover drawn as a chart, with every outcome (and every error) listed in a log
beside it: the M2 check, the session hosted inside a WinForms app with a typed result drawn by another control.

## Out of scope

- Driving the running window from a terminal with `-r`, and `EnableAttach`/`MapAttachAll`/`MapWatchAll` in
  the form: D4 (needs R3). The form in MVP samples 3.1 keeps those lines tagged D4.
- Building or testing the desktop app on Linux: CI builds a solution filter without it (decided below).
- A chart in the browser: W2 (Chart.js), which draws the same three series from the same handler.
- Any framework change. If the form needs something `Commandeer.Console` lacks, it is a finding for a
  framework slice, not code here.
- Polished UI (themes, layout persistence, localisation). The window is a working demo, not a product.

## Segment and rules

Sample track (3.5.2). Touches no framework project.

- Samples are not the framework: nothing in `Commandeer.*` changes, and framework tests do not reference `samples/`.
- The framework never writes to the console or the UI itself: the form draws and logs from the
  `EventSink.Written` outcomes it receives (H3), on the UI thread (the caller's context).
- Handlers return expected failures as a failed `Result` (D12): an unknown city or `days` out of range
  arrives as a failed outcome and is shown in the log, never as an exception dialog.
- ScottPlot is referenced by `WeatherDesktop` only (plan risks: chart libraries stay in samples).
- Decisions taken for this slice (2026-12-14):
  - **Chart library: ScottPlot.WinForms 5** (MIT): a line, bars on a right axis and a filled area are built in.
  - **Projects:** `WeatherDesktop` and `WeatherDesktopTest` are both net8.0-windows. CI on Ubuntu restores,
    builds and tests a solution filter `Commandeer.Ci.slnf` that leaves them out; on Windows, `dotnet build`
    and `dotnet test` at the root still cover everything.

## Examples

`ForecastChartModel` gains `City` (the chart title) and `TryFrom(SessionOutcome)`, which decides what the
chart shows; `OutcomeLog` and `Completions` are plain static classes so the log text and the auto-complete
list are tested without a form. All three live in `WeatherDesktop` and are tested in `WeatherDesktopTest`.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a one-day Oslo forecast (24 hours) | `ForecastChartModel.From(forecast)` | `Times` has the 24 hour times in order, and `City` is `Oslo` | `ForecastChartModelTests.From_KeepsEveryHourInOrder` | [x] |
| 2 | a forecast with known values per hour | `From` | `TemperatureC`, `RainMm` and `CloudCoverPercent` equal the hours' values, index by index | `ForecastChartModelTests.From_CopiesEachSeries` | [x] |
| 3 | a forecast with no hours | `From` | four empty series, no exception | `ForecastChartModelTests.From_NoHours_GivesEmptySeries` | [x] |
| 4 | `null` | `From(null!)` | `ArgumentNullException` | `ForecastChartModelTests.From_Null_Throws` | [x] |
| 5 | a successful outcome whose value is a `WeatherForecast` | `ForecastChartModel.TryFrom(outcome)` | the model built by `From` | `ForecastChartModelTests.TryFrom_Forecast_GivesModel` | [x] |
| 6 | a successful outcome whose value is the cities list | `TryFrom` | `null`: the chart keeps what it shows | `ForecastChartModelTests.TryFrom_OtherValue_GivesNull` | [x] |
| 7 | a failed outcome (`NotFound` "Unknown city Atlantis.") | `TryFrom` | `null`: the chart keeps what it shows | `ForecastChartModelTests.TryFrom_Failure_GivesNull` | [x] |
| 8 | a successful `Forecast(Oslo, 3)` outcome, and one for `AddReading(...)` (value `Unit`) | `OutcomeLog.Line(outcome)` | `✓ Forecast(Oslo, 3)` and `✓ AddReading(...)`: no value text | `OutcomeLogTests.Line_ForecastOrUnit_ShowsLineOnly` | [x] |
| 9 | a successful `Cities()` outcome | `OutcomeLog.Line` | `✓ Cities(): Bergen, Oslo, Stavanger, Tromso, Trondheim` | `OutcomeLogTests.Line_List_JoinsItems` | [x] |
| 10 | failed outcomes: unknown city, `days` 20 (validation with details), unknown command | `OutcomeLog.Line` | `✗ <line>: <error message>`, a validation error followed by its details in parentheses (`(days: must be between 1 and 14.)`) | `OutcomeLogTests.Line_Failure_ShowsErrorInline` | [x] |
| 11 | the session's `Commands` (`AddReading`, `Cities`, `Forecast`, and the built-ins) | `Completions.From(commands)` | each name followed by `(`, sorted, no duplicates | `CompletionsTests.From_NamesWithParenthesis` | [x] |
| 11a | a forecast whose `Hours` is null (review) | `From` | `ArgumentNullException` (already so: `Select` on a null source) | `ForecastChartModelTests.From_NullHours_Throws` | [x] |
| 11b | `AddReading` with `NaN` or `Infinity` for temperature or rain (review: the binder parses them, and they broke the chart's axes) | `AddReadingValidator.Validate` | a `Validation` failure naming `temperatureC`, `rainMm` or both | `AddReadingValidatorTests.Values_MustBeFinite` | [x] |
| 12 | the app running on Windows | type `Forecast(Oslo, 3)` and press Enter | the chart shows 72 hours titled Oslo: temperature line on the left axis (°C), rain bars on the right axis (mm), cloud cover as a shaded area (%); the log shows `✓ Forecast(Oslo, 3)` | manual | [x] |
| 13 | the Oslo chart is shown | type `Forecast(Atlantis, 3)` | the log shows `✗ Forecast(Atlantis, 3): Unknown city Atlantis.`; the Oslo chart stays | manual | [x] |
| 14 | the app running | type `Forecast(Oslo, 20)`, then `Cities()` | a validation line with its detail, then the city list in the log; the chart unchanged both times | manual | [x] |
| 15 | the app running | type `Fo`, then click Run on `Forecast(Bergen, 1)` | auto-complete offers `Forecast(`; Run does what Enter does, and the box is cleared after a line runs | manual | [x] |
| 16 | the app running | type `Exit()`, or close the window | the window closes and the process ends without hanging (the session is disposed once) | manual | [x] |
| 17 | a push to the branch | CI on Ubuntu runs | restore, build and test use `Commandeer.Ci.slnf` and pass without the desktop projects | manual (CI run, or `dotnet build Commandeer.Ci.slnf` locally) | [x] |

## Approach

1. `Commandeer.Ci.slnf`: every project in `Commandeer.sln` except `WeatherDesktop` and `WeatherDesktopTest`.
   `.github/workflows/dotnet.yml`: restore, build and test that filter.
2. `samples/Weather/WeatherDesktop/WeatherDesktop.csproj`: `WinExe`, `net8.0-windows`, `UseWindowsForms`,
   nullable, references `WeatherSample`, `Commandeer.Console` and `ScottPlot.WinForms` 5.x;
   `InternalsVisibleTo` `WeatherDesktopTest`.
3. `samples/Weather/WeatherDesktopTest/WeatherDesktopTest.csproj` (NUnit, as `WeatherSampleTest`, net8.0-windows).
   Add both to `Commandeer.sln` under `samples` (lessons: the second project goes in with `--in-root`, then
   into `NestedProjects`; check with `dotnet sln list`).
4. Test-first: `ForecastChartModel.cs` (rows 1–7), `OutcomeLog.cs` (8–10), `Completions.cs` (11), each
   with its test class.
5. `ForecastChart.cs`: a `UserControl` wrapping ScottPlot's `FormsPlot`, `Show(ForecastChartModel)`
   clears and draws the three series with a right axis for rain and a 0–100 % range for cloud cover.
6. `ForecastForm.cs` (written in code, no designer file): text box, Run button, log `ListBox`, chart in a
   split container; `OnLoad` builds the session as MVP 3.1 without the D4 lines; Enter and Run share one
   handler that ignores input while a line runs; `Show` adds `OutcomeLog.Line` and draws
   `ForecastChartModel.TryFrom`; `OnFormClosing` disposes the session (cancel, await, close again); an `Exit`
   outcome closes the form; Enter on a line ending in `(` (a name just taken from auto-complete) does not run it.
7. `Program.cs`: `[STAThread]`, `ApplicationConfiguration.Initialize()`, `Application.Run(new ForecastForm(args))`.
8. Nothing is deleted.

## Docs

- `samples/Weather/README.md`: `WeatherDesktop` row done, how to run it, the CI note (Windows only).
- `docs/commandeer-mvp-samples.md` 3.1 and 3.2: match the code (`City`, `TryFrom`, `OutcomeLog`, the
  library chosen: ScottPlot.WinForms).
- `docs/user-guide/embedding.md`: point to `samples/Weather/WeatherDesktop` as the full example.
- `docs/commandeer-framework-design.md` 6.9: the sample exists, ScottPlot chosen.
- Plan: risks row on the WinForms sample names `Commandeer.Ci.slnf`; at close, tick D2 and M2's check.
- `Commandeer.Console/README.md`: the weather desktop app in next steps / samples.
- `CLAUDE.md`: the build commands note that CI builds `Commandeer.Ci.slnf`.

## Manual check

- Smoke script (plan section 8) unchanged: `dotnet build`, `dotnet test`, then the booking console lines.
- `dotnet build Commandeer.Ci.slnf` and `dotnet test Commandeer.Ci.slnf` pass (what Linux CI runs).
- `dotnet run --project samples/Weather/WeatherDesktop`, then rows 12–16 in order:
  `Forecast(Oslo, 3)`, `Forecast(Atlantis, 3)`, `Forecast(Oslo, 20)`, `Cities()`, `Fo` + Run on
  `Forecast(Bergen, 1)`, `Exit()`.
- Resize the window: the chart and log resize; the chart axes stay readable.

## Notes

- Size L accepted in the plan when D3 was merged in; not split.
- Lessons: a running `WeatherDesktop` locks its `bin` like the booking console; close it before building.
- Manual check 2026-12-14 (rows 13–17 ticked): unknown city and `days` 20 logged inline with the chart kept;
  `Cities()` logged; `Fo` + Enter keeps `Forecast(` in the box (the Enter guard), Run draws Bergen and clears
  the box; `Exit()` and the close button both end the process (exit code 0). Row 17 checked locally with
  `dotnet build`/`dotnet test Commandeer.Ci.slnf`; the first Linux CI run confirms it.
- Row 12 (2026-12-14, after the review fixes): 72 hours titled Oslo with the temperature line, SteelBlue rain
  bars inside their hours and the grey cloud-cover area on its 0–100 % axis; closing with the X button ends the
  process (exit code 0). The computer-use screenshot washes out pale colours (no grey, SteelBlue as cyan), so
  the window was captured with `Graphics.CopyFromScreen`, which shows them. `Color.WithAlpha(double)` had
  been replaced by `WithOpacity` before.
- Review fixes (2026-12-14): rows 11a–11b; every close of the form waits for one dispose of the session, also
  while it is still being built (`_closing`, `_starting`), and any startup error is shown, not only a bad
  declaration; rain bars sit over the middle of their hour. The test classes are sealed and documented.
- `ScottPlot.WinForms` 5.1.59 brings OpenTK and SkiaSharp WinForms packages for .NET Framework (NU1701),
  suppressed in both desktop projects.
