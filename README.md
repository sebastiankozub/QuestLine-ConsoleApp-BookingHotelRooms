# QuickConsole

A framework for building interactive .NET console apps quickly on CQRS: write a request record and a
handler, and QuickConsole turns lines like `Search(H1, 30, SGL)` into typed requests.

| Folder | What |
|---|---|
| [QuickConsole.Abstractions](QuickConsole.Abstractions) | contracts shared by everything: requests, handlers, `IDispatcher`, `Result`, `Error` |
| [QuickConsole.Cqrs](QuickConsole.Cqrs) | the cqrs segment: dispatcher and handler registration |
| [QuickConsole](QuickConsole) | the app and params segments: app builder, prompt loop, shell contract, parser, binder |
| `*Test` | the framework's tests |
| [samples/BookingApp](samples/BookingApp) | a hotel-booking console app built on QuickConsole, with its own tests |
| [docs](docs) | design, implementation plan and the CQRS status |

Start with [QuickConsole/README.md](QuickConsole/README.md) for usage, and
[docs/quickconsole-framework-design.md](docs/quickconsole-framework-design.md) for where it is going.

```powershell
dotnet build
dotnet test
cd samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```
