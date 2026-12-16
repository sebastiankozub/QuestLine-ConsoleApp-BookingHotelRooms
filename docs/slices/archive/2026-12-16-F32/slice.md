# F32 Startup validation review leftovers

Status: done
Plan row: | F32 Startup validation review leftovers | Findings from the P9 review (2026-12-16), in App and the booking sample. `StartupValidation` resolves the validators from the root provider, while Cqrs's `ValidationBehavior` resolves them in a scope: a scoped validator, or one taking a scoped service such as a `DbContext`, lives as long as the app, and an app that turns on scope validation gets an `InvalidOperationException` at startup; resolve them in `CreateAsyncScope()` and dispose it after validation. The booking sample's `UserInterfaceOptionsValidator` is `public`; make it `internal` if the scan still finds it (the Console test shows it finds private nested validators). No test shows that validation reads the options at `BuildAsync`, not when they are bound: add one (the booking console sets `app.Console.Prompt` from the options with no check and relies on the validator). | S | P9 | tests: a scoped validator taking a scoped service runs at startup with scope validation on, and the scope is disposed after; a value set after `Options<T>` and before `BuildAsync` is the one validated; the sample's validator is `internal` (or the reason it is public is in its docs). |

## Goal

An app developer can write a startup validator that is scoped or takes a scoped service (such as a `DbContext`): it
runs in its own scope when the app is built, that scope and its services are disposed before any `OnStart` work, and
a provider that validates scopes no longer refuses it; and configuration changed after `app.Options<T>(section)` is
what the validator sees.

## Out of scope

- Turning on scope validation in `AppBuilder`'s own `BuildServiceProvider()` (as a generic host does in
  Development): neither the plan row nor D50 asks for it; `AppBuilder` keeps building with the default options. The
  scope-validation example therefore calls the internal `StartupValidation` with a provider built with
  `ValidateScopes = true`.
- Passing a cancellation token to the validators, or any other change to P9's behaviour (order, prefixes, heading,
  usage line).
- `Commandeer.Asp`'s generic-host overload of `RunOrProcessAsync`: it does not build through `AppBuilder` (P2, D50).
- Other review findings: none are in the plan row.

## Segment and rules

Segment app: `Commandeer.App` (`StartupValidation`, `AppBuilder`'s build) and the booking sample
(`samples/BookingApp/ConsoleBookingApp`). No public API changes. Rules: bad startup values fail at startup (in
`BuildAsync`), not when typed; a validator that throws is a fault and comes out unchanged, with the services disposed;
framework tests do not reference `samples/`; the CQRS core is not touched (Cqrs's `ValidationBehavior` already
resolves in the request's scope).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a provider built with `ValidateScopes = true`, a scoped `IValidator<PageOptions>` taking a scoped service, options with an empty title | `StartupValidation.ThrowIfInvalidAsync` runs the options' check | a `StartupException` with the validator's prefixed message, not an `InvalidOperationException` about resolving a scoped service from the root | `StartupValidationTests.Scoped_validator_taking_a_scoped_service_runs_with_scope_validation_on` | [x] |
| 2 | an `AppBuilder` with a scoped disposable service, a scoped validator for the bound options that takes it and passes, and an `OnStart` action | `BuildAsync` | the validator ran with the service, the service is disposed when the `OnStart` action runs (the scope ended after validation), and the build succeeds | `StartupValidationTests.Validation_scope_is_disposed_before_OnStart` | [x] |
| 3 | as 2, but the validator's rule fails | `BuildAsync` | `StartupException`, and the scoped service is disposed (the scope ends on failure too) | `StartupValidationTests.Validation_scope_is_disposed_when_validation_fails` | [x] |
| 4 | `app.Options<PageOptions>("Orders")`, then `app.Configuration["Orders:PageSize"] = "0"` before the build | `BuildAsync` | `StartupException` with `Orders: 'Page Size' must be between 1 and 100. You entered 0.`: the value set after binding is the one validated | `StartupValidationTests.Value_set_after_Options_is_the_one_validated` | [x] |
| 5 | `app.Options<PageOptions>("Orders").Configure(o => o.Title = "")` with a valid command line | `BuildAsync` | `StartupException` with `Orders: 'Title' must not be empty.`: the options are read as a service takes them, after the app's own configure actions | `StartupValidationTests.Options_configured_in_code_are_validated` | [x] |
| 6 | the booking sample's `UserInterfaceOptionsValidator` made `internal` | a `-p` run with `--UserInterface:CommandPrompt=` | still exits 64 with `UserInterface: 'Command Prompt' must not be empty.` (the scan finds the internal validator) | `AppProcessTests.Process_run_with_an_invalid_setting_exits_64` (existing) | [x] |

## Approach

1. `Commandeer.App.Tests/StartupValidationTests.cs`: rows 1–5 (scoped `Store`-like service, scoped validator types,
   private and nested as the other test types).
2. `Commandeer.App/StartupValidation.cs`: `ThrowIfInvalidAsync` creates one `CreateAsyncScope()` of the given
   provider, runs every check with the scope's provider and disposes the scope (`await using`) before it throws or
   returns; XML docs and the class remarks say the validators are resolved in a scope as Cqrs's `ValidationBehavior`
   does, so a scoped validator or service lives only for the validation.
3. `Commandeer.App/AppBuilder.cs`: only the docs of `BuildAsync` / `BuildCoreAsync` if they name where validators are
   resolved; the build order stays.
4. `samples/BookingApp/ConsoleBookingApp/Configuration/UserInterfaceOptionsValidator.cs`: `internal sealed`; its
   summary says the scan finds internal validators.
5. Nothing is deleted.

## Docs

- `docs/user-guide/getting-started.md` (startup validation part): one sentence that validators are resolved in a
  scope of their own, disposed before `OnStart`, so a validator may take scoped services.
- Design D50: the P9 settled part gets "resolved in a scope (F32)".
- `Commandeer.Console/README.md`: no change expected (status only, updated by slice-close).

## Manual check

- Smoke script (plan section 8) through `SmokeScriptTests`, unchanged output.
- `dotnet run --project samples/BookingApp/ConsoleBookingApp -- --hotels hotels.json --bookings bookings.json
  --UserInterface:CommandPrompt= -p "Hotels()"` exits 64 with the prefixed message (covered by row 6's process
  test).

## Notes

- Decided overnight: `AppBuilder` keeps building its provider without scope validation, and the scope-validation
  example calls the internal `StartupValidation` with a `ValidateScopes = true` provider, because the plan row asks
  only that validation work when an app turns scope validation on, and D50 gives `AppBuilder` no way to turn it on.
- Decided overnight: one scope for all the startup checks (record and every options class), disposed right after
  them and before the console hooks' checks and `OnStart`, because the plan row says "dispose it after validation"
  and Cqrs's `ValidationBehavior` likewise uses one scope for all validators of a request.
- Decided overnight: rows 4 and 5 may pass at once (they pin P9's existing behaviour, which reads `IOptions<T>.Value`
  at build time); the plan row asks only for the test.
- Rows 3–5 passed at once when written: row 3 because disposing the root provider on failure also disposed a scoped
  service resolved from the root; rows 4 and 5 pin P9's existing reading of `IOptions<T>.Value` at build time. Rows 1
  and 2 failed first as expected (`Cannot resolve scoped service ... from root provider`; the store not yet disposed
  at `OnStart`).

Reviewers' notes (2026-12-16, overnight), still true at close:

- Row 3 (`Validation_scope_is_disposed_when_validation_fails`) cannot tell the validation scope ending from
  `BuildCoreAsync`'s `catch` disposing the root provider, which also disposes a scoped service resolved from the root;
  it pins what a user sees (the store is disposed). The scope behaviour itself is pinned by rows 1 and 2, which failed
  first. Telling them apart would need a hook between validation and the provider's disposal on the failure path,
  which does not exist. Not blocking.
- `ThrowIfInvalidAsync`'s `await using` disposes the scope both when a check throws (the fault comes out unchanged and
  `BuildCoreAsync` then disposes the provider) and before the `StartupException` is thrown; `IOptions<T>` is a
  singleton, so reading it from the scope gives the same values as from the root.
- Rows 4 and 5 pin P9's existing behaviour and test no new code; the plan row asks only for the tests.
- Row 6 relies on the existing `AppProcessTests` process test to show the scan still finds the now-internal
  `UserInterfaceOptionsValidator`.
- No public API changed; the CQRS core and `Commandeer.Asp` are not touched.
- Nit, no change: the XML remarks in `StartupValidation.cs` and D50 name the slice `(F32)`, as the existing `(P9)`
  style does.
- Verified at close: `nightctl gate` green, 0 warnings, 953 tests (Linux leg left to the runner); the smoke script
  runs through `SmokeScriptTests`; no `*.json.saved` files.
