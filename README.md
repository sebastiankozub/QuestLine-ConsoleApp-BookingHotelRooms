# QuickConsole

A .NET framework for triggering CQRS handlers with text commands: write a request record and a handler,
and QuickConsole turns lines like `ListOrders(C42, 30)` into typed requests and hands back typed results.

Where it is going (see the [design](docs/quickconsole-framework-design.md#direction)):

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
| [docs](docs) | design, implementation plan, the cqrs status and the ASP.NET investigation |

Start with [QuickConsole/README.md](QuickConsole/README.md) for usage as it is today, and the
[implementation plan](docs/quickconsole-implementation-plan.md) for the milestones.

```powershell
dotnet build
dotnet test
cd samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```
