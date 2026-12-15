# F24 Weather web review leftovers

Status: done
Plan row: | F24 Weather web review leftovers | Findings from the W1, W2 and W3 reviews (2026-12-15), samples and docs only. WeatherWebTest: `Reading_added_with_r_shows_in_the_next_forecast` and row 5's before-and-after check do not first assert that the generated noon hour differs from the reading they add (-4, 0, 100), so they could pass without it; read the noon hour before the line and assert it differs, or add a reading the generator never makes. Noon is read again at each use (`AttachMappingTests`, `ForecastEndpointTests`, `SharedServicesTests`, `WeatherWebProcessTests`), so a run across local midnight fails with `Single()`: read it once per test. `Cli.RunAsync`'s timeout path calls `Kill(entireProcessTree: true)`, which throws `InvalidOperationException` if the process has just exited and hides the `TimeoutException` and its output: catch it as `WeatherWebProcess.DisposeAsync` does. `Remote.RunAsync` lets the client task write to a disposed `StringWriter` after a `WaitAsync` timeout. `WeatherWebProcess.StartInfo` sets `DOTNET_ROOT` on every OS while W3's slice describes a Linux fallback: make the two agree. Docs: the Weather README's second-window commands have no bash form (`curl`, `$(date +%F)`); `docs/commandeer-aspnet.md` points to a "Web app" section whose heading is "The web app", and marks the chart page "(W2)" where it should say "(done, W2)"; MVP samples 4.4's new paragraph is wrapped unevenly. Nit: `WeatherWeb/Program.cs` may not need `using Commandeer.Console;`. | S | W3 | tests: the reading tests fail if the reading is not added, also when the generated hour equals it; noon is read once per test; a timeout in `Cli` reports the `TimeoutException` with the output; the README's window-2 commands are given for bash; the doc links and labels match; each nit fixed or dropped with a reason. |

## Goal

A developer reading or running the weather web sample's tests and docs can trust them: every test that adds a reading
fails when the reading is not added (whatever the generator made for that hour), no test breaks because it ran across
local midnight between reading "today" and asking the app, a test helper's timeout reports what the client wrote, and the
README gives the second window's commands for bash as well as PowerShell.

## Out of scope

- Any change to the framework projects (`Commandeer.*`) or to the sample app's behaviour; this slice touches tests and
  docs only (plus `WeatherSampleTest`, for the guard in row 1).
- Pinning the clock of the real `WeatherWeb` process in `WeatherWebProcessTests`: the app has no test clock and adding
  one would change the sample. Those tests read noon once; the window between that read and the app's own clock stays
  (see Notes).
- Changing the README's and MVP samples' manual walk-through reading (-4, 0, 100): a person compares it by eye with the
  generated hour; only the tests switch to a reading the generator never makes.
- `Cli.RunAsync`'s kill on timeout, the `DOTNET_ROOT` wording and `docs/commandeer-aspnet.md`'s link and "(done, W2)"
  label: already fixed when W3 closed (W3's Notes, "Review (overnight), fixed at close"); this slice only checks them
  (row 10).

## Segment and rules

Samples (`samples/Weather/WeatherWebTest`, `samples/Weather/WeatherSampleTest`) and docs (`samples/Weather/README.md`,
`docs/commandeer-mvp-samples.md`). Rules that apply:

- Framework tests do not reference `samples/`; sample test projects do not reference each other, so a fixed
  `TimeProvider` is copied into `WeatherWebTest` as `WeatherSampleTest` and `WeatherDesktopTest` each have their own.
- Never change a test only to make it pass: the reading tests change so that they can fail, not so that they pass.
- A `-r` call site always passes `--pid` (lesson "Pipe names are machine-wide"); unchanged.

## Examples

The reading the tests add is **(-4 °C, 5 mm, 100 %)**, called *the test reading* below: the generator never makes more
than 2.6 mm in an hour, so no generated hour equals it.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `GeneratedWeatherStore` on the fixed clock, every city, 14 days | the hours are generated | no hour has more than 2.6 mm of rain (`0.1 + 2.5` at most), so the test reading is never a generated hour | `GeneratedWeatherStoreTests.GeneratedRain_IsAtMost_2_6_mm` | [x] |
| 2 | the built app running with the `Ops` role | noon is read once; the 12:00 hour of `GET /api/forecast?city=Oslo&days=1` is read before; `-r "AddReading(Oslo, <noon>, -4, 5, 100)" --pid` runs; the hour is read again | before is asserted (not assumed) to differ from the test reading; the exit code is 0; after equals the test reading | `WeatherWebProcessTests.Reading_added_with_r_shows_in_the_next_forecast` | [x] |
| 3 | the built app running with a role nobody has | as row 2 | before differs from the test reading; exit code 1, `Forbidden`; after equals before | `WeatherWebProcessTests.AddReading_without_the_Ops_role_is_forbidden` | [x] |
| 4 | the in-process app on a pinned clock (2027-01-10 15:30 local), the `Ops` role | noon is read once from the app's `TimeProvider`; `-r` adds the test reading at noon | before (from the store) differs from the test reading; exit code 0; the store's 12:00 hour equals the test reading | `AttachMappingTests.AddReading_runs_for_a_caller_with_the_Ops_role` | [x] |
| 5 | the in-process app on the pinned clock, a role nobody has | `-r` adds the test reading at noon | exit code 1, `Forbidden`; the store's hours are unchanged, and its 12:00 hour differs from the test reading | `AttachMappingTests.AddReading_is_refused_without_the_Ops_role` | [x] |
| 6 | the in-process app on the pinned clock | the dispatcher adds the test reading at noon, then `GET /api/forecast?city=Oslo&days=1` | the hour before differs; the endpoint's 12:00 hour equals the test reading | `ForecastEndpointTests.Forecast_shows_a_reading_added_through_the_dispatcher` | [x] |
| 7 | the in-process app on the pinned clock | the dispatcher adds the test reading at noon | the hour before differs; the store's 12:00 hour equals the test reading (the rest of the test unchanged) | `SharedServicesTests.Endpoint_and_dispatcher_share_the_store` | [x] |
| 8 | `Remote.RunAsync` and a client that has not answered within its 20 s | the `WaitAsync` times out | the `TimeoutException` names the line and holds what the client wrote so far; the capture writers are not disposed, so the client's later writes cannot throw `ObjectDisposedException` (by hand: read the code; a test of a test helper would need a client that hangs) | by hand | [x] |
| 9 | the Weather README, section "From another window" | a reader on Linux or macOS | window 2's commands and the `-p` lines after stopping the app are given in a `bash` block too (`./WeatherWeb`, `$?`, `curl`, `$(date +%F)`), and the parenthetical substitution note is replaced by it | by hand | [x] |
| 10 | W3's fixes at close | read `Cli.RunAsync`, `WeatherWebProcess.StartInfo` and its doc, `docs/commandeer-aspnet.md` | `Cli` catches the kill's `InvalidOperationException` and still throws the `TimeoutException` with the output; `DOTNET_ROOT` is set on any OS when the environment has none, in code and docs alike; the aspnet doc names "The web app" and says "(done, W2)" | by hand | [x] |
| 11 | MVP samples 4.4 | read it | the snippet shows the test reading and the read-once noon as the test now does; the paragraph after it is wrapped evenly near 120 columns | by hand | [x] |
| 12 | `samples/Weather/WeatherWeb/Program.cs` | the nit about `using Commandeer.Console;` | dropped: `AddCommandeer` is declared in namespace `Commandeer.Console` (`Commandeer.Console/CommandeerServiceCollectionExtensions.cs`), so the using is needed | by hand | [x] |

## Approach

1. `samples/Weather/WeatherSampleTest/GeneratedWeatherStoreTests.cs`: add row 1's test.
2. `samples/Weather/WeatherWebTest/WeatherWebProcessTests.cs`: replace the `Noon` property by a local read once per
   test (`DateTime.Today.AddHours(12)`), pass it to `AddReadingLine(noon)` and `NoonInOsloAsync(app, noon)`; a shared
   `TestReading(noon)` (-4, 5, 100); rows 2 and 3 assert the before hour differs (the `Assume` goes).
3. `samples/Weather/WeatherWebTest/FixedClock.cs` (new): a `TimeProvider` at a fixed UTC time and local offset, the
   same few lines as `WeatherSampleTest/Fakes.cs`, with `Clock.At()` 2027-01-10 15:30 local.
4. `AttachMappingTests.cs`, `ForecastEndpointTests.cs`, `SharedServicesTests.cs`: register the fixed clock through
   `WeatherWebApp`'s `testServices` (`AddSingleton<TimeProvider>`, last registration wins over the app's
   `TryAddSingleton(TimeProvider.System)`), read noon once per test, add the test reading and assert the before hour
   differs (rows 4–7). `SharedServicesTests` already passes `testServices`: add the clock there.
5. `samples/Weather/WeatherWebTest/WeatherWebApp.cs` (`Remote.RunAsync`): the `StringWriter`s without `using`; on a
   timeout, throw a `TimeoutException` naming the line with what was written so far (row 8).
6. `samples/Weather/README.md`: the bash block of row 9.
7. `docs/commandeer-mvp-samples.md` 4.4: row 11.
8. Nothing is deleted except the `Assume` in row 2 and the `Noon` property it used.

## Docs

`samples/Weather/README.md` (row 9) and `docs/commandeer-mvp-samples.md` 4.4 (row 11). No change to
`Commandeer.Console/README.md`, the design doc, the CQRS doc or `docs/user-guide`: no public behaviour changes.

## Manual check

- Rows 8–12 as listed: read the code and docs.
- `pwsh scripts/night/nightctl.ps1 gate -Linux`: the changed tests pass on Windows and in WSL.
- To see that the reading tests can fail: temporarily skip the `-r` line in row 2's test and watch it fail on the after
  assertion, then restore it (not committed).

## Notes

- Decided overnight: the tests add (-4 °C, 5 mm, 100 %) instead of (-4, 0, 100) and also assert that the hour before
  differs, because the plan row offers "add a reading the generator never makes" and the generator caps rain at
  2.6 mm (`GeneratedWeatherStore.Generate`); row 1 guards that cap. The README's and MVP samples' manual walk-through
  keeps (-4, 0, 100), which a person compares by eye.
- Decided overnight: the in-process tests (rows 4–7) pin the app's clock with a fixed `TimeProvider` instead of only
  reading noon once, because the store reads "today" again inside `Forecast`, so a single read in the test still fails
  across midnight; `WeatherWebApp`'s `testServices` and `AddWeatherSample`'s `TryAddSingleton(TimeProvider.System)`
  make this a test-only change. The process tests (rows 2–3) read noon once; the app process keeps its own clock, so a
  run whose noon read and forecast fall on two sides of local midnight can still fail there (out of scope).
- Decided overnight: the `using Commandeer.Console;` nit is dropped (row 12), because `AddCommandeer` lives in that
  namespace.
- Found already fixed at W3's close (its Notes): `Cli.RunAsync`'s kill catch, the `DOTNET_ROOT` wording and the aspnet
  doc's link and label; row 10 checks them.
- Row 1's guard passed at once: the generator already caps rain at 2.6 mm; the test pins that cap for the web tests.
- Red seen by hand: with the `-r` line of row 2 replaced by `Cities()` and row 6's reading sent for Bergen, both tests
  failed on the after assertion (got the generated hour), then were restored.
- Row 8: `Remote.RunAsync` no longer disposes its `StringWriter`s and turns a `WaitAsync` timeout into a
  `TimeoutException` naming the line, with stdout and stderr so far.
- Row 6: `ForecastEndpointTests` pins the clock in `SetUp` for all its tests, not only row 6's, so
  `Forecast_returns_the_handler_forecast` cannot cross midnight between the request and the store either.
- `TestReading` (new, `WeatherWebTest/TestReading.cs`) holds the test reading and its `AddReading` line for both the
  process and the in-process tests.
- Gate (2026-12-15, after the last edit): build 0 warnings; tests green on Windows (Cqrs.Abstractions 25, Architecture
  21, WeatherSample 30, WeatherDesktop 20, BookingApp 4, Asp 49, Console 151, ConsoleBookingApp 87, WeatherWeb 33,
  Cmd 289) and in WSL (`-Linux`); style clean. The smoke script runs in `SmokeScriptTests` (green).
- Review (overnight): rows 1-7 are covered by real assertions. The process tests turn the old `Assume` into an
  `Assert` on the before hour; the in-process tests pin the app's `TimeProvider` through `testServices`, and the
  `AddSingleton` after the app's `TryAddSingleton(TimeProvider.System)` wins, so the store's own read of "today" in
  `Forecast` is pinned as well.
- Review (overnight): the 2.6 mm cap holds by construction (`GeneratedWeatherStore.Generate` rounds
  `0.1 + NextDouble() * 2.5` to one decimal), so 5 mm is never generated on any date, not only in the 14 days row 1
  checks; the guard test pins it.
- Review (overnight), left as is: on a timeout, `Remote.RunAsync`'s message reads the capture writers with
  `ToString()` while the client task may still be writing to them on another thread; `StringWriter` is not
  thread-safe, so the captured text could be torn. After the `finally` puts the real console back, a late client also
  writes to the `Console.Out` it captured, which may bleed into later test output. Harmless for a diagnostic; not a
  blocker.
- Review (overnight): `WeatherWebProcessTests` (rows 2-3) keep the window between `DateTime.Today` in the test and
  the app process's own clock, as Out of scope says.
- Review (overnight): row 5 asserts that the 12:00 hour differs from the test reading on the after value, not the
  before value; equivalent here because before equals after is also asserted.
- Review (overnight), nit checked at close: git's "LF will be replaced by CRLF" warning on `AttachMappingTests.cs`,
  `SharedServicesTests.cs` and `WeatherWebApp.cs` is harmless: `.gitattributes` has `* text=auto` and every file in
  the folder is LF in the index, so the commit stores LF like the rest.
- Review (overnight), nit left: in MVP samples 4.4 the new snippet's lines with trailing comments run past about 120
  columns, as code blocks there already did; cosmetic.
- Open manual check (overnight): run the Weather README's bash block for window 2 on Linux or macOS by hand.
