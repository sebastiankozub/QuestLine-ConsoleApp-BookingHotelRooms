# P2 Startup-argument records

Status: done
Plan row: | P2 Startup-argument records | `app.Arguments<T>()` binds `--name value` to a record with the same binder; usage line built from the record. Missing, unknown and badly typed arguments fail before startup. The booking app uses `BookingArgs`. Decided before the M6 night run (design D50): once per builder; `BookingsFile` is `--bookingsFile`, ignoring case, no kebab-case; a key with `:` is configuration, Commandeer's own switches and `--environment` are left out, any other key the record lacks is unknown; a `bool` needs a value. Every problem at once in the public `StartupException` (`Problems`, `Usage`), message: `Startup arguments are not valid:`, then one indented line each (`  --hotels is missing.`, `  'abc' is not a valid whole number for --nights.`, `  --colour is not an argument of this app.`), then `Usage: ConsoleBookingApp --hotels <hotels> --bookings <bookings> [--nights <nights>]` (entry assembly's name, parameter names as placeholders, optional in brackets). `RunOrProcessAsync` catches it, writes the message to stderr and returns 64; the booking `Main` does the same for `Arguments<T>()`. | M | N2 | tests: missing, invalid, optional, case-insensitive; booking app starts as before; unknown key, a `:` key and Commandeer's switches not unknown, all problems in one message with the exact text, a second `Arguments<T>()` call refused; a booking `-p` run without `--hotels` exits 64 with the message on stderr and nothing on stdout. |

## Goal

An app developer declares the app's startup arguments as a record (`public record BookingArgs(string Hotels, string
Bookings);`) and reads them with `app.Arguments<BookingArgs>()`, on `AppBuilder` alone or on `CommandeerApp`; an app
user who starts it with a missing, unknown or badly typed argument gets every problem at once with a usage line built
from the record, and a console app exits 64 before anything is built.

## Out of scope

- `AppBuilder.Environment`, `AddSettingsFile`, `Options<T>`, registering `IConfiguration` and options in `BuildAsync`,
  and the booking sample's settings changes (`config.{app.Environment}.json` optional, `UserInterfaceOptions` through
  `Options<T>`, removing `MyFirstClass` and `SecondOptions`): P8. P2 only leaves `--environment` out of the unknown
  keys, and the booking app keeps `DOTNET_ENVIRONMENT` and `config.{environment}.json` as today.
- Validators for the record or for options (`IValidator<TArgs>` in `BuildAsync`) and their messages: P9. P2 builds
  the `StartupException` P9 reuses, and keeps the record's usage line where P9 can reach it.
- Registering the bound record in `Services`: neither the plan row nor D50 promises it.
- Kebab-case names (`--bookings-file`), bare `bool` flags, `--name=value` handling beyond what configuration already
  does, positional startup arguments: D50 decided against them or nothing asks for them.
- Converters for types that are not `IParsable<T>`: P6. A record parameter `ValueBinder.CanBind` refuses is a
  declaration error (row 10), not a startup-argument problem.
- `[Description]` text for startup arguments in the usage: P7 is about commands; nothing in P2 asks for it.
- `Commandeer.Asp`'s `RunOrProcessAsync(IHost, string[])`: a generic host does not build through `AppBuilder`, so it
  has no `Arguments<T>()` to fail.
- Removing `RequiredArgument`: design 5.2 keeps it as a shortcut for a single value.

## Segment and rules

Segment app: `Commandeer.App` (`AppBuilder`, the new `StartupException`), plus `Commandeer.Cmd`
(`RunOrProcessAsync` catches it), the booking sample, the user guide and the design doc. Rules:

- App references `Commandeer.Cqrs.Abstractions` only (2.2, D50); the binding uses App's own `ValueBinder`, the same
  binder Console's commands use.
- Narrowest access: `Arguments<T>()` on `AppBuilder` and `StartupException` are the only new public members; the
  record binder is internal and sealed (or a static internal class), with `///` docs on every public and internal
  member.
- Bad declarations fail at startup: a record App cannot bind throws `InvalidOperationException` when
  `Arguments<T>()` is called, as Console's registry does for a request; a user's bad arguments throw
  `StartupException` with every problem at once.
- The framework never writes to the console itself: `RunOrProcessAsync` writes to the error writer it is given (stderr
  in an app), as it does today for misused switches.
- Framework tests do not reference `samples/`.
- When public behaviour changes, the user guide changes in the same slice.

## Examples

The usage lines below write `<app>` for the entry assembly's name (`testhost` under the test runner,
`ConsoleBookingApp` in the sample); tests build the expected text with `Assembly.GetEntryAssembly()!.GetName().Name`.
Unit tests use `record NightsArgs(string Hotels, string Bookings, int Nights = 1)` unless a row says otherwise.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `AppBuilder.Create(["--hotels", "h.json", "--bookings", "b.json", "--nights", "3"])` | `app.Arguments<NightsArgs>()` | `new NightsArgs("h.json", "b.json", 3)` (an `int` bound through `ValueBinder`) | `StartupArgumentsTests.Arguments_bind_to_the_record` | [x] |
| 2 | the same without `--nights` | `Arguments<NightsArgs>()` | `Nights` is 1: a parameter with a default is optional | `StartupArgumentsTests.Optional_argument_takes_its_default` | [x] |
| 3 | `["--HOTELS", "h.json", "--Bookings", "b.json"]`; and a record `FileArgs(string BookingsFile)` with `["--bookingsFile", "f.json"]` and `["--BOOKINGSFILE", "f.json"]` | `Arguments<T>()` | bound: names match ignoring case; `BookingsFile` is `--bookingsFile` (no kebab-case) | `StartupArgumentsTests.Names_match_ignoring_case` (TestCase) | [x] |
| 4 | `["--bookings", "b.json"]` | `Arguments<NightsArgs>()` | `StartupException`; `Problems` is `["--hotels is missing."]`; `Usage` is `Usage: <app> --hotels <hotels> --bookings <bookings> [--nights <nights>]`; `Message` is `Startup arguments are not valid:\n  --hotels is missing.\nUsage: <app> --hotels <hotels> --bookings <bookings> [--nights <nights>]` (lines joined with `Environment.NewLine`) | `StartupArgumentsTests.Missing_argument_fails_with_the_usage` | [x] |
| 5 | `["--hotels", "h.json", "--bookings", "b.json", "--nights", "abc"]` | `Arguments<NightsArgs>()` | `StartupException`, `Problems` is `["'abc' is not a valid whole number for --nights."]` | `StartupArgumentsTests.Badly_typed_argument_fails` | [x] |
| 6 | `["--hotels", "h.json", "--bookings", "b.json", "--colour", "red"]` | `Arguments<NightsArgs>()` | `StartupException`, `Problems` is `["--colour is not an argument of this app."]` | `StartupArgumentsTests.Unknown_argument_fails` | [x] |
| 7 | `["--hotels", "h.json", "--bookings", "b.json", "--UserInterface:Width", "80", "--environment", "dev", "-p", "Hotels()", "--script", "s.cmdr", "--output", "json", "--continue", "--pid", "12", "--timeout", "5"]` | `Arguments<NightsArgs>()` | bound, no exception: a key with `:` is configuration, `--environment` and Commandeer's own switches with their values are not the app's arguments | `StartupArgumentsTests.Configuration_keys_environment_and_switches_are_not_unknown` | [x] |
| 8 | `["--nights", "abc", "--colour", "red"]` | `Arguments<NightsArgs>()` | one `StartupException` with every problem, in this order: missing ones in the record's parameter order, then badly typed ones in parameter order, then unknown ones in command-line order: `--hotels is missing.`, `--bookings is missing.`, `'abc' is not a valid whole number for --nights.`, `--colour is not an argument of this app.`; the exact `Message` text with the usage line last | `StartupArgumentsTests.Every_problem_in_one_message` | [x] |
| 9 | a record `FlagArgs(bool Verbose = false)`: `["--verbose", "true"]`, `["--verbose", "yes"]` | `Arguments<FlagArgs>()` | `Verbose` true; then `StartupException` `'yes' is not a valid Boolean for --verbose.` (a `bool` needs a value, `ValueBinder.TypeName`); the usage is `Usage: <app> [--verbose <verbose>]` | `StartupArgumentsTests.Bool_needs_a_value` | [x] |
| 10 | a record with a parameter `List<int> Ids`; and a type with two public constructors | `Arguments<T>()` | `InvalidOperationException` naming the type and the parameter (or "needs exactly one public constructor"), as Console's registry words it: a declaration error, not a `StartupException` | `StartupArgumentsTests.Record_that_cannot_be_bound_is_a_declaration_error` | [x] |
| 11 | a builder whose `Arguments<NightsArgs>()` already returned | `Arguments<NightsArgs>()` again (or `Arguments<FlagArgs>()`) | `InvalidOperationException`: a builder binds its startup arguments once | `StartupArgumentsTests.Arguments_twice_is_refused` | [x] |
| 12 | `CommandeerApp.CreateBuilder(["--orders", "o.json", "-p", "Note(a)"])` with a record `OrdersArgs(string Orders)` | `app.Arguments<OrdersArgs>()` | `Orders` is `"o.json"`: `CommandeerApp` inherits it, and the raw command line `CommandLine` that `RunOrProcessAsync` reads is unchanged | `CommandeerAppTests.Arguments_BindTheStartupRecord` | [x] |
| 13 | a `CommandeerApp` whose `OnStart` action throws a `StartupException` (standing in for P9's validators), run with `-p "Note(a)"`; and the same at the prompt (no `-p`) | `RunOrProcessAsync` with an error writer | 64; the exception's `Message` and a newline on the error writer; no line ran, nothing on the output | `ProcessRunTests.StartupException_ExitsWithUsageAndTheMessage` (TestCase: `-p`, prompt) | [x] |
| 14 | the booking sample: `ConsoleBookingAppEntry.CreateApp` uses `public record BookingArgs(string Hotels, string Bookings)` and `app.Arguments<BookingArgs>()` in place of the two `RequiredArgument` calls; `Main` catches a `StartupException` (stderr, 64) before its general catch | the existing booking tests and the smoke script run (`--hotels hotels.json --bookings bookings.json`) | they pass unchanged: the booking app starts as before | existing `SmokeScriptTests`, `TwoProcessTests`, `LoggingProcessTests`, `AppProcessTests` | [x] |
| 15 | the booking app started as a process with `["--bookings", "bookings.json", "-p", "Hotels()"]` | it exits | exit code 64; stderr is exactly `Startup arguments are not valid:` / `  --hotels is missing.` / `Usage: ConsoleBookingApp --hotels <hotels> --bookings <bookings>`; stdout is empty | `AppProcessTests.Process_run_without_hotels_exits_64` | [x] |
| 16 | the docs | read | getting-started's "Startup arguments, settings and startup work" leads with `app.Arguments<OrdersArgs>()` (record, optional by default value, names ignoring case, `:` keys are configuration, a `bool` needs a value, `RequiredArgument` as the shortcut); "What fails at startup" adds `StartupException` (every problem at once, the usage line, `RunOrProcessAsync` exits 64; catch it in `Main` when `Arguments<T>()` runs before it); "A tool with App alone" uses `Arguments<T>()`; runs-and-scripts' exit-code table says 64 covers bad startup arguments too; the MVP sample 1.1 matches the booking code | by hand | [x] |

## Approach

1. `Commandeer.App/StartupException.cs`: `public sealed class StartupException : Exception` with
   `IReadOnlyList<string> Problems`, `string Usage`, and `Message` built as row 4 shows; a public constructor
   `(IEnumerable<string> problems, string usage)` so P9 (and an app) can throw one. Row 4's message test-first.
2. `Commandeer.App/StartupArguments.cs` (internal): reflects the record (exactly one public constructor; every
   parameter `ValueBinder.CanBind`, else `InvalidOperationException` as in `CommandRegistry.Describe`), builds the
   usage line (`Assembly.GetEntryAssembly()?.GetName().Name`, falling back to the process name; `--name <name>`,
   optional ones in brackets; the display name is the parameter name with a lower-case first letter, as Console's
   `ArgumentBinder.DisplayName`), and binds the app's arguments: the already filtered `--name value` pairs that
   `AppBuilder` reads from `CommandeerSwitches.RemoveFrom(args)`. Unknown keys: the top-level keys of those pairs that
   are not a parameter (ignoring case), not `environment`, and not a configuration key (one written with `:`); work
   from the filtered argument list, not from configuration's sections, so `--a:b` never shows up as `a`. Problems in
   row 8's order. Rows 1 to 11 test-first in `Commandeer.App.Tests/StartupArgumentsTests.cs`.
3. `Commandeer.App/AppBuilder.cs`: `public T Arguments<T>()` (guard once per builder, then bind); keep the bound
   record's usage line in an internal property for P9. Update the class remarks and `Create`'s docs.
4. `Commandeer.Cmd/CommandeerAppExtensions.cs`: `RunOrProcessAsync` catches `StartupException` around both branches
   (prompt and `-p`), writes `Message` to the error writer and returns `ExitCodes.Usage`; its `<returns>` and
   `<exception>` docs say so. Row 13 in `Commandeer.Cmd.Tests/ProcessRunTests.cs`. Row 12 in
   `Commandeer.Console.Tests/CommandeerAppTests.cs`.
5. Booking sample: `samples/BookingApp/ConsoleBookingApp/BookingArgs.cs` (the record, with `///` docs),
   `ConsoleBookingAppEntry.CreateApp` calls `app.Arguments<BookingArgs>()`, `Main` catches `StartupException`:
   `Console.Error.WriteLine(ex.Message)`, return 64. Rows 14 and 15 (`samples/BookingApp/ConsoleBookingAppTest/AppProcessTests.cs`,
   through `AppProcess.Start`).
6. Docs (row 16), the design doc, the MVP samples. Nothing is deleted except the sample's two `RequiredArgument` calls.

## Docs

- User guide: getting-started.md ("Startup arguments, settings and startup work", "A tool with App alone", "What fails
  at startup"), runs-and-scripts.md (exit code 64 row and the misuse paragraph).
- `Commandeer.Console/README.md`: status line for M6 (P2 done).
- Design doc: 5.2 already describes `Arguments<T>()`; at close, D50's P2 part gets anything decided overnight.
- `docs/commandeer-mvp-samples.md` 1.1: already shows `Arguments<BookingArgs>()` and the exit-64 text; check it still
  matches.

## Manual check

- `dotnet build` and `dotnet test` through `pwsh scripts/night/nightctl.ps1 gate`.
- Plan section 8 by hand: the booking app's `-p --script ../scripts/smoke.cmdr --continue` run prints the same as
  before and exits 2.
- By hand: `dotnet run --project samples/BookingApp/ConsoleBookingApp -- --bookings bookings.json -p "Hotels()"`;
  `echo $LASTEXITCODE` is 64 and stderr shows the three lines of row 15 (the process test checks the same).

## Notes

- Decided overnight: the problems are listed missing first, then badly typed, both in the record's parameter order,
  then unknown ones in command-line order, because D50 asks for every problem at once and gives the three lines in
  that order (`--hotels is missing.`, `'abc' ...`, `--colour ...`) without naming an order.
- Decided overnight: a record App cannot bind (a parameter type `ValueBinder.CanBind` refuses, or not exactly one
  public constructor) throws `InvalidOperationException` from `Arguments<T>()`, not `StartupException`, because the
  slice rules say bad declarations fail at startup as Console's registry does, and `StartupException` is for what the
  app's user typed (D50: exit 64 is misuse).
- Decided overnight: a second `Arguments<T>()` call throws `InvalidOperationException`, because D50 says once per
  builder and the builder's other "once" rule (`BuildAsync`) throws that type.
- Decided overnight: `RunOrProcessAsync` catches a `StartupException` in both its branches (prompt and `-p`), and
  only Cmd's `RunOrProcessAsync(CommandeerApp, ...)`, not Asp's host one, because D50 says it "catches a
  `StartupException`" with no branch named, and a generic host does not build through `AppBuilder`. In P2 it can only
  come from an `OnStart` action; P9's validators are the real source.
- Decided overnight: when there is no entry assembly, the usage line names the process (`Path.GetFileNameWithoutExtension`
  of `Environment.ProcessPath`), because D50 names the entry assembly and gives no fallback.
- Decided overnight: P2 does not register the bound record in `Services`, because neither the plan row nor D50 asks
  for it; P9 can register what its validators need.
- Implemented overnight: row 3 is two test methods, `Names_match_ignoring_case` (NightsArgs) and
  `Names_match_ignoring_case_without_kebab_case` (FileArgs), plus `Kebab_case_name_is_not_the_parameter`, because one
  TestCase cannot carry two record types; `Optional_enum_nullable_and_default_struct_take_their_defaults` checks row 2
  for an enum, a nullable and a `default` struct value.
- Row 12 passed at once: `CommandeerApp` inherits `Arguments<T>()` from `AppBuilder`, and `CommandLine` was already
  the raw arguments.
- Decided overnight: an argument given with an empty value (`--hotels ""`) counts as not given (missing, or the
  default when optional), because `RequiredArgument` already treats an empty value as missing.
- Decided overnight: the keys are read from the filtered arguments the way configuration's command-line source reads
  them (`--k v`, `--k=v`, `/k v`, `k=v`; a single-dash key without `=` and a trailing key without value skipped), so
  a key binds exactly when configuration would see it; an unknown key given twice is reported once.
- Decided overnight: the declaration errors read `Startup arguments <Type>: <Type> needs exactly one public
  constructor.` and `Startup arguments <Type>: parameter '<Name>' has type <Type>, which is not IParsable<T>.`, because
  the slice asks for Console's registry wording and there is no command name to put first.
- Decided overnight: the MVP sample 1.1 now catches `StartupException` around `Arguments<BookingArgs>()` and returns
  64, because D50 says `Main` does the same and the sample otherwise could not exit 64 as its text says.
- Open manual check (overnight): run `dotnet run --project samples/BookingApp/ConsoleBookingApp -- --bookings
  bookings.json -p "Hotels()"` in a terminal and look at stderr and `$LASTEXITCODE` (run here: the three lines and 64).
- Review (overnight): tests cover rows 1 to 15 with exact Problems, Usage and Message text, row 8's order, 64 with
  stderr and stdout in rows 13 and 15 and `CommandLine` unchanged in row 12; no test bent to pass. `StartupArguments`
  reads keys as .NET 8's command-line configuration source does (`/k` as `--k`, single-dash keys skipped, a trailing
  key without a value skipped, last value wins). Scope matches the slice; the only new public members are
  `AppBuilder.Arguments<T>()` and `StartupException`.
- Owner decides (overnight): the order of the two exit-64 checks. The booking app calls `Arguments<BookingArgs>()` in
  `CreateApp`, before `RunOrProcessAsync` checks Commandeer's switches, so a command line that both misuses a switch
  (`-p` with no value, `--pid` without `-r`) and has a bad startup argument exits 64 with the startup-arguments
  message, not the switch-misuse one. Options: keep it (same exit code; chosen for now and written into D50), or check
  the switches first (for example `RunOrProcessAsync` taking a delegate that configures the app).
- Left as is (reviewer's nit): an abstract record with one public constructor passes the declaration check and then
  throws `MemberAccessException` from `Arguments<T>()`; a record constructor that throws comes out as
  `TargetInvocationException`. Both are rare declaration or app errors, not the user's input.
- Left as is (reviewer's nit): an argument such as `=x` gives an empty key and the problem
  `-- is not an argument of this app.`
- Fixed at close (reviewers' nits): the double blank line after `AppBuilder.ArgumentsUsage`; the exit-code table in
  runs-and-scripts.md keeps "nothing is built" for misused switches next to "no line runs" for bad startup
  arguments; getting-started's sample message uses `<app>` (the booking app has no `--nights`); its first snippet puts
  `OrdersArgs` after the top-level statements (CS8803 otherwise); `StartupArguments`' remarks say single-dash keys are
  not the app's.
