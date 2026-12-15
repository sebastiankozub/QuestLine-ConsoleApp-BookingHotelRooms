# W2 Chart page

Status: done
Plan row: | W2 Chart page | `GET /api/forecast?city=&days=` sends `ForecastQuery` through `IDispatcher`: the same handler as the desktop app, with a failed `Result` mapped to a problem response. `/` is a static page using Chart.js (vendored in `wwwroot`, no CDN) that draws temperature, rain and cloud cover like D2, and refreshes every few seconds so changes made with `-r` appear. Decided before the M4 night run (design D35): Chart.js 4.x vendored with `npm pack chart.js@4`: `dist/chart.umd.js` and its licence in `wwwroot/lib/chart.js/`, the exact version in the Weather README; no CDN. | M | W1 | endpoint tests for success, validation failure and an unknown city; manual chart check; `GET /` and `GET /lib/chart.js/chart.umd.js` return 200. |

## Goal

A user of the weather web sample opens `http://localhost:5280/` and sees a city's forecast drawn as a chart
(temperature, rain and cloud cover, as in the desktop app), fed by `GET /api/forecast` through the very handler the
desktop app and `-r "Forecast(...)"` use, and a reading added with `-r "AddReading(...)"` appears on the page within
a few seconds, without a reload.

## Out of scope

- Starting the built app as a real process on a free port, `-r` from another process against it and `-p "Cities()"`
  with the app stopped as tests, the README's two-window commands: W3.
- `MapWatch<ReadingAdded>()` and a page pushed by events instead of polling: R7 (M9), with events (C6), design D35.
- A JavaScript test runner or browser tests for the page: the chart is the owner's manual check (design D35).
- A city picker beyond a `<select>` filled from `/api/cities`, a days picker, styling beyond a readable page.
- Any change to the framework projects (`Commandeer.*`) or to `WeatherSample`: W2 is the web sample only.

## Segment and rules

Segment: samples (`samples/Weather/WeatherWeb`, `samples/Weather/WeatherWebTest`). No framework project changes.

- `WeatherWeb` still references Commandeer only through `Commandeer.Asp` (W1's `ProjectReferenceTests` stays green);
  no new NuGet package. Chart.js is a vendored file, not a package reference, and no CDN or other `http(s)://` URL
  appears in the page (D35).
- Handlers return expected failures as a failed `Result` (D12); the endpoint maps them to a problem response and
  never throws for them. The app writes nothing to the console itself beyond ASP.NET's own logging.
- Narrowest access, `///` docs on every type and member, classes sealed (as W1).
- Tests use W1's `WeatherWebApp` factory (`WebApplicationFactory<Program>`); every test runs on both CI jobs and in
  `nightctl gate -Linux` (D35). Tests that need the vendored file find it from the factory's content root or by
  walking up to `samples/Weather` (as W1's `ProjectReferenceTests`), never from a hard-coded absolute path.

## Examples

Tests are in `samples/Weather/WeatherWebTest`. The JSON of a forecast uses ASP.NET's web defaults (camelCase:
`city`, `hours`, `time`, `temperatureC`, `rainMm`, `cloudCoverPercent`).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | the app; the store resolved from the factory's services | `GET /api/forecast?city=Oslo&days=3`, and the same with `city=oslo` | 200, `application/json`; the body is the store's `Forecast("Oslo", 3)`: city `Oslo`, 72 hours equal to the store's hours, in order | `ForecastEndpointTests.Forecast_returns_the_handler_forecast` (cases `Oslo`, `oslo`) | [x] |
| 2 | the app | `GET /api/forecast?city=Oslo&days=0`, and `days=15` | 400, `application/problem+json`, `status` 400, `detail` `days must be between 1 and 14.` (the validator's message) | `ForecastEndpointTests.Days_out_of_range_is_a_validation_problem` (cases 0, 15) | [x] |
| 3 | the app | `GET /api/forecast?city=Atlantis&days=3` | 404, `application/problem+json`, `status` 404, `detail` `Unknown city Atlantis.` | `ForecastEndpointTests.Unknown_city_is_a_not_found_problem` | [x] |
| 4 | the app | `GET /api/forecast?city=Oslo` (no `days`), and `days=abc` | 400 from ASP.NET's binding; the handler is not reached, so `RequestsQuery` stays 0 | `ForecastEndpointTests.Missing_or_bad_days_is_a_bad_request` (cases) | [x] |
| 5 | the app with a test `IWeatherStore` whose `Knows` is true and whose `Forecast` throws `InvalidOperationException("store down")` (replaced in `testServices`) | `GET /api/forecast?city=Oslo&days=1` | 500, `application/problem+json`, `status` 500: the dispatcher's `Unexpected` failure mapped, no exception page | `ForecastEndpointTests.Handler_fault_is_a_server_error_problem` | [x] |
| 6 | the app; `AddReadingCommand(Oslo, <today 12:00>, -4, 0, 100)` sent through `IDispatcher` from a scope (as `-r` would) | then `GET /api/forecast?city=Oslo&days=1` | the hour at today 12:00 has `temperatureC` -4, `rainMm` 0, `cloudCoverPercent` 100: the next refresh of the page shows a reading added with `-r` | `ForecastEndpointTests.Forecast_shows_a_reading_added_through_the_dispatcher` | [x] |
| 7 | the app | one `GET /api/cities`, one `GET /api/forecast?city=Oslo&days=1`, then `RequestsQuery` through `IDispatcher` | value 2: the forecast endpoint counts in `RequestCounter` too | `ForecastEndpointTests.Forecast_requests_are_counted` | [x] |
| 8 | the app | `GET /` | 200, `text/html`; the page loads `/lib/chart.js/chart.umd.js`, fetches `/api/cities` and `/api/forecast`, and contains no `http://` or `https://` (no CDN) | `ChartPageTests.Root_serves_the_chart_page_without_a_cdn` | [x] |
| 9 | the app | `GET /lib/chart.js/chart.umd.js` | 200, a JavaScript content type, a body that starts with Chart.js's banner naming version 4.x.y; the licence file is in the same `wwwroot/lib/chart.js/` folder | `ChartPageTests.Vendored_chart_js_is_served_with_its_licence` | [x] |
| 10 | `samples/Weather/README.md` and the vendored `chart.umd.js`, found by walking up from the test folder | read the version from the banner | the README names exactly that version (D35) | `ChartPageTests.Readme_names_the_vendored_chart_js_version` | [x] |
| 11 | by hand: `dotnet run --project samples/Weather/WeatherWeb`, a browser at `http://localhost:5280/` | look at the page, pick another city | a chart with temperature as a line, rain as bars and cloud cover as a shaded area on their own axes, as the desktop app (D2); the city picker redraws it | (by hand) | [ ] |
| 12 | by hand: the page open on Oslo; the app started with `Weather__OpsRole` a group the account has | the built `WeatherWeb -r "AddReading(Oslo, <today>T12:00, -4, 0, 100)"` | 0, and within about five seconds the chart's 12:00 point for Oslo shows -4 °C, no rain and full cloud, without a reload | (by hand) | [ ] |

## Approach

1. Vendor Chart.js (D35): in a scratch folder outside the repo, `npm pack chart.js@4`; take `package/dist/chart.umd.js`
   and the package's licence file (`LICENSE.md`) into `samples/Weather/WeatherWeb/wwwroot/lib/chart.js/`; note the
   exact version from `package/package.json`. Nothing else from the tarball, no `package.json` or `node_modules` in
   the repo.
2. `samples/Weather/WeatherWeb/wwwroot/index.html`: a `<select>` filled from `/api/cities`, a `<canvas>`, Chart.js from
   `/lib/chart.js/chart.umd.js`, and the script of MVP samples 4.2 (`draw(city)` fetching
   `/api/forecast?city=<city>&days=3`, temperature line on a °C axis, rain bars on an mm axis, cloud cover as a filled
   line on a 0–100 % axis, `setInterval` every 5000 ms, the city `encodeURIComponent`-ed). A failed fetch leaves the
   last chart and shows the problem's `detail` in a status line.
3. `samples/Weather/WeatherWeb/Program.cs`: `GET /api/forecast` as MVP samples 4.1 (`string city, int days`,
   `IQueryDispatcher`, `RequestCounter`; success `Results.Ok(result.Value)`, failure
   `Results.Problem(result.Error.Message, statusCode: NotFound 404, Validation 400, otherwise 500)`), then
   `app.UseDefaultFiles(); app.UseStaticFiles();` so `/` serves `index.html`.
4. `samples/Weather/WeatherWebTest/ForecastEndpointTests.cs` (rows 1–7) and `ChartPageTests.cs` (rows 8–10), on W1's
   `WeatherWebApp`; a small test `IWeatherStore` for row 5 in the test project.
5. Nothing is deleted.

## Docs

- `samples/Weather/README.md`, "The web app": the chart page at `http://localhost:5280/`, `GET /api/forecast` and its
  problem responses, the page refreshing every five seconds so an `-r "AddReading(...)"` shows, and "Chart.js <exact
  version>, vendored from npm (`npm pack chart.js@<version>`) with its MIT licence in `wwwroot/lib/chart.js/`".
  The table row for `WeatherWeb` no longer says the chart page is W2's.
- `docs/commandeer-mvp-samples.md` 4.1: `app.UseStaticFiles();` becomes `app.UseDefaultFiles(); app.UseStaticFiles();`
  (see Notes).
- `Commandeer.Console/README.md`: the samples' status says the weather web app has its chart page (W2 done).
- No user-guide page changes: no framework behaviour changes.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate -Linux`.
- Smoke script (plan section 8): unchanged, checked by `SmokeScriptTests`.
- `curl http://localhost:5280/`, `curl http://localhost:5280/lib/chart.js/chart.umd.js` and
  `curl "http://localhost:5280/api/forecast?city=Atlantis&days=3"` against the running app (200, 200, 404 problem).
- Rows 11 and 12 by hand (a browser: the owner's check, D35).

## Notes

- Decided overnight: the endpoint takes `IQueryDispatcher` and calls `QueryAsync`, as MVP samples 4.1 writes it,
  because the Abstractions' docs say application code prefers it and it is the same instance as the `IDispatcher` the
  plan row names (registered once by `AddCommandeerCqrs`), so "through `IDispatcher`" holds.
- Decided overnight: a failed `Result` maps with `Results.Problem(detail: Error.Message, statusCode: ...)`, `NotFound`
  404, `Validation` 400, anything else 500, because MVP samples 4.1 writes exactly that mapping.
- Decided overnight: `app.UseDefaultFiles()` comes before `app.UseStaticFiles()`, because the plan row's "done when"
  needs `GET /` to return 200 and `UseStaticFiles` alone does not serve `index.html` at `/`; MVP samples 4.1 is
  updated to match.
- Decided overnight: `days` stays a required `int` as MVP samples 4.1 writes it, so a missing or non-numeric `days` is
  ASP.NET's own 400 (row 4), and the page always asks for 3 days as MVP samples 4.2 does.
- Decided overnight: `GET /api/forecast` increments `RequestCounter` (row 7), because W1 decided that W2 counts
  `/api/forecast` too and MVP samples 4.1 increments it there.
- Decided overnight: the page polls every 5000 ms, because MVP samples 4.2 writes `setInterval(..., 5000)` and the plan
  row says "every few seconds".
- Vendoring needs `npm pack chart.js@4` from the public npm registry (approach step 1), as the owner decided in D35;
  npm is installed on this machine.
- Decided overnight: Chart.js 4.6.3, the version `npm pack chart.js@4` gave on 2026-12-15, copied unchanged (its last
  line names `chart.umd.js.map`, which is not vendored, so a browser's developer tools may report one 404 for it),
  because D35 asks for `dist/chart.umd.js` and its licence only.
- Checked overnight: against the running app, `GET /` 200 `text/html`, `GET /lib/chart.js/chart.umd.js` 200
  `text/javascript`, `GET /api/forecast?city=Atlantis&days=3` 404 problem with `Unknown city Atlantis.`
- Open manual check (overnight): rows 11 and 12, the chart page in a browser (D35 lists the chart page among the
  owner's checks).
- Closed overnight (2026-12-15) with rows 11 and 12 open: `slice-close`'s night rule closes the slice and leaves the
  owner's browser checks open here. Before relying on W2, open the page (row 11) and add a reading with `-r` (row 12).
- Review (overnight): rows 1–10 each have a test that checks what this slice says, none bent to pass. Row 4's
  `RequestsQuery` 0 shows the endpoint was never entered; row 5 goes through `Dispatcher.InScopeAsync`, which turns the
  fault into `Error.Unexpected`; row 6 matches today 12:00 against the store's days, so it holds at any time of day.
- Review (overnight): the 500's `detail` is the exception's message (`store down` in row 5), as MVP samples 4.1 maps it,
  so an HTTP client and the page's status line see it. Acceptable for a sample; the Weather README now says a real app
  would keep it to itself.
- Fixed at close (review): the page dropped a reply for a city that is no longer picked (an older, slower fetch could
  draw the old city until the next tick), and an error body that is not JSON now shows `HTTP <status>` instead of a
  JSON parse message. Both are in `index.html`'s `draw`; the owner's row 11 covers them by hand.
- Review (overnight), still open: `ForecastEndpointTests` builds `expected` after the request, so a run crossing
  midnight could compare two different days; W1's tests have the same pattern. Tiny risk, left as is.
- Fixed at close (review nits): the `UseDefaultFiles` line's comment in MVP samples 4.1 lines up with its neighbours,
  and the Weather README says `npm pack chart.js@4` gave 4.6.3, as recorded above.
- Review (overnight): scope matches this slice (only `WeatherWeb`, `WeatherWebTest` and the listed docs; no framework,
  `WeatherSample` or package change; Chart.js vendored as `dist/chart.umd.js` and `LICENSE.md` only, no `http(s)://` in
  the page), and the conventions hold (internal sealed `RequestCounter`, sealed test classes, `///` on helpers).
