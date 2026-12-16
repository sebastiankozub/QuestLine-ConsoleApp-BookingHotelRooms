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

## From a script

`scripts/smoke.cmdr` holds the sample's smoke check (plan section 8): one line per command, `#` lines are
comments. Run it with `-p --script`; no banner and no prompt, each line's outcome in the booking text:

```powershell
cd samples\BookingApp\ConsoleBookingApp
dotnet run --no-launch-profile -- --hotels hotels.json --bookings bookings.json --environment Development -p --script ../scripts/smoke.cmdr --continue
$LASTEXITCODE   # 2
```

`--environment Development` (or `$env:DOTNET_ENVIRONMENT = "Development"`) adds `config.Development.json` after
`config.json`; without either the environment is `Production` and `config.Production.json` is added. The files take
the generic host's environment names. They are read next to the app, so the app also starts from another folder. A
setting can be overridden on the command line: `--UserInterface:CommandPrompt "hi> "` changes the prompt.

Without `--continue` the run stops at the first failure. The exit code is the first failure's: 0 when every line
succeeds, 1 for a failed result, 2 for a parse error (here `Availability(H1, 2027, SGL)`), 70 for an unexpected
one, 64 for misused switches. Add `--output json` for one JSON line per line instead of the booking text.
`SmokeScriptTests` runs the same script with a fixed clock and compares its output with
`scripts/smoke.expected.txt`, so the check runs with `dotnet test` in CI.

Log lines (`app.Logging.AddConsole(...)` in `ConsoleBookingAppEntry`) go to stderr, so stdout stays the outcomes only;
`Logging:LogLevel:Default` in `config.json` is `Warning`, so a run shows a warning for each failed line, such as
"SearchQuery ended with NotFound in 3 ms.", and nothing for the lines that succeed.

## From another window

While the console runs with its prompt open, a second terminal can drive it. Run it from the same folder with
`--no-build` (the running console holds its build output); it needs no `--hotels`, `--bookings` or
`--environment`, as nothing of the app is built:

```powershell
cd samples\BookingApp\ConsoleBookingApp
dotnet run --no-build --no-launch-profile -- -r "Hotels()"
dotnet run --no-build --no-launch-profile -- -r
```

`-r "line"` (repeated, or `-r --script file`) runs each line in the running console, prints its JSON reply and exits
with the same codes as `-p`; the running console shows the outcome in its own text. `-r` alone opens a prompt
`ConsoleBookingApp[<pid>]> ` that sends each line typed; `Help()` lists the commands it may run, and `Exit()` leaves
the prompt while the console keeps running. With several consoles open, choose one with `--pid <pid>`. Only the same
user can attach (`app.MapAttachAll().Require(AttachChecks.SameUser)` in `Main`).

## What it shows

* Typed queries and commands with handlers that hold only logic, and rules in validators.
* The app's own text: `BookingTextFormatter`, attached in `BookingConsole.Configure` (shared by `Main` and the
  tests) with `app.AddTextOutput(...)`. Lists are aligned columns (`TextTable`), help shows each command's
  usage and alias, the banner is written once in `OnStart`, and the prompt (`booking> `) comes from
  `config.json`. Without a formatter an app would print the built-in JSON.
* Planned polish (sample track 3.5.1): Ctrl+C, colours, history and
  completion (S5), and a walkthrough (S7).
* A fuller CQRS write and read side with events (S1–S3).
* Its target code at the MVP: [MVP samples, section 1](../../docs/commandeer-mvp-samples.md#1-booking-console).
* The desktop and ASP.NET hosts are shown by the separate weather samples (plan D1–D4 and W1–W3), not
  by this app.

The sample's earlier TODO list is covered by the [implementation plan](../../docs/commandeer-implementation-plan.md).
