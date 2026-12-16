# P9 Startup-argument validation

Status: done
Plan row: | P9 Startup-argument validation | Rules beyond types: an `AbstractValidator<T>` for the startup-argument record, or for an options class bound with `app.Options<T>`, runs before startup (in app, where params and cqrs meet). Every failure is reported with the usage line, and the app does not start. Decided before the M6 night run (design D50): in App, which takes FluentValidation; `IValidator<TArgs>` and `IValidator<TOptions>` come from `Services` (the console app's scan, or registered by hand with App alone) and run in `BuildAsync` before `OnStart` (P2 keeps the record's usage line in the internal `AppBuilder.ArgumentsUsage` and neither keeps nor registers the bound record, and P8's `Options<T>` keeps no list of the classes and sections it bound, so P9 adds what its validators and section prefixes need); FluentValidation's messages, an options class's prefixed with its section (`UserInterface: ...`); every failure throws `StartupException` with the usage line, so `-p` exits 64. | S | P2, P8, C4 | tests: invalid arguments and options stop startup with all messages; valid ones start; no validator means no check; `OnStart` does not run after a failure; an App-only `BuildAsync` runs the validators too; a booking `-p` run with an invalid setting exits 64. |

## Goal

An app developer writes an `AbstractValidator<T>` for the startup-argument record or for an options class bound with
`app.Options<T>(section)`, and an app user who starts the app with values those rules refuse gets every message at once
with the usage line, before any `OnStart` work, and a `-p` run exits 64, with `AppBuilder` alone or with
`CommandeerApp`.

## Out of scope

- A value the configuration binder cannot convert (`--UserInterface:Width abc` for an `int`): Microsoft's binder
  throws its own `InvalidOperationException` when the options are read; turning it into a `StartupException` is not in
  the plan row or D50.
- Validating options that are not bound with `app.Options<T>` (an app's own `Services.Configure<T>` or
  `AddOptions<T>()`), named options, and Microsoft's `IValidateOptions<T>` / `ValidateOnStart`: D50 names only
  FluentValidation's `IValidator<T>` for classes bound with `Options<T>`.
- A heading other than `Startup arguments are not valid:` for settings failures: D50 says "the same
  `StartupException`", and its message format is P2's (see Notes).
- Registering the bound startup-argument record in `Services`: D50 (settled in P2) does not register it; P9 only keeps
  it for its validators.
- `Commandeer.Asp`'s generic-host overload of `RunOrProcessAsync`: it does not build through `AppBuilder` (P2, D50).
- The F31 configuration leftovers (settings-file fallback, non-disposal comment, `WidthQuery`): F31.

## Segment and rules

Segment app: `Commandeer.App` (`AppBuilder`), plus `Commandeer.Console` only through the shared build (no new code
there is expected), the booking sample, the user guide, the README and the design doc. Rules:

- App references `Commandeer.Cqrs.Abstractions` only; FluentValidation 12.0.0 is already in App's csproj (N2, D50),
  nothing new is added. App does not reference Cqrs: it resolves `IValidator<T>` from the built services itself and
  does not use Cqrs's `ValidationBehavior`.
- Narrowest access: no new public member is planned; what P9 keeps (the bound record, the options bound with
  `Options<T>` and their sections) is private or internal, with `///` docs.
- params and cqrs never reference each other; App is where startup values and rules meet.
- Expected failures of the app's user are a `StartupException` (exit 64 through `RunOrProcessAsync`); a validator
  that throws is a fault and comes out unchanged (the services are disposed, as for `OnStart`).
- The framework never writes to the console itself.
- Framework tests do not reference `samples/`.
- When public behaviour changes, the user guide changes in the same slice.

## Examples

App tests (`Commandeer.App.Tests`, new class `StartupValidationTests`) use `record OrdersArgs(string Orders, int Days =
7)` with `OrdersArgsValidator : AbstractValidator<OrdersArgs>` (`Days` greater than 0, `Orders` ends with `.json`) and
`sealed class PageOptions { public int PageSize { get; set; } = 20; public string Title { get; set; } = "Orders"; }`
bound with `app.Options<PageOptions>("Orders")`, with `PageOptionsValidator` (`PageSize` between 1 and 100, `Title`
not empty). Validators are registered by hand with `app.Services.AddTransient<IValidator<T>, TValidator>()`. Messages
are FluentValidation's defaults; tests compare `Problems` and `Usage`, and one test the whole `Message`.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `Arguments<OrdersArgs>()` and `Options<PageOptions>("Orders")` bound, no validator registered, values the validators would refuse (`--days 0`, `--Orders:PageSize 0`) | `await app.BuildAsync()` | it builds and runs `OnStart`: no validator means no check | `StartupValidationTests.No_validator_means_no_check` | [x] |
| 2 | both validators registered, valid values (`--orders o.json --days 3 --Orders:PageSize 50`) | `BuildAsync` | it builds, `OnStart` runs once, `IOptions<PageOptions>` has `PageSize` 50 | `StartupValidationTests.Valid_arguments_and_options_start` | [x] |
| 3 | `OrdersArgsValidator` registered, `--orders o.txt --days 0` | `BuildAsync` | `StartupException` whose `Problems` are both FluentValidation messages for `Orders` and `Days`, in rule order, unprefixed; `Usage` is the record's usage line (`Usage: <app> --orders <orders> [--days <days>]`); `Message` is `Startup arguments are not valid:`, the indented problems and the usage line; no `OnStart` action ran | `StartupValidationTests.Invalid_arguments_stop_startup_with_every_message` | [x] |
| 4 | `PageOptionsValidator` registered, no `Arguments<T>()` call, `--Orders:PageSize 0 --Orders:Title ""` (`=` form for the empty value) | `BuildAsync` | `StartupException` with both messages prefixed with the section, `Orders: 'Page Size' must be between 1 and 100. You entered 0.` and `Orders: 'Title' must not be empty.`; `Usage` is `Usage: <app>` (no record: no arguments, see Notes); no `OnStart` action ran | `StartupValidationTests.Invalid_options_are_prefixed_with_their_section` | [x] |
| 5 | both validators registered, both record and options invalid, a second options class bound after `PageOptions` and invalid too | `BuildAsync` | one `StartupException`: the record's messages first, then each options class's in the order `Options<T>` was called; `Usage` is the record's usage line | `StartupValidationTests.Arguments_then_options_in_one_exception` | [x] |
| 6 | a validator registered for a record not bound with `Arguments<T>()` and for an options class not bound with `Options<T>`, both of which would fail on defaults | `BuildAsync` | it builds: only the bound record and the classes bound with `Options<T>` are validated | `StartupValidationTests.Validator_of_a_type_not_bound_does_not_run` | [x] |
| 7 | a validator with an async rule (`MustAsync`) that refuses the value, and one that takes a service from `Services` | `BuildAsync` | the async rule's message is in `Problems` (validators run with `ValidateAsync`), and the DI-built validator runs | `StartupValidationTests.Async_rule_and_validator_with_a_service_run` | [x] |
| 8 | a validator whose rule throws `IOException` | `BuildAsync` | the `IOException` comes out unchanged (not a `StartupException`), `OnStart` does not run and a disposable singleton resolved before is disposed | `StartupValidationTests.Validator_that_throws_comes_out_unchanged` | [x] |
| 9 | a `CommandeerApp` (Console tests) with `Options<T>` bound and an invalid value, its validator found by the assembly scan (not registered by hand), an `OnStart` action | `BuildSessionAsync` | `StartupException` with the prefixed message, `OnStart` did not run: a console app's scan supplies the validators | `CommandeerAppTests.Scanned_options_validator_stops_startup` | [x] |
| 10 | the booking sample: `UserInterfaceOptionsValidator : AbstractValidator<UserInterfaceOptions>` (`CommandPrompt` not empty) in `ConsoleBookingApp/Configuration`; `BookingConsole.Configure` drops its own `CommandPrompt is not configured` throw (the validator replaces it); started with `--hotels hotels.json --bookings bookings.json --UserInterface:CommandPrompt= -p Hotels()` | it runs as a process | exit 64, stderr exactly `Startup arguments are not valid:`, `  UserInterface: 'Command Prompt' must not be empty.`, `Usage: ConsoleBookingApp --hotels <hotels> --bookings <bookings>`; stdout empty | `AppProcessTests.Process_run_with_an_invalid_setting_exits_64` | [x] |
| 11 | the docs | read | getting-started's "Startup arguments, settings and startup work" (a short validator example), "A tool with App alone" (`BuildAsync` runs the validators before `OnStart`, register them by hand) and "What fails at startup" (validator failures are a `StartupException` too, options prefixed with the section); runs-and-scripts' exit-64 row mentions settings; README status; design D50 gets "Settled in P9"; MVP samples 1.1 shows the booking validator line | by hand | [x] |

## Approach

1. `Commandeer.App/AppBuilder.cs`: `Arguments<T>()` keeps the bound record (its type and value) in a private field
   after binding succeeds; `Options<T>(section)` records `(typeof(T), section)` in a private list, once per type (the
   first section kept, see Notes).
2. New `Commandeer.App/StartupValidation.cs` (internal static): given the provider, the bound record (or none), the
   record's usage line (`ArgumentsUsage`, or `Usage: <app>` from `StartupArguments` when there is none) and the bound
   options, resolves every `IValidator<T>` (`typeof(IValidator<>).MakeGenericType`, `GetServices`), runs each with
   `ValidateAsync(new ValidationContext<T>(value))` in registration order, reads options through `IOptions<T>.Value`,
   prefixes options messages with `<section>: `, and throws one `StartupException` when anything failed.
3. `AppBuilder.BuildCoreAsync`: after the logging-level check and before `check` (the hooks' checks) and the
   `OnStart` actions, await the validation, inside the existing `try` so the provider is disposed on failure.
4. `Commandeer.App/StartupArguments.cs`: expose the usage line for an app without a record (an internal helper next
   to `Usage`, sharing its app-name logic).
5. `Commandeer.App/StartupException.cs`: update its summary and remarks (it is now also thrown by `BuildAsync` for
   validator failures); no API change.
6. Tests: `Commandeer.App.Tests/StartupValidationTests.cs` (examples 1-8), `Commandeer.Console.Tests/CommandeerAppTests.cs`
   (example 9, its validator and options class private nested types so the scan finds them without adding commands).
7. Booking sample: `ConsoleBookingApp/Configuration/UserInterfaceOptionsValidator.cs`; remove the throw (and its
   `<exception>` doc) from `BookingConsole.Configure` and the `InvalidOperationException` line from `CreateApp`'s docs;
   `ConsoleBookingAppTest/AppProcessTests.cs` (example 10).
8. Docs as in example 11.

Nothing is deleted except the booking console's own empty-prompt check.

## Docs

- `docs/user-guide/getting-started.md`, `docs/user-guide/runs-and-scripts.md`.
- `Commandeer.Console/README.md`: status line for P9.
- `docs/commandeer-framework-design.md`: D50 "Settled in P9" (overnight decisions below).
- `docs/commandeer-mvp-samples.md`: 1.1, the validator line.

## Manual check

- Smoke script (plan section 8): unchanged output (`SmokeScriptTests`).
- From `samples/BookingApp/ConsoleBookingApp`: `dotnet run --no-launch-profile -- --hotels hotels.json --bookings
  bookings.json --UserInterface:CommandPrompt= -p "Hotels()"; $LASTEXITCODE` writes the three lines of example 10 to
  stderr and prints 64 (covered by example 10's process test, so it can be run piped by the night agent).

## Notes

- Decided overnight: settings failures use the same `StartupException` heading `Startup arguments are not valid:`,
  because D50 says "every failure throws the same `StartupException` with the usage line" and P2 fixed its message
  format; a different heading would need a new public constructor, which the docs do not name.
- Owner decides (overnight): whether a settings failure should get its own heading (for example `Startup settings
  are not valid:`); that needs a public API change to `StartupException`.
- Decided overnight: with no startup-argument record, `Usage` is `Usage: <app>` (the entry assembly's name alone),
  because P2's usage line is built from the record's parameters and an app without a record declares none, and
  `StartupException` needs a usage line.
- Decided overnight: validators run after the logging-level check and before the console hooks' checks and the
  `OnStart` actions, because D50 orders `BuildAsync` as "registers `IConfiguration` and options, runs P9's
  validators, then `OnStart`".
- Decided overnight: an options class bound with `Options<T>` twice is validated once, prefixed with the first
  section, because its values are one `IOptions<T>` and a message per section would repeat; D50 does not cover it.
- Decided overnight: the record's messages are not prefixed, because D50 prefixes only an options class's messages.
- Decided overnight: the booking app's `UserInterfaceOptionsValidator` replaces `BookingConsole.Configure`'s own
  empty-prompt throw, because that throw runs while the app is configured and would stop the run with exit 1 before
  P9's validator, so the plan's "a booking `-p` run with an invalid setting exits 64" could not hold.
- Implemented overnight: examples 1, 2 and 6 passed as soon as they were written (they check that nothing is refused,
  which held before P9), and example 9 passed at once after examples 3-8, because a console app builds through the
  same `AppBuilder.BuildCoreAsync`; the other examples were red first for the missing behaviour. Validation is wired
  with closures kept by `Arguments<T>()` and `Options<T>` (no reflection over `IValidator<>`), and
  `StartupArguments.UsageWithoutArguments` gives `Usage: <app>`. The manual check is covered by example 10's process
  test, so nothing is left for a person.
- Fixed overnight (gate finding): `ConsoleHostTests.InterruptJustAfterTheLineIsRead_CancelsIt` (F29's test, seen in
  N2's, P8's and P9's gates) was a real race in `ConsoleHost.WaitForLineAsync`, not load alone: the idle-press channel
  completes its waiters later on the pool, so the press that came with a line (already drained, the line cancelled)
  could complete the previous prompt's wait only at the next prompt, which then wrote "Press Ctrl+C again to exit."
  and a third prompt for a press already used. The loop now answers a completed wait only when it drained a press.
  Reproduced with 6-8 parallel runs of `Commandeer.Console.Tests` (3 failures in 66 runs, the screen showing the
  extra message); none in 40 runs after the fix. No test changed.
- Review (2026-12-16): validators are resolved from the root provider, not in a scope as Cqrs's `ValidationBehavior`
  does, so a scoped validator lives as long as the app and scope validation would refuse it; not blocking, moved to
  F32.
- Review: nothing shows that validation reads the options at `BuildAsync`, not at `Configure` time (the booking
  console sets `app.Console.Prompt = ui.CommandPrompt` with no check and relies on the validator); example 10 covers it
  end to end; a unit test is in F32.
- Review: the sample's `UserInterfaceOptionsValidator` is `public`; `internal` would do, since the scan finds private
  nested validators; moved to F32.
- Review: examples 1 and 6 passed before P9 existed; they guard against regressions, the red-first examples (3, 4, 5,
  7, 8) drove the behaviour.
- Owner decides (overnight): a value the binder cannot convert (`--Orders:PageSize abc`) now surfaces in `BuildAsync`
  as Microsoft's `InvalidOperationException` from `IOptions<T>.Value` (exit 1, not 64), and only for classes that
  have a validator; classes without one still fail at first use. Options: leave it (out of scope here, as written),
  or turn binder failures of classes bound with `Options<T>` into a `StartupException` (exit 64) in a later slice.
  Chosen for now: left as it is, not added to a slice.
- Closed overnight: the F29 race fix in `ConsoleHost.WaitForLineAsync` is named in the README's December "Changed"
  entry, the plan's "Done so far" row and a lessons entry ("Async waits complete late, on the pool"); D49 is unchanged.
  The getting-started nit (a fence followed by a line with a leading space) is fixed.
