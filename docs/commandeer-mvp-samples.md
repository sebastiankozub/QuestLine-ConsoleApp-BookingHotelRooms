# Commandeer MVP: the three demo apps in code

This is the **target**: how the three demo apps look once the MVP is done, written against the planned
API. It is the reference for the sample milestones (plan section 4) and the sample track (plan 3.5).
For what works **today**, read the [user guide](user-guide/README.md) instead.

The MVP is the set of slices the three demo apps need:
- M1–M4 complete;
- C4 from M5;
- N2, P2 and P8 from M6;
- C6 and R7 from M9;
- M10 for the booking console's comfort.

Each snippet names the slices that deliver it. Names are targets: a slice may refine them, and it updates
this page when it does.

| Demo app | Shows the layer | Packages |
|---|---|---|
| [Booking console](#1-booking-console) | structured console tools; automation with `-p`; `-r` and `--watch` into a running console | `Commandeer.App`, `Commandeer.Console`, `Commandeer.Cmd` |
| [Weather desktop](#3-weather-desktop-winforms) | the session inside a desktop app; typed results drawn as a chart; driven from a terminal | `Commandeer.Console`, `Commandeer.Cmd` |
| [Weather web](#4-weather-web-aspnet) | Commandeer added to an existing ASP.NET DI stack; `-r` and `-p` from a shell; a chart page on the same handlers | `Commandeer.Asp` |

The weather apps share one library of requests and handlers ([section 2](#2-weather-library-shared)), so the
same `Forecast(Oslo, 3)` runs in a text box, a terminal and a web page.

---

## 1. Booking console

**Milestones:** M1 (polished output), M3 (scripts, `-r`), M9 (events, `--watch`), M10 (comfort,
walkthrough). **Slices:** S1–S7, plus the framework slices named below.

### 1.1 Program

```csharp
using Commandeer.App;
using Commandeer.Cmd;
using Commandeer.Console;

public record BookingArgs(string Hotels, string Bookings);                  // --hotels <file> --bookings <file>

if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;  // R2: -r, nothing built (D26)

var app = CommandeerApp.CreateBuilder(args);
BookingArgs files;
try { files = app.Arguments<BookingArgs>(); }                               // N2, P2: every problem, then the usage
catch (StartupException ex) { Console.Error.WriteLine(ex.Message); return 64; }  // P2: as RunOrProcessAsync does

app.AddSettingsFile("config.json").AddSettingsFile($"config.{app.Environment}.json", optional: true); // P8
app.Options<UserInterfaceOptions>("UserInterface");                         // P8: IOptions<T> for handlers and the formatter
// P9: UserInterfaceOptionsValidator : AbstractValidator<UserInterfaceOptions>, found by the scan, runs before OnStart

app.Services.AddSingleton<IDataContext>(_ => new DataContext(files.Hotels, files.Bookings));
app.Services.AddSingleton<IBookingStore, FileBookingStore>();               // S1: write port
app.Services.AddSingleton<IAvailabilityReader, AvailabilityReadModel>();    // S2: read model kept current by events
app.OnStart(services => services.GetRequiredService<IDataContext>().Initialization);
app.OnStart(services => services.GetRequiredService<RunMode>() == RunMode.Prompt    // A3: the banner only at the prompt (D28)
    ? Console.Out.WriteAsync(BookingTextFormatter.Banner) : Task.CompletedTask);

app.AddTextOutput(Console.Out, new BookingTextFormatter());                  // H2a, S4: the app's own text
app.Console.Prompt = "booking> ";                                           // H2a; colours and history: A4, A6, S5
app.EnableAttach();                                                         // R1: reachable from another window
app.MapAttachAll().Require(AttachChecks.SameUser);                         // R8: a local tool maps everything (D32)
app.MapWatchAll();                                                          // R7: and its events

return await app.RunOrProcessAsync();                                       // -p runs and exits, else the prompt (A3, D26)
```

Started without `--hotels` (design D50), the app writes to stderr and exits 64 before anything is built:

```text
Startup arguments are not valid:
  --hotels is missing.
Usage: ConsoleBookingApp --hotels <hotels> --bookings <bookings>
```

`app.Environment` is `--environment`, else `DOTNET_ENVIRONMENT`, else `Production`; a relative settings path is found next to
the app (`AppContext.BaseDirectory`). A setting that a validator refuses (P9) stops it the same way, prefixed with its section
(`UserInterface: ...`).

### 1.2 A command with an event

```csharp
/// <summary>Books a room for a stay; returns the booking id.</summary>
[ConsoleCommand(Usage = "Book(hotelId, yyyyMMdd-yyyyMMdd, roomType)")]
public record BookRoomCommand(string HotelId, DateRange Stay, string RoomType) : ICommand<string>;

public record RoomBooked(string HotelId, DateRange Stay, string RoomType, string BookingId) : IEvent;  // C6

public class BookRoomValidator : AbstractValidator<BookRoomCommand>                          // C4
{
    public BookRoomValidator() => RuleFor(c => c.Stay.To).GreaterThan(c => c.Stay.From).WithMessage("stay: at least one night");
}

public class BookRoomHandler(IBookingStore store, IAvailabilityReader availability, IEventCollector events)
    : ICommandHandler<BookRoomCommand, string>                                                // S1
{
    public async Task<Result<string>> HandleAsync(BookRoomCommand c, CancellationToken ct)
    {
        if (!availability.HasFreeRoom(c.HotelId, c.Stay, c.RoomType))
            return Error.Conflict($"No free {c.RoomType} room in {c.HotelId} for {c.Stay}.");   // C1

        var id = await store.AddAsync(c.HotelId, c.Stay, c.RoomType, ct);
        events.Raise(new RoomBooked(c.HotelId, c.Stay, c.RoomType, id));                     // published after success
        return id;
    }
}
```

### 1.3 Its own text

```csharp
sealed class BookingTextFormatter(IReadOnlyDictionary<string, string> aliases) : IOutputFormatter   // H2a, S4
{
    public string Format(SessionOutcome outcome) => outcome switch
    {
        { Result.IsFailure: true } => $"✗ {outcome.Result.Error}",                         // first: a failed exit too; [Code] Message, details
        { Kind: OutcomeKind.Help } => Block(TextTable.Of(Commands(outcome), c => c.Usage, c => aliases.GetValueOrDefault(c.Name, ""))),
        { Kind: OutcomeKind.Exit } => "",                                                     // nothing to say on leaving
        { Result.Value: IReadOnlyList<HotelSummary> [] } => "✓ none",
        { Result.Value: IReadOnlyList<HotelSummary> hotels } => Block(TextTable.Of(hotels, h => h.Id, h => h.Name, h => h.Rooms)),
        { Result.Value: AvailabilityResponse a } => Block(string.Join(Environment.NewLine, a.Days.Select(d => $"{d.Day:yyyyMMdd}  {d.Free}"))),
        { Result.Value: Unit } => "✓",
        _ => $"✓ {outcome.Result.Value}",
    };

    static string Block(string text) => "✓" + Environment.NewLine + text;                    // lists and tables below the check mark
}
```

### 1.4 At the prompt

```
CONSOLE BOOKING APP                                     ← banner once (S4)
booking> Hotels()
✓
Id  Name              Rooms  Types
H1  Hotel California  6      SGL, DBL
booking> Book(H1, 20270115-20270117, SGL)
✓ B-0042
booking> Book(H1, 20270115-20270117, SGL)
✗ [Conflict] No free SGL room in H1 for 20270115-20270117.
booking> Serch(H1, 30, SGL)
✗ Command 'Serch' not found. Did you mean Search? Usage: Search(hotelId, daysAhead, roomType) Try Help().
```

Tab completes names, aliases and enum values, arrows recall history, and Ctrl+C cancels a long command
(A2, A6, S5).

Ctrl+C while a command runs cancels it ("BookRoom was cancelled.") and returns to the prompt; at an idle prompt the first Ctrl+C prints "Press Ctrl+C again to exit." and a second within 2 s leaves. A handler that throws shows "An unexpected error occurred (id 3f2a9c1b).", and the same id marks the full exception in the log, which the sample writes to stderr (design D37).

### 1.5 From a script, in CI

```powershell
ConsoleBookingApp --hotels hotels.json --bookings bookings.json -p --script scripts/smoke.cmdr --continue
echo $LASTEXITCODE        # 0 all succeeded; 1 a failed result; 2 a parse error; 70 unexpected;
                          # 64 Commandeer's switches misused (A3, D27) or bad startup arguments (P2)
```

`scripts/smoke.cmdr` replaces the manual smoke list (S6), and a test runs it in CI. It holds all ten lines
of the plan's section 8, error cases included, so the test runs it with `--continue`, compares the output
with `smoke.expected.txt` and expects exit 2, the first failure's code (D27, D33). Some of its lines:

```
Search(H1, 30, SGL)
Availability(H1, 20270115, SGL)
Hotels()
```

A `-p` run stopped with Ctrl+C exits 130, so a script can tell a cancelled run from a failed one (1); the sample's log lines go to stderr, so stdout stays JSON (design D37).

### 1.6 From another window

```powershell
# window 2, while the booking console runs in window 1
ConsoleBookingApp -r "Bookings(H1)"                  # runs inside window 1's process, prints JSON (R2)
ConsoleBookingApp -r                                 # a prompt ConsoleBookingApp[<pid>]> driving window 1 (R3)
ConsoleBookingApp -r --watch RoomBooked              # streams RoomBooked events as JSON lines (R7)
```

Decided before the M3 night run (design D34): `-r` waits up to 60 s for each reply (`--timeout <seconds>`,
`0` for none), then writes "The running app did not reply within <n> s." and exits 70; an instance still busy
after the 5 s connect gets a message of its own, also 70.

```
{"event":"RoomBooked","time":"2027-01-10T09:12:03Z","data":{"hotelId":"H1","stay":"20270115-20270117","roomType":"SGL","bookingId":"B-0042"}}
```

### 1.7 A test

```csharp
var run = await CommandeerTest.RunAsync(["Book(H1, 20270115-20270117, SGL)"],                // X1
    services => services.AddSingleton<IBookingStore>(new InMemoryBookingStore()));

Assert.That(run.Outcomes.Single().Result.Value, Is.EqualTo("B-0001"));
```

---

## 2. Weather library (shared)

**Slice:** D1 (done; events added with C6). One class library, `samples/Weather/WeatherSample`, referenced by
both weather apps. It needs only `Commandeer.Cqrs.Abstractions`, the DI abstractions and FluentValidation
12.0.0, which C4 added: its validators are `AbstractValidator<T>` classes (shown below). Forecasts cover whole days from today's local midnight,
taken from a `TimeProvider`; a reading replaces the hour it falls in.

```csharp
public sealed record HourlyWeather(DateTime Time, double TemperatureC, double RainMm, int CloudCoverPercent);
public sealed record WeatherForecast(string City, IReadOnlyList<HourlyWeather> Hours);

public sealed record ForecastQuery(string City, int Days) : IQuery<WeatherForecast>;        // Forecast(Oslo, 3)
public sealed record CitiesQuery : IQuery<IReadOnlyList<string>>;                            // Cities()
public sealed record AddReadingCommand(string City, DateTime Time, double TemperatureC, double RainMm, int CloudCoverPercent)
    : ICommand;                                                                              // AddReading(Oslo, 2027-01-10T12:00, 3.5, 0.2, 80)
public record ReadingAdded(string City, HourlyWeather Reading) : IEvent;                    // C6

public interface IWeatherStore                                    // public: a host such as W1 may register its own
{
    IReadOnlyList<string> Cities { get; }
    bool Knows(string city);
    WeatherForecast Forecast(string city, int days);              // deterministic, seeded per city and date
    void Add(string city, HourlyWeather reading);
}

internal sealed class ForecastValidator : AbstractValidator<ForecastQuery>          // C4
{
    public ForecastValidator() =>
        RuleFor(q => q.Days).InclusiveBetween(1, 14).WithMessage("days must be between 1 and 14.");
}
// AddReadingValidator: temperature and rain finite, rain not negative, cloud cover 0–100, a detail per bad field

internal sealed class ForecastHandler(IWeatherStore store) : IQueryHandler<ForecastQuery, WeatherForecast>
{
    public Task<Result<WeatherForecast>> HandleAsync(ForecastQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult<Result<WeatherForecast>>(store.Knows(query.City)
            ? store.Forecast(query.City, query.Days)
            : Error.NotFound($"Unknown city {query.City}."));
}

public static class WeatherServices
{
    public static IServiceCollection AddWeatherSample(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);            // a host or test may bring its own clock
        services.TryAddSingleton<IWeatherStore, GeneratedWeatherStore>();   // a host's own store wins
        return services;
    }
}
```

---

## 3. Weather desktop (WinForms)

**Milestones:** M2 (D1, D2), M3 (D4). **Framework:** H3 embedding, H2a sinks, R1–R3 attach.

### 3.1 The form

```csharp
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // D4: -r runs as a client before any form exists; Cmd attaches to the parent console (D26, D33)
        if (CommandeerAttach.TryRunClientAsync(args).GetAwaiter().GetResult()) return Environment.ExitCode;

        ApplicationConfiguration.Initialize();
        Application.Run(new ForecastForm(args));
        return 0;
    }
}

public partial class ForecastForm(string[] args) : Form
{
    private ICommandSession? _session;

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        var app = CommandeerApp.CreateBuilder(args);
        app.Services.AddWeatherSample();
        app.EnableAttach();                                             // D4: reachable from a terminal
        app.MapAttachAll();                                             // R1: every request, explicitly; the pipe
                                                                        //     admits only this account (D32)
        app.MapWatchAll();                                              // R7

        var output = app.AddEventOutput();                              // H3: a sink raising Written
        output.Written += Show;                                         // called on the UI thread

        _session = await app.BuildSessionAsync(typeof(ForecastQuery).Assembly);   // no console
        input.AutoCompleteCustomSource.AddRange(Completions.From(_session.Commands));   // Forecast( ...
    }

    private async void Input_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && _session is { IsClosed: false })
            await _session.ExecuteAsync(input.Text);                    // the outcome arrives in Show
    }

    // every outcome: typed in the box, or sent with -r from another window (R1)
    private void Show(SessionOutcome outcome)
    {
        log.Items.Add(OutcomeLog.Line(outcome));                        // ✓ line, or ✗ line: error (details)

        if (ForecastChartModel.TryFrom(outcome) is { } model)           // D2: a failure or another value
            chart.Show(model);                                          //     keeps the old chart
    }
}
```

### 3.2 The chart model, tested without UI

```csharp
public record ForecastChartModel(
    string City,                              // the chart's title
    IReadOnlyList<DateTime> Times,
    IReadOnlyList<double> TemperatureC,       // line, left axis
    IReadOnlyList<double> RainMm,             // bars, right axis
    IReadOnlyList<int> CloudCoverPercent)     // shaded area, 0–100 %
{
    public static ForecastChartModel From(WeatherForecast f) => new(
        f.City, f.Hours.Select(h => h.Time).ToList(), f.Hours.Select(h => h.TemperatureC).ToList(),
        f.Hours.Select(h => h.RainMm).ToList(), f.Hours.Select(h => h.CloudCoverPercent).ToList());

    // what the chart shows for an outcome: a forecast's model, or null to keep the chart as it is
    public static ForecastChartModel? TryFrom(SessionOutcome outcome) =>
        outcome.Result is { IsSuccess: true, Value: WeatherForecast forecast } ? From(forecast) : null;
}
```

`chart.Show(model)` draws the three series with ScottPlot.WinForms 5 (chosen in D2): temperature as a line on
the left axis, rain as bars on the right axis and cloud cover as a shaded area on a second right axis
(0–100 %). `OutcomeLog.Line` and `Completions.From` are plain functions too, so the log text and the
auto-complete list are tested without a window (`WeatherDesktopTest`). The form disposes the session in
`OnFormClosing` (cancel, await `DisposeAsync`, close again) and closes itself after `Exit()`.

### 3.3 Driven from a terminal

```powershell
WeatherDesktop.exe -r "Forecast(Bergen, 5)"                                  # the running window redraws its chart
WeatherDesktop.exe -r "AddReading(Bergen, 2027-01-10T12:00, 3.5, 0.2, 80)"   # allowed: the app mapped it
WeatherDesktop.exe -r --watch ReadingAdded
```

Decided before the M3 night run (design D33): a WinForms exe (`WinExe`) has no console of its own, so in
client mode `CommandeerAttach.TryRunClientAsync` attaches to the parent terminal's console
(`AttachConsole(ATTACH_PARENT_PROCESS)`), for every WinForms or WPF app, and the JSON reply appears there.
A shell doesn't wait for a GUI exe, so the README shows piping it, which makes the shell wait and set the
exit code:

```powershell
WeatherDesktop.exe -r "Forecast(Bergen, 5)" | Out-Host; $LASTEXITCODE
```

The remote line runs on the form's UI thread (the context captured when the session was built, D30), so
`Show` draws the chart as it does for a typed line.

---

## 4. Weather web (ASP.NET)

**Milestone:** M4 (W1–W3; R7 for `--watch`). **Framework:** N4 and R4 (`Commandeer.Asp`), R0 spike answers.

### 4.1 Program: an existing app first, then three lines

```csharp
using Commandeer.Asp;

if (await CommandeerAttach.TryRunClientAsync(args)) return;                       // -r: thin client, nothing built (R2, R4)

var builder = WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args));

// the app's own DI stack, as it was before Commandeer (W1)
builder.Services.AddWeatherSample();
builder.Services.AddSingleton<RequestCounter>();
builder.Services.Configure<WeatherOptions>(builder.Configuration.GetSection("Weather"));
builder.Services.AddHealthChecks();
builder.Services.AddAuthorization(o => o.AddPolicy("Ops", p => p.RequireRole("ops")));   // the app's own policies

// added for Commandeer: the same handlers, the same singletons
builder.Services.AddCommandeer(typeof(ForecastQuery).Assembly, typeof(Program).Assembly)
                .AddAttach();                                                // the pipe as a hosted service

var app = builder.Build();

app.MapGet("/api/forecast", async (string city, int days, IQueryDispatcher queries, RequestCounter counter) =>
{
    counter.Increment();
    var result = await queries.QueryAsync(new ForecastQuery(city, days));    // same handler as the desktop
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Problem(result.Error.Message, statusCode: result.Error.Code switch
          {
              Error.NotFoundCode => 404,
              Error.ValidationCode => 400,
              _ => 500,
          });
});
app.MapHealthChecks("/health");
app.MapAttachQueries();                                                      // R1: every query, to any identified caller
app.MapAttach<AddReadingCommand>().RequireAuthorization("Ops");              // R9: the same policy as an endpoint
app.MapWatch<ReadingAdded>().RequireAuthorization("Ops");                    // R7, R9
app.UseDefaultFiles(); app.UseStaticFiles();                                 // / is wwwroot/index.html: the chart page (W2)

await app.RunOrProcessAsync(args);                                           // -p: run here and exit, no Kestrel
```

Decided before the M4 night run (design D35): until events and watching land (C6, R7, in M9) the app leaves out the `MapWatch<ReadingAdded>()` line, and 4.3 its `--watch` command. The `Ops` policy takes its role from configuration, `RequireRole(WeatherOptions.OpsRole)` with `Weather:OpsRole` (default `ops`), so the tests can name a group their account has. The app listens on `http://localhost:5280` unless `--urls` says otherwise.

An investigation query that lives in the web app itself:

```csharp
public record RequestsQuery : IQuery<int>;                                   // Requests()

public class RequestsHandler(RequestCounter counter) : IQueryHandler<RequestsQuery, int>
{
    public Task<Result<int>> HandleAsync(RequestsQuery q, CancellationToken ct) => Task.FromResult<Result<int>>(counter.Value);
}
```

### 4.2 The chart page

```js
// wwwroot/index.html, Chart.js vendored in wwwroot/lib; refreshes so -r changes appear (W2)
async function draw(city) {
  const f = await (await fetch(`/api/forecast?city=${city}&days=3`)).json();
  chart.data.labels = f.hours.map(h => h.time.slice(5, 16));
  chart.data.datasets = [
    { type: 'line', label: 'Temperature °C', data: f.hours.map(h => h.temperatureC), yAxisID: 'c' },
    { type: 'bar',  label: 'Rain mm',        data: f.hours.map(h => h.rainMm),       yAxisID: 'mm' },
    { type: 'line', label: 'Clouds %',       data: f.hours.map(h => h.cloudCoverPercent), yAxisID: 'pct', fill: true },
  ];
  chart.update();
}
setInterval(() => draw(citySelect.value), 5000);
```

Chart.js 4.x is vendored with `npm pack chart.js@4` (`dist/chart.umd.js` and its licence in `wwwroot/lib/chart.js/`); the Weather README names the exact version (design D35).

### 4.3 From a shell

```powershell
# the web app is running
WeatherWeb -r "Requests()"                                               # sees the counter the HTTP calls changed
WeatherWeb -r "AddReading(Oslo, 2027-01-10T12:00, -4, 0, 100)"           # the chart page shows it on its next refresh
WeatherWeb -r --watch ReadingAdded                                       # R7

# the web app is stopped
WeatherWeb -p "Cities()"                                                 # runs with the app's DI and config, starts no web server
```

When the app runs under another account (an IIS application pool, a service account), an operator in its operators group names that account: `WeatherWeb -r --app-account "IIS AppPool\WeatherWeb" "Requests()"` (R11, design D35). A name that does not resolve gives "Unknown account '<name>' given to --app-account." and 64.

### 4.4 The integration test

```csharp
await using var app = await WeatherWebProcess.StartAsync();               // W3: real Kestrel on a free port
var noon = DateTime.Today.AddHours(12);                                   // read once for the whole test
var reading = TestReading.At(noon);                                       // -4 °C, 5 mm, 100 %: never generated
var before = await NoonInOsloAsync(app, noon);                            // GET /api/forecast?city=Oslo&days=1, its 12:00 hour
Assert.That(before, Is.Not.EqualTo(reading));

var added = await Cli.RunAsync("-r", TestReading.Line(noon), "--pid", app.Id.ToString());   // AddReading(Oslo, <today>T12:00, -4, 5, 100)
var after = await NoonInOsloAsync(app, noon);

Assert.That(added.Code, Is.EqualTo(0), added.Error);
Assert.That(after, Is.EqualTo(reading));
```

`WeatherWebProcess` runs the built apphost from the test output folder and `Cli.RunAsync(args)` runs it again as a
second process, returning the exit code, stdout and stderr (`WeatherWebProcessTests`, W3). The test takes a free port,
starts the built app with `--urls http://127.0.0.1:<port>` and `Weather__OpsRole` set to a group the test account
has, waits for `GET /health`, and passes `--pid` to every `-r` (design D35). The reading it adds has more rain than
the generator ever makes (at most 2.6 mm), and the test checks that the hour differs before it adds the reading, so
it fails whenever the reading is not added (F24). It runs on both CI jobs and in `nightctl gate -Linux`.

---

## 5. What the MVP must provide

Every row is something at least one demo app above uses. When all rows are done, the MVP is complete.

| Need | API | Slices | Milestone | Used by |
|---|---|---|---|---|
| typed startup arguments, settings files, options | `app.Arguments<T>()`, `app.AddSettingsFile`, `app.Options<T>` | N2, P2, P8 | M6 | booking |
| command and query dispatch | `ICommandDispatcher`, `IQueryDispatcher` | C0 (done) | M1 | web |
| error codes with details | `Error.Conflict`, details | C1 | M1 | booking, web |
| outputs as typed objects | `IOutputFormatter`, `app.AddTextOutput`, JSON default | H2a, H2b | M1 | all |
| polished app text | `BookingTextFormatter` | S4 | M1 | booking |
| the session inside another app | `app.BuildSessionAsync`, `app.AddEventOutput`, `services.AddCommandeer` | H3 | M2 | desktop, web |
| `-p` lines and scripts with exit codes | `-p`, `--script`, codes 0/1/2/70 | N3, A3, A9 | M3 | booking, web |
| `-r` into a running app | `app.EnableAttach`, `MapAttach`, `-r` | R1, R2, R3 | M3 | all |
| who may attach | `Require(...)`, `RequireAuthorization(policy)`, `ICaller`, audit events | R8, R9 | M3, M4 | all |
| ASP.NET without a second web server | `CommandeerAttach`, `AddAttach`, `RunOrProcessAsync` | R0, N4, R4 | M4 | web |
| validation with FluentValidation | `AbstractValidator<T>` | C4 | M5 | all |
| events | `IEvent`, `IEventCollector`, `IEventHandler<T>` | C6 | M5 | booking, weather |
| watching events | `-r --watch` | R7 | M9 | all |
| console comfort | Ctrl+C, colours, history, completion | A2, A4, A6, S5 | M5, M10 | booking |
| test helper | `CommandeerTest.RunAsync` | X1 | M8 | booking |
