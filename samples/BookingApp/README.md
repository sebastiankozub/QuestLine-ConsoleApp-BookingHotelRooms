# Booking sample

A hotel-booking console app built on QuickConsole. **It is a sample, not part of the framework:** it
shows how an app uses QuickConsole, and its smoke script is the framework's end-to-end check (plan section
8). No framework code may depend on its types.

| Project | What |
|---|---|
| `BookingData` | the in-memory data loaded from `hotels.json` and `bookings.json` |
| `BookingApp` | the booking services (availability, search) returning `Result` |
| `BookingUtils` | small helpers for the sample |
| `ConsoleBookingApp` | requests, handlers and validators, and `BookingShell`, the sample's own presentation |
| `BookingAppTest`, `ConsoleBookingAppTest` | the sample's tests |

## Run it

```powershell
cd samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```

Then type, for example, `Help()`, `Search(H1, 30, SGL)`, `Availability(H1, 20240901-20240903, DBL)`,
`Exit()`.

## What it shows

* Typed queries and commands with handlers that hold only logic, and rules in validators.
* The app's own text: today `BookingShell`; after plan slice H2 a `BookingTextFormatter` injected into
  the framework, next to the built-in JSON output.
* Later samples built on the same handlers (plan): a WinForms app (H4), driving the running app from
  another window with `-r` (R3), and an ASP.NET app questioned with `-r` and `-p` (R5).
* A fuller CQRS write and read side with events (sample track S1–S3).

The sample's earlier TODO list is covered by the [implementation plan](../../docs/quickconsole-implementation-plan.md).
