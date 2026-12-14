# Booking sample

A hotel-booking console app built on Commandeer. **It is a sample, not part of the framework:** it
shows how an app uses Commandeer, and its smoke script is the framework's end-to-end check (plan section
8). No framework code may depend on its types.

| Project | What |
|---|---|
| `BookingData` | the in-memory data loaded from `hotels.json` and `bookings.json` |
| `BookingApp` | the booking services (availability, search) returning `Result` |
| `BookingUtils` | small helpers for the sample |
| `ConsoleBookingApp` | requests, handlers and validators, and `BookingTextFormatter`, the sample's own text for each outcome |
| `BookingAppTest`, `ConsoleBookingAppTest` | the sample's tests |

## Run it

```powershell
cd samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```

Then type, for example, `Help()`, `Search(H1, 30, SGL)`, `Availability(H1, 20240901-20240903, DBL)`,
`Exit()`. The banner shows once, then each line gets `✓` and its value, or `✗` and the error:

```
booking> Availa(H1, 20240901-20240902, DBL)
✓
20240901  3
20240902  3
booking> Search(ZZ, 5, SGL)
✗ [NotFound] Hotel with given id ZZ not found
```

## What it shows

* Typed queries and commands with handlers that hold only logic, and rules in validators.
* The app's own text: `BookingTextFormatter`, attached in `BookingConsole.Configure` (shared by `Main` and the
  tests) with `app.AddTextOutput(...)`. Lists are aligned columns (`TextTable`), help shows each command's
  usage and alias, the banner is written once in `OnStart`, and the prompt (`booking> `) comes from
  `config.json`. Without a formatter an app would print the built-in JSON.
* Planned polish (sample track 3.5.1): Ctrl+C, colours, history and
  completion (S5), the smoke script as a `-p` script and driving the running app from another window
  with `-r` (S6), and a walkthrough (S7).
* A fuller CQRS write and read side with events (S1–S3).
* Its target code at the MVP: [MVP samples, section 1](../../docs/commandeer-mvp-samples.md#1-booking-console).
* The desktop and ASP.NET hosts are shown by the separate weather samples (plan D1–D4 and W1–W3), not
  by this app.

The sample's earlier TODO list is covered by the [implementation plan](../../docs/commandeer-implementation-plan.md).
