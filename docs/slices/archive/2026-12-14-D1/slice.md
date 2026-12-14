# D1 Weather sample library

Status: done (2026-12-14)
Plan row: | D1 Weather sample library | `samples/Weather/WeatherSample` (net8.0 class library) and `WeatherSampleTest`. Queries `Forecast(city, days)` → `WeatherForecast(City, Hours)`, where each hour is `HourlyWeather(Time, TemperatureC, RainMm, CloudCoverPercent)`, and `Cities()`. Command `AddReading(city, time, temperatureC, rainMm, cloudCoverPercent)`. A validator keeps `days` within 1–14. Data comes from an in-memory `IWeatherStore` with a deterministic generator seeded per city, with no network, so tests and CI are stable. Shared by D2–D4 and W1–W3. | M | – | handler and validator tests; the same city and day always give the same forecast. |

## Goal

An app developer can add `services.AddWeatherSample()` and the `WeatherSample` assembly to any host and get
`Forecast(Oslo, 3)`, `Cities()` and `AddReading(...)` working with stable, network-free data, ready for the
weather desktop (D2) and web (W1) apps to share.

## Out of scope

- The `ReadingAdded` event: C6 adds events, and the library raises it then (MVP samples section 2).
- FluentValidation and `AbstractValidator<T>`: C4. D1 uses today's `IValidator<T>`.
- Any host, UI or chart: the desktop shell and chart are D2, the web app W1–W3, attach D4.
- Persistence: readings live in memory and are gone after a restart.
- Real weather data or a network call: never; the generator stays deterministic.
- Time zones per city: hours are the machine's local wall-clock time (see Notes).

## Segment and rules

Sample only (`samples/Weather`), no framework change.

- The library references only `Commandeer.Cqrs.Abstractions` and
  `Microsoft.Extensions.DependencyInjection.Abstractions` (for `AddWeatherSample`); the test project may
  also reference `Commandeer.Cqrs` and `Commandeer.Console` for the wiring test.
- Handlers return expected failures as a failed `Result` (unknown city → `Error.NotFound`) and let faults
  throw (D12).
- No framework project or test references `samples/`.
- Requests are public (they become commands); everything else in the library that a host does not need is
  `internal`, classes `sealed`, with `///` docs (CLAUDE.md conventions).
- "Today" comes from a `TimeProvider`, never `DateTime.Now`, so tests fix the clock (lesson from S4's
  `Search`).

## Examples

Fake clock for all rows: 2027-01-10 15:30 local. Cities: Bergen, Oslo, Stavanger, Tromso, Trondheim.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | the generated store | `Cities()` | success with `[Bergen, Oslo, Stavanger, Tromso, Trondheim]`, sorted | `WeatherHandlersTests.Cities_ListsTheKnownCities_Sorted` | [x] |
| 2 | the generated store | `Forecast(Oslo, 1)` | `WeatherForecast("Oslo", Hours)` with 24 hours, the first at 2027-01-10 00:00, one hour apart | `WeatherHandlersTests.Forecast_OneDay_Gives24HoursFromLocalMidnight` | [x] |
| 3 | the generated store | `Forecast(oslo, 3)` | 72 hours, `City` is `"Oslo"` (name matched ignoring case, returned as listed) | `WeatherHandlersTests.Forecast_CityIgnoresCase` | [x] |
| 4 | two separate store instances | `Forecast(Oslo, 3)` on each; then `Forecast(Oslo, 1)` with the clock a day later; then `Forecast(Bergen, 3)` | the two first forecasts are equal; day 2 of the first equals the one-day forecast; Bergen's hours differ from Oslo's | `GeneratedWeatherStoreTests.SameCityAndDay_GiveTheSameHours` | [x] |
| 5 | every city | `Forecast(city, 14)` | each hour plausible: rain ≥ 0 mm, cloud cover 0–100 %, temperature within −30…35 °C; some hours with rain, some dry | `GeneratedWeatherStoreTests.GeneratedHours_AreInRange` | [x] |
| 6 | the generated store | `Forecast(Paris, 3)` | `Error.NotFound` "Unknown city Paris." | `WeatherHandlersTests.Forecast_UnknownCity_IsNotFound` | [x] |
| 7 | `ForecastValidator` | `days` = 0, 15, −1 / 1, 14 | `Error.Validation` "days must be between 1 and 14." with the detail `days`: "must be between 1 and 14." / success | `ForecastValidatorTests.Days_MustBeBetween1And14` (test cases) | [x] |
| 8 | the generated store | `AddReading(Oslo, 2027-01-10T12:00, 3.5, 0.2, 80)` (and, as a second case, `…T12:30…`), then `Forecast(Oslo, 1)` | success (`Unit`); the 12:00 hour is `(12:00, 3.5, 0.2, 80)` in both cases, every other hour unchanged | `WeatherHandlersTests.AddReading_ReplacesTheHourItFallsIn` (test cases) | [x] |
| 9 | the generated store | `AddReading(Paris, 2027-01-10T12:00, 3.5, 0.2, 80)` | `Error.NotFound` "Unknown city Paris."; `Cities()` unchanged | `WeatherHandlersTests.AddReading_UnknownCity_IsNotFound` | [x] |
| 10 | `AddReadingValidator` | `cloudCoverPercent` 101 or −1, `rainMm` −0.1 / 0 and 100, 0 | `Error.Validation` with a detail per bad field / success | `AddReadingValidatorTests.Values_MustBePlausible` (test cases) | [x] |
| 11 | `services.AddWeatherSample().AddCommandeer(typeof(ForecastQuery).Assembly)` with the fake clock | the session runs `Forecast(Oslo, 0)`, `Forecast(Oslo, 1)`, `AddReading(Oslo, 2027-01-10T12:00, 3.5, 0.2, 80)` | startup check passes (every request has a handler); the commands are `AddReading`, `Cities`, `Forecast`; the outcomes are a validation failure, a `WeatherForecast`, a success | `WeatherWiringTests.Session_RunsTheWeatherCommands` | [x] |

## Approach

1. `samples/Weather/WeatherSample/WeatherSample.csproj` (net8.0, nullable, references above) and
   `samples/Weather/WeatherSampleTest/WeatherSampleTest.csproj` (NUnit, as `ConsoleBookingAppTest`); add
   both to `Commandeer.sln` under the `samples` folder.
2. `WeatherSample/Model.cs`: `HourlyWeather`, `WeatherForecast` (public records).
3. `WeatherSample/IWeatherStore.cs` (public, so hosts such as W1 can register their own) and
   `GeneratedWeatherStore.cs` (internal sealed): fixed city list, case-insensitive lookup, a stable seed per
   city and date (not `string.GetHashCode`, which changes per process), a seeded `Random` per day, readings
   in a lock-guarded dictionary keyed by city and hour, overriding generated hours. Takes a `TimeProvider`.
4. `WeatherSample/Forecast.cs`, `Cities.cs`, `AddReading.cs`: request, handler and validator per file, as
   the booking sample's `Handlers/`.
5. `WeatherSample/WeatherServices.cs`: `AddWeatherSample()` registers the store as a singleton and
   `TimeProvider.System` with `TryAddSingleton`, so a host or test can supply its own clock.
6. Tests in the order of the examples; a `FakeTimeProvider` like the booking tests' one.
7. `samples/Weather/README.md`: what the library is, its commands, who uses it.
8. Nothing is deleted.

## Docs

- `docs/commandeer-mvp-samples.md` section 2: match the code as built (`IValidator<T>` until C4, the
  `AddReading` validator if kept, `TimeProvider`, `IWeatherStore`'s members).
- `docs/commandeer-framework-design.md` 6.9: "plan D1–D4" → "plan D1, D2 and D4" (D3 merged into D2).
- `Commandeer.Console/README.md` line 17: name `samples/Weather` next to `samples/BookingApp` as a sample.
- The CQRS doc and the user guide: no change (no framework behaviour changes).

## Manual check

No UI in this slice. `dotnet build` and `dotnet test` at the root include the new projects; the booking
smoke script (plan section 8) is unchanged and still passes.

## Notes

Decided with the user (2026-12-14):

- `AddReading` gets its own validator (cloud cover 0–100 %, rain ≥ 0 mm), beyond the plan row.
- A reading off the hour replaces the hour it falls in (12:30 → 12:00).
- `Forecast` returns whole days from today's local midnight.

- **Local wall-clock hours.** Forecast hours start at today's local midnight from
  `TimeProvider.GetLocalNow()`, as `DateTime` with `Kind` unspecified, which is what the binder produces for
  `AddReading(Oslo, 2027-01-10T12:00, …)`, so a typed reading lands on the hour the chart shows.
- **Seeded `Random`** is stable across runs and .NET versions for the same seed; the seed must come from a
  stable hash of the city name plus the date's day number.
- The store is a singleton shared by web requests in W1, so writes and reads are guarded.

Closed 2026-12-14:

- Example 7's detail reads "must be between 1 and 14." (a detail prints as "field: message"), changed during
  implementation and recorded in the row.
- Review fixes: `AddWeatherSample` uses `TryAddSingleton` for the store too, so a host's own store wins (W1's
  row says so); `Forecast` throws `ArgumentOutOfRangeException` for fewer than 1 day; `Cities` is read-only;
  docs on the test clock. Tests for the first two. Daylight-saving days keep 24 wall-clock hours, noted in the
  sample README.
- No manual check: the slice has no UI. Build 0 warnings, all tests green, the smoke script unchanged.
- The design doc's current state (section 8) lists framework segments only, so it does not change; no open
  question was settled.

