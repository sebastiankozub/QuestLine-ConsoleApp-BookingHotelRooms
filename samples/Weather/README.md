# Weather samples

Two weather apps built on Commandeer that share one library of requests and handlers, so the same
`Forecast(Oslo, 3)` runs in a text box and a web page. **They are samples, not part of the framework:** no
framework code may depend on their types.

| Project | What |
|---|---|
| `WeatherSample` | the shared library: requests, handlers and validators, and a generated in-memory weather store |
| `WeatherSampleTest` | its tests |
| `WeatherDesktop` | a WinForms window that hosts the session and draws a forecast as a chart (Windows only) |
| `WeatherDesktopTest` | its tests: the chart series, the log lines and auto-complete, and `-r` from a terminal, without a window |
| `WeatherWeb` | an ASP.NET minimal API on the same handlers with a chart page, questioned with `-r` and `-p` |
| `WeatherWebTest` | its tests, on `WebApplicationFactory`: the endpoints and their problem responses, the chart page and its vendored Chart.js, the shared singletons and the attach pipe's mappings; and the process tests (`WeatherWebProcessTests`), which run the built app and drive it with `-r` and `-p` from a second process |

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

The window is an ordinary WinForms form that hosts the session itself (`ForecastForm`): it builds the app of
`WeatherDesktopApp.Create` with `app.BuildSessionAsync`, attaches `app.AddEventOutput()` and handles each
outcome in its `Written` handler, on the UI thread. The chart is drawn with [ScottPlot](https://scottplot.net) 5
(MIT), referenced by this sample only. The series come from `ForecastChartModel`, a plain class tested without a window.

The project targets `net8.0-windows`, so it builds and runs on Windows only. The Linux CI builds
`Commandeer.Ci.slnf`, the solution without `WeatherDesktop` and `WeatherDesktopTest`. Close the window
before building: a running app locks its `bin` folder.

### Driven from a terminal

While the window is open, a second terminal can drive it with `-r` (`Commandeer.Cmd`): each line runs in the
window as if it had been typed there, so the chart redraws and the log shows the line, and the terminal prints
the JSON reply. `Program.Main` runs the client before anything else, so `-r` never opens a second window. The app
maps every command (`app.EnableAttach()` and `app.MapAttachAll()` in `WeatherDesktopApp`) with no extra check:
only processes of the same Windows user can open its pipe. `docs/user-guide/attach.md` describes `-r` in full.

Start the window as above, then, in another PowerShell, go to the build output and send a line:

```powershell
cd samples/Weather/WeatherDesktop/bin/Debug/net8.0-windows
.\WeatherDesktop.exe -r "Forecast(Bergen, 5)" | Out-Host; $LASTEXITCODE
```

The terminal shows one JSON line and `0`, and the window draws Bergen for five days. `WeatherDesktop.exe` is a
Windows (WinExe) app, and PowerShell does not wait for those: `| Out-Host` makes it wait for the reply and set
`$LASTEXITCODE` (0 success, 1 a failure such as an unknown city, 2 a line that does not parse, 70 no window
running).

A reading sent from the terminal changes the next forecast. Send one for today at noon, then type
`Forecast(Bergen, 1)` in the window: the chart shows 3.5 °C, 0.2 mm and 80 % at 12:00.

```powershell
.\WeatherDesktop.exe -r "AddReading(Bergen, $(Get-Date -Format yyyy-MM-dd)T12:00, 3.5, 0.2, 80)" | Out-Host
```

`-r` alone opens a prompt, `WeatherDesktop[<pid>]> `, that reads lines in this terminal and sends each to the
window, printing its JSON reply, until `Exit()`:

```text
PS> .\WeatherDesktop.exe -r | Out-Host
WeatherDesktop[12345]> Help()
WeatherDesktop[12345]> Forecast(Oslo, 3)
WeatherDesktop[12345]> Forecast(Atlantis, 3)
WeatherDesktop[12345]> Exit()
PS>
```

`Forecast(Oslo, 3)` redraws the chart; `Forecast(Atlantis, 3)` fails and the chart keeps Oslo. `Exit()` sent
from the terminal ends only the terminal's client and returns to PowerShell: the window stays open (close it
there, or type `Exit()` in its own box). Once the window is closed, `-r` says no instance is running and exits
with 70:

```powershell
.\WeatherDesktop.exe -r "Cities()" | Out-Host; $LASTEXITCODE
```

With several windows open, `-r` lists their pids and asks for `--pid <pid>` to pick one (exit code 64), for
example `.\WeatherDesktop.exe -r "Cities()" --pid 12345 | Out-Host`.

## The web app

```powershell
dotnet run --project samples/Weather/WeatherWeb
```

`WeatherWeb` is first an ordinary minimal API with its own services: the weather store (`AddWeatherSample()`), a
`RequestCounter` singleton, `WeatherOptions` bound from the `Weather` section, a health check and an `Ops`
authorization policy. It listens on `http://localhost:5280` (the launch profile; `--urls` says otherwise) and answers
`GET /api/cities` (the store's cities), `GET /api/forecast?city=Oslo&days=3` (the forecast as JSON) and `GET /health`
(`Healthy`); both `/api` endpoints are counted by `RequestCounter`.

`GET /api/forecast` sends `ForecastQuery` through the dispatcher, the very handler the desktop app and
`-r "Forecast(...)"` run. A failed result becomes a problem response (`application/problem+json`, its `detail` the
error's message): an unknown city is 404 (`Unknown city Atlantis.`), `days` outside 1–14 is 400
(`days must be between 1 and 14.`) and a fault in the handler is 500. A missing or non-numeric `days` is ASP.NET's own
400 and never reaches the handler. The 500's `detail` is the exception's message, which suits a sample; a real app
would keep it to itself.

### The chart page

Open `http://localhost:5280/` in a browser: a city picker filled from `/api/cities` and three days of the chosen city,
temperature as a line (°C), rain as bars (mm) and cloud cover as a shaded area (%), each on its own axis, as in the
desktop app. The page asks `/api/forecast` again every five seconds, so a reading added with
`-r "AddReading(...)"` shows within a few seconds without a reload. A failed request keeps the last chart and shows the
problem's `detail` above it.

The page is `wwwroot/index.html`, served by `app.UseDefaultFiles(); app.UseStaticFiles();`, and it loads nothing from
the internet. It draws with Chart.js 4.6.3, vendored from npm (`npm pack chart.js@4`, which gave 4.6.3): only
`dist/chart.umd.js` and its MIT licence (`LICENSE.md`) are in `wwwroot/lib/chart.js/`. To update it, take both files
from the new version's package and change the version here; a test checks that this README names the vendored file's
version.

Commandeer is added in a few lines of `Program.cs`, and the handlers get the app's own registrations, so the endpoints
and the commands see the same store and the same counter:

```csharp
if (await CommandeerAttach.TryRunClientAsync(args)) return;                  // -r: the thin client, nothing built
var builder = WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args));
// ... the app's own services ...
builder.Services.AddCommandeer(typeof(ForecastQuery).Assembly, typeof(Program).Assembly).AddAttach();
var app = builder.Build();
// ... the app's own endpoints ...
app.MapAttachQueries();                                                      // every query, openly
app.MapAttach<AddReadingCommand>().RequireAuthorization("Ops");              // the app's own policy
await app.RunOrProcessAsync(args);                                           // -p: run here, no web server
```

The app references Commandeer only through `Commandeer.Asp`. Besides the library's commands it has its own query,
`Requests()`: how many `/api/cities` and `/api/forecast` requests it answered.

### From another window

While the app runs, a second window questions it with `-r` from the build output, and once it is stopped, runs lines
with `-p`. Queries are open to any caller the pipe admits (processes of the app's own account). `AddReading` needs the
`Ops` policy, which requires the role `Weather:OpsRole` names (`ops` by default, in `appsettings.json`): for a `-r`
caller the roles are the groups of its account, so the default refuses it with `Forbidden` and exit code 1. Window 1
therefore starts the app with a group the account has:

```powershell
$env:Weather__OpsRole = 'BUILTIN\Users'
dotnet run --project samples/Weather/WeatherWeb
```

```bash
Weather__OpsRole=$(id -gn) dotnet run --project samples/Weather/WeatherWeb
```

Window 2 goes to the build output and sends lines, in PowerShell or in bash. Each `-r` prints the JSON reply and sets
the exit code (A3, design D27): 0 success, 1 a failed result, 2 a line that does not parse, 70 no running app.

```powershell
cd samples/Weather/WeatherWeb/bin/Debug/net8.0
curl.exe http://localhost:5280/api/cities
curl.exe http://localhost:5280/api/cities
.\WeatherWeb.exe -r "Requests()"; $LASTEXITCODE                  # "value":2, then 0
.\WeatherWeb.exe -r "AddReading(Oslo, $(Get-Date -Format yyyy-MM-dd)T12:00, -4, 0, 100)"; $LASTEXITCODE    # 0
curl.exe "http://localhost:5280/api/forecast?city=Oslo&days=1"   # 12:00 is -4 °C, 0 mm, 100 %
.\WeatherWeb.exe -r "Forecast(Atlantis, 1)"; $LASTEXITCODE       # "code":"NotFound", then 1
.\WeatherWeb.exe -r "Forecast(Oslo"; $LASTEXITCODE               # "kind":"parseError", then 2
```

```bash
cd samples/Weather/WeatherWeb/bin/Debug/net8.0
curl http://localhost:5280/api/cities
curl http://localhost:5280/api/cities
./WeatherWeb -r "Requests()"; echo $?                            # "value":2, then 0
./WeatherWeb -r "AddReading(Oslo, $(date +%F)T12:00, -4, 0, 100)"; echo $?    # 0
curl "http://localhost:5280/api/forecast?city=Oslo&days=1"       # 12:00 is -4 °C, 0 mm, 100 %
./WeatherWeb -r "Forecast(Atlantis, 1)"; echo $?                 # "code":"NotFound", then 1
./WeatherWeb -r "Forecast(Oslo"; echo $?                         # "kind":"parseError", then 2
```

`Requests()` answers 2 on a fresh app with no page open: the counter the two HTTP calls changed, in the running
process (an open chart page adds one every five seconds). With the chart page open on Oslo, the reading shows at 12:00
within five seconds. Started without `Weather__OpsRole`, the same `AddReading` gives `"code":"Forbidden"` and 1, and
the forecast keeps its 12:00 hour.

Then stop the app in window 1 (Ctrl+C). `-p` runs a line in a new process with the app's services and configuration
and starts no web server, so nothing listens on the port; `-r` now finds no app:

```powershell
.\WeatherWeb.exe -p "Cities()"; $LASTEXITCODE                    # the cities, then 0
.\WeatherWeb.exe -r "Cities()"; $LASTEXITCODE                    # No running WeatherWeb accepts -r. ..., then 70
```

```bash
./WeatherWeb -p "Cities()"; echo $?                              # the cities, then 0
./WeatherWeb -r "Cities()"; echo $?                              # No running WeatherWeb accepts -r. ..., then 70
```

`WeatherWebProcessTests` does the same with real processes on both CI jobs: it starts the built `WeatherWeb` on a free
port (`WeatherWebProcess`), waits for `GET /health`, and runs `-r` (always with `--pid`) and `-p` as a second process
(`Cli`).
