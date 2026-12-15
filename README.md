# Commandeer

**Text and attach access to your CQRS handlers.** Write a request record and a handler, and Commandeer
turns lines like `ListOrders(C42, 30)` into typed requests and hands back typed results.

## Where the value is

The CQRS core makes things easier: every operation becomes a typed request with one handler, failures
are values, and the core stays small, standard and free of licence risk. **Most of the value is in the
layers above it**, and each can be used on its own:

| Layer | Packages | Use it to |
|---|---|---|
| Structured console tools | `Commandeer.App`, `Commandeer.Console` | build a console app or internal tool with typed arguments and commands, validation, help and tests, as quickly as a script |
| Automation and CI | `Commandeer.Cmd` | run the app's own handlers from scripts and CI with `-p`, exit codes and JSON |
| Inspecting live apps | `Commandeer.Cmd`, `Commandeer.Asp` | run a line inside a running console, desktop or ASP.NET app with `-r`, and watch its events |

The layers don't each reinvent things. They reuse the same components: **text into handlers** (one
parser, one binder, one session, so a line behaves the same at a prompt, in a text box, in a script and
over `-r`) and **outputs** (every result as a typed object to every attached sink: JSON, your own
formatter, a chart, a log, a watching terminal). The code is in the five `Commandeer.*` projects below, named
after their planned packages (`Commandeer.App` comes later). More in the
[design](docs/commandeer-framework-design.md#positioning-where-the-value-is).

Where it is going (see the [design](docs/commandeer-framework-design.md#direction)):

* **A framework, not an app.** The hotel-booking app in `samples/BookingApp` is only a sample.
* **Text commands wherever the app runs.** A console app of its own, or inside any other app (a desktop
  app, a service, a web app), driven from a terminal in another window with `-r` (the running instance)
  or `-p` (a new process).
* **ASP.NET as a host.** An ASP.NET app adds a few commands next to its own pipeline and is questioned
  from a shell ([investigation](docs/commandeer-aspnet.md)).
* **Output in standard formats or your own.** Results stay C# objects until a formatter makes text of
  them: JSON is built in and the default; apps inject their own formatters.

| Folder | What |
|---|---|
| [Commandeer.Cqrs.Abstractions](Commandeer.Cqrs.Abstractions) | contracts shared by everything: requests, handlers, `ICommandDispatcher`, `IQueryDispatcher`, `IDispatcher`, `Result`, `Error` |
| [Commandeer.Cqrs](Commandeer.Cqrs) | the cqrs segment: dispatcher and handler registration |
| [Commandeer.Console](Commandeer.Console) | the app and params segments: app builder, session, console host, parser, binder |
| `Commandeer.Cmd` | running from another window: the `-p` runner, the attach pipe and the `-r` client (plan slices A3, A9, R1–R3, R8 and R0; Console stays free of them) |
| `Commandeer.Asp` | generic-host and ASP.NET hosting on top of Cmd and `Microsoft.Extensions.Hosting`, without the ASP.NET Core shared framework so workers can use it too; `services.AddAttach()`, `host.MapAttach<T>()` and `host.RunOrProcessAsync(args)` (R4); attach authorization comes with R9 |
| `*Tests` | the framework's tests; `Commandeer.Architecture.Tests` checks the package graph |
| [samples/BookingApp](samples/BookingApp) | a sample only: a hotel-booking console app built on Commandeer, with its own tests |
| `samples/Weather` | planned (plan 3.5.2, 3.5.3): a shared weather library, a WinForms app that draws a typed query as a chart, and an ASP.NET app questioned with `-r` and `-p` |
| `samples/HelloCommandeer` | planned (plan slice X2): the smallest app, one query, one command and one test, and the source of the `dotnet new` template |
| `samples/HotelCalifornia` | planned (plan slice S4b), on hold: a second console sample, a creepy test app in docker compose where a background service keeps extending your stay |
| [docs/user-guide](docs/user-guide) | **the user guide**: how to build an app on Commandeer today |
| [docs](docs) | design, implementation plan, the cqrs status and the ASP.NET investigation |

## Documentation

* **Building an app on Commandeer?** Start with the [user guide](docs/user-guide/README.md):
  [getting started](docs/user-guide/getting-started.md), then requests and handlers, results and errors,
  the shell, the dispatcher on its own, and testing.
* **API reference.** Every public member of the framework has XML doc comments, so IntelliSense shows
  them, and the build writes them to an XML file next to each assembly.
* **Working on the framework itself?** [Commandeer.Console/README.md](Commandeer.Console/README.md) gives the
  overview and current status, the [design](docs/commandeer-framework-design.md) explains the why,
  and the [implementation plan](docs/commandeer-implementation-plan.md) lists the milestones.

```powershell
dotnet build
dotnet test
cd samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```
