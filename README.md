# QuickConsole

**Text and attach access to your CQRS handlers.** Write a request record and a handler, and QuickConsole
turns lines like `ListOrders(C42, 30)` into typed requests and hands back typed results.

Where it is going (see the [design](docs/quickconsole-framework-design.md#direction)):

* **Not another mediator.** What QuickConsole adds is reaching handlers through text, from a prompt, a
  script or another window. Its own CQRS core is the default and works on its own. It stays small and
  standard (separate command and query dispatch, behaviours, events) and free of licence risk.
* **A framework, not an app.** The hotel-booking app in `samples/BookingApp` is only a sample.
* **Text commands wherever the app runs.** A console app of its own, or inside any other app (a desktop
  app, a service, a web app), driven from a terminal in another window with `-r` (the running instance)
  or `-p` (a new process).
* **ASP.NET as a host.** An ASP.NET app adds a few commands next to its own pipeline and is questioned
  from a shell ([investigation](docs/quickconsole-aspnet.md)).
* **Output in standard formats or your own.** Results stay C# objects until a formatter makes text of
  them: JSON is built in and the default; apps inject their own formatters.

| Folder | What |
|---|---|
| [QuickConsole.Abstractions](QuickConsole.Abstractions) | contracts shared by everything: requests, handlers, `IDispatcher`, `Result`, `Error` |
| [QuickConsole.Cqrs](QuickConsole.Cqrs) | the cqrs segment: dispatcher and handler registration |
| [QuickConsole](QuickConsole) | the app and params segments: app builder, session, console host, parser, binder |
| `*Test` | the framework's tests |
| [samples/BookingApp](samples/BookingApp) | a sample only: a hotel-booking console app built on QuickConsole, with its own tests |
| [docs/user-guide](docs/user-guide) | **the user guide**: how to build an app on QuickConsole today |
| [docs](docs) | design, implementation plan, the cqrs status and the ASP.NET investigation |

## Documentation

* **Building an app on QuickConsole?** Start with the [user guide](docs/user-guide/README.md):
  [getting started](docs/user-guide/getting-started.md), then requests and handlers, results and errors,
  the shell, the dispatcher on its own, and testing.
* **API reference.** Every public member of the framework has XML doc comments, so IntelliSense shows
  them, and the build writes them to an XML file next to each assembly.
* **Working on the framework itself?** [QuickConsole/README.md](QuickConsole/README.md) gives the
  overview and current status, the [design](docs/quickconsole-framework-design.md) explains the why,
  and the [implementation plan](docs/quickconsole-implementation-plan.md) lists the milestones.

```powershell
dotnet build
dotnet test
cd samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```
