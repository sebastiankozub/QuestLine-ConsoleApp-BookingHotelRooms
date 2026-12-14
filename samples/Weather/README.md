# Weather samples

Two weather apps built on Commandeer that share one library of requests and handlers, so the same
`Forecast(Oslo, 3)` runs in a text box and a web page. **They are samples, not part of the framework:** no
framework code may depend on their types.

| Project | What |
|---|---|
| `WeatherSample` | the shared library: requests, handlers and validators, and a generated in-memory weather store |
| `WeatherSampleTest` | its tests |
| `WeatherDesktop` | a WinForms window that hosts the session and draws a forecast as a chart (Windows only) |
| `WeatherDesktopTest` | its tests: the chart series, the log lines and auto-complete, without a window |
| `WeatherWeb` | planned (plan W1–W3): an ASP.NET app with a chart page on the same handlers |

## The library

| Command | Does |
|---|---|
| `Cities()` | the known cities: Bergen, Oslo, Stavanger, Tromso, Trondheim |
| `Forecast(city, days)` | the city's weather hour by hour (temperature °C, rain mm, cloud cover %) for 1–14 whole days from today's local midnight |
| `AddReading(city, time, temperatureC, rainMm, cloudCoverPercent)` | a measured hour, e.g. `AddReading(Oslo, 2027-01-10T12:00, 3.5, 0.2, 80)`; it replaces the hour it falls in, in later forecasts |

City names ignore case. An unknown city is a `NotFound` failure; `days` outside 1–14, a temperature or rain
that is not a finite number (`NaN` and `Infinity` parse as numbers), rain below 0 or cloud cover outside
0–100 is a `Validation` failure.

The data is made up with no network: each city and date has its own seed, so the same city and day always
give the same hours, and tests and CI stay stable. Readings are kept in memory only. Every day has 24
wall-clock hours, so on a daylight-saving changeover day the forecast shows an hour that is skipped or
repeated locally.

A host adds it in two lines:

```csharp
services.AddWeatherSample();                              // the store and TimeProvider.System, unless you registered your own
services.AddCommandeer(typeof(ForecastQuery).Assembly);   // or app.Services.AddWeatherSample() with CommandeerApp
```

## The desktop app

```powershell
dotnet run --project samples/Weather/WeatherDesktop
```

Type a line in the box at the top and press Enter or Run. `Forecast(Oslo, 3)` draws three days: temperature
as a line (°C, left axis), rain as bars (mm, right axis) and cloud cover as a shaded area (%, second right
axis). Every line goes to the log on the right, a failure with its error, such as
`✗ Forecast(Atlantis, 3): Unknown city Atlantis.`; a failure or another value (`Cities()`) leaves the chart
as it is. The box auto-completes command names, and `Exit()` or closing the window ends the app.

The window is an ordinary WinForms form that hosts the session itself (`ForecastForm`): it builds it with
`app.BuildSessionAsync`, attaches `app.AddEventOutput()` and handles each outcome in its `Written` handler,
on the UI thread. The chart is drawn with [ScottPlot](https://scottplot.net) 5 (MIT), referenced by this
sample only. The series come from `ForecastChartModel`, a plain class tested without a window.

The project targets `net8.0-windows`, so it builds and runs on Windows only. The Linux CI builds
`Commandeer.Ci.slnf`, the solution without `WeatherDesktop` and `WeatherDesktopTest`. Close the window
before building: a running app locks its `bin` folder.
