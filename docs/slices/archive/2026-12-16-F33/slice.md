# F33 Startup configuration review leftovers

Status: done
Plan row: | F33 Startup configuration review leftovers | Findings from the M6 night run's reviews (N2, P2, P8, P9, F31; 2026-12-16), in App, Console, the booking sample and the user guide; the owner's choices are in design D50 ("Settled after the M6 night run"). **Options that can't be converted:** a value the binder cannot convert for any class bound with `Options<T>` (`--Orders:PageSize abc`) is a problem in the `StartupException` at `BuildAsync`, with or without a validator, so a `-p` run exits 64 instead of 1 with Microsoft's `InvalidOperationException`; the line is `Orders: 'abc' is not a valid whole number for PageSize.` (the section, then the binder's wording from `ValueBinder.TypeName`), listed with the validators' messages under the same heading. **Argument records:** an abstract record is a declaration error (`InvalidOperationException`) at `Arguments<T>()`, like the other declaration errors; a record constructor that throws comes out as its own exception, not wrapped in `TargetInvocationException`; an item such as `=x` is reported as `=x is not an argument of this app.`, not as `--`. **Settings file on the fallback:** when the app removed Commandeer's settings source, `AddSettingsFile` adds the values it already read as one in-memory source (`MemoryConfigurationSource`), so the file is read once and a file changed between two reads can't leave a broken source. **Booking sample:** `config.dev.json` and `config.prod.json` become `config.Development.json` and `config.Production.json` (the generic-host names), so the default `Production` loads its file; the launch profile, the csproj, the booking README and the guide follow. **Docs:** `CommandeerApp`'s remarks say that the inherited `BuildAsync()` builds no commands and uses up the builder's one build (use `RunAsync`, `RunOrProcessAsync` or `BuildSessionAsync`), and bring back that a handler registered by hand in `Services` counts but a second one for the same request is an error; the switch lists in `AppBuilder`'s and `CreateBuilder`'s docs add `--timeout`, `--app-account` and the `=` forms; `AppBuilder`'s constructor becomes `internal` (Console sees it through `InternalsVisibleTo`), matching its remarks that apps don't derive from it; `AddSettingsFile`'s summary and getting-started's "wins also when a settings file is added after it" are qualified for the fallback; getting-started's App-alone snippet adds `using Microsoft.Extensions.DependencyInjection;`, its startup-failure example uses a tool of its own instead of `ConsoleBookingApp` with `--nights`, and the fence before "`RunOrProcessAsync` catches" gets its blank line; runs-and-scripts' 64 row says both "misused switches: nothing is built" and "bad startup arguments or settings: no line runs"; the double blank line after `ArgumentsUsage` goes. **Kept, not to change:** the booking app checks its startup arguments before Commandeer's switches (both exit 64); settings failures keep the heading `Startup arguments are not valid:` (no public API change). | M | F32 | tests: an unconvertible value in a class bound with `Options<T>`, with and without a validator, stops `BuildAsync` with the exact line and a booking `-p` run with one exits 64; an abstract record and a throwing constructor; `=x`; the fallback reads the file once (a file deleted after the read leaves no source behind); the booking app loads `config.Production.json` with no environment set and `config.Development.json` with `--environment Development`. |

## Goal

An app user who gives a setting that can't be converted (`--Orders:PageSize abc`) for a class bound with
`app.Options<T>` gets one `StartupException` line naming the section, value and property, listed with every other
startup problem, and a `-p` run exits 64; argument records that are abstract, whose constructor throws, or an item
such as `=x` give clear errors; `AddSettingsFile` on the fallback reads its file once; the booking sample's settings
files take the generic-host environment names; and the docs gaps the M6 reviewers listed are closed.

## Out of scope

- A new heading for settings failures, or any other public API change than `AppBuilder`'s constructor becoming
  `internal` (D50: kept `Startup arguments are not valid:`).
- Moving the booking app's startup-argument check after Commandeer's switches (D50: kept).
- Conversion problems inside collections or dictionaries of an options class, or in properties bound only through a
  non-public setter (`BindNonPublicProperties`): the binder's own `InvalidOperationException` comes out unchanged
  there, as before. Only the properties the binder sets from a value (public setters, nested classes) are named.
- Converters for `ValueBinder` (P6).
- Turning on reload for settings files.

## Segment and rules

Segment app: `Commandeer.App` (`StartupValidation`, `StartupArguments`, `AppBuilder`), `Commandeer.Console` (only
through `AppBuilder`'s constructor), `Commandeer.Cmd.Tests`, the booking sample and the user guide. Rules: bad startup
values fail at startup (in `BuildAsync`) with every problem at once, not when typed; bad declarations (an abstract
record) fail at `Arguments<T>()` as `InvalidOperationException`; a fault (a throwing record constructor) comes out
unchanged; framework tests do not reference `samples/`; the CQRS core is not touched.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `--Orders:PageSize abc`, `app.Options<PageOptions>("Orders")`, no validator | `BuildAsync` | `StartupException` with the one problem `Orders: 'abc' is not a valid whole number for PageSize.` and `Usage: <app>`; no `OnStart` work | `StartupValidationTests.Unconvertible_option_stops_startup_without_a_validator` | [x] |
| 2 | the record `OrdersArgs` with `--days 0`, `--Orders:PageSize abc`, `--Limits:Max 0`, validators for all three | `BuildAsync` | problems in order: `'Days' must be greater than '0'.`, `Orders: 'abc' is not a valid whole number for PageSize.`, `Limits: 'Max' must be greater than '0'.` (the class that can't be bound is not validated), with the record's usage | `StartupValidationTests.Unconvertible_option_is_listed_with_the_validators_messages` | [x] |
| 3 | a nested options class: `--Orders:Paging:Size x` for `PagedOptions { PagingOptions Paging }` | `BuildAsync` | `Orders: 'x' is not a valid whole number for Paging:Size.` | `StartupValidationTests.Unconvertible_nested_option_names_its_path` | [x] |
| 4 | a console app with `Options<PageOptions>("Orders")` and `--Orders:PageSize abc -p "Note(a)"` | `RunOrProcessAsync` | exit 64, the `StartupException` message on stderr, no line run | `ProcessRunTests.UnconvertibleOption_ExitsWith64` | [x] |
| 5 | an `abstract record AbstractArgs(string Name)` | `Arguments<AbstractArgs>()` | `InvalidOperationException` `Startup arguments AbstractArgs: AbstractArgs is abstract, so it cannot be created.` | `StartupArgumentsTests.Abstract_record_is_a_declaration_error` | [x] |
| 6 | a record whose constructor throws `ArgumentException("bad name")` | `Arguments<T>()` | that `ArgumentException` comes out, not a `TargetInvocationException` | `StartupArgumentsTests.Throwing_constructor_comes_out_unwrapped` | [x] |
| 7 | the item `=x` on the command line | `Arguments<NightsArgs>()` with the required ones given | problem `=x is not an argument of this app.` | `StartupArgumentsTests.Item_without_a_key_is_reported_as_written` | [x] |
| 8 | the app removed Commandeer's settings source | `AddSettingsFile(file)`, then the file is deleted and the configuration reloaded | the value stays, no file source is among the sources (an in-memory one holds the values), and the reload does not throw | `AppConfigurationTests.Fallback_reads_the_settings_file_once` | [x] |
| 9 | `AppBuilder` | reflection | no public or protected constructor: apps can't derive from it | `AppBuilderTests.Apps_cannot_derive_from_AppBuilder` | [x] |
| 10 | the booking app's output folder | `AppBuilder.Create([]).AddSettingsFile("config.Production.json")` and `"config.Development.json"` (required) | both are found and read; `CreateApp` with `--environment Development` has that environment, and the default is `Production` | `CommandBindingTests.Settings_file_for_each_environment_is_next_to_the_app` | [x] |
| 11 | docs | by hand | the guide, README, plan section 8 and code docs say what the plan row lists | by hand | [x] |

## Approach

1. `Commandeer.App.Tests/StartupValidationTests.cs`: rows 1–3.
2. `Commandeer.App/StartupValidation.cs`: `OptionsMessagesAsync<T>` takes the bound section; when reading
   `IOptions<T>.Value` throws `InvalidOperationException`, it walks `T`'s public properties (nested classes
   recursively) and tries each value present in the section with the binder's own `GetValue`; each one that fails is a
   problem `<section>: '<text>' is not a valid <ValueBinder.TypeName> for <Property[:Nested]>.`. None found: the
   exception comes out unchanged. `AppBuilder.Options<T>` passes the section.
3. `Commandeer.Cmd.Tests/ProcessRunTests.cs`: row 4.
4. `Commandeer.App.Tests/StartupArgumentsTests.cs`: rows 5–7; `Commandeer.App/StartupArguments.cs`: an abstract type
   is a declaration error; `Invoke` with `BindingFlags.DoNotWrapExceptions`; pairs keep the item as written and an
   empty key is shown as written.
5. `Commandeer.App.Tests/AppConfigurationTests.cs`: row 8; `AppBuilder.AddSettingsFile`: the fallback adds a
   `MemoryConfigurationSource` with the values read.
6. `Commandeer.App.Tests/AppBuilderTests.cs`: row 9; `AppBuilder`'s constructor `internal`.
7. Booking sample: rename `config.dev.json` / `config.prod.json` to `config.Development.json` /
   `config.Production.json`; csproj, `launchSettings.json` (`DOTNET_ENVIRONMENT` `Development`), entry docs,
   `AppProcess`'s default environment, `SmokeScriptTests`' `--environment`, README; row 10.
8. Docs: getting-started (startup-failure examples on the guide's own `OrdersConsole`, the conversion problem, the
   abstract record and throwing constructor, the fallback qualifier), plan section 8, design D50, mvp samples if
   they name the files.

Deletes: `config.dev.json` and `config.prod.json` (renamed).

## Docs

- `docs/user-guide/getting-started.md`: as in step 8.
- `samples/BookingApp/README.md`: environment names.
- Design D50: the F33 settled part already lists the decisions; add the unconvertible-options behaviour only if
  missing (it is there).
- `Commandeer.Console/README.md`: status only (slice-close).

## Manual check

- Smoke script (plan section 8) through `SmokeScriptTests`, unchanged output, now with `--environment Development`.
- `dotnet run --project samples/BookingApp/ConsoleBookingApp -- --hotels hotels.json --bookings bookings.json -p
  "Hotels()"` with no environment loads `config.Production.json` (no change visible: the file is `{}`).

## Notes

- Checked before writing the examples: the CommandeerApp remarks on `BuildAsync` and hand-registered handlers, the
  `--timeout` / `--app-account` / `=` switch lists, the qualified `AddSettingsFile` summary, getting-started's
  `using Microsoft.Extensions.DependencyInjection;`, the blank line before "`RunOrProcessAsync` catches",
  runs-and-scripts' 64 row and the double blank line after `ArgumentsUsage` are already in the tree (done by F31/F32);
  no change needed there.
- Decided overnight: the booking `-p` run with an unconvertible setting (plan row's tests) is shown in
  `Commandeer.Cmd.Tests` (row 4) instead of the booking sample, because the booking app's only options are a string
  and a dictionary of strings, so no booking value can fail to convert, and adding a numeric setting to the sample is
  not in the plan row.
- Decided overnight: the booking environment files stay `{}`; row 10 shows they are found next to the app under the
  generic-host names (a required `AddSettingsFile` throws when a file is missing), because a value in them would
  change the sample's runs, which the plan row does not ask for.
- Decided overnight: `Settings_file_goes_after_the_command_line_when_the_app_removed_the_settings_source` (F31) now
  expects the last source to be a `MemoryConfigurationSource` instead of the file's `JsonConfigurationSource`, because
  the plan row changes the fallback to add the values read as one in-memory source; the values it checks are unchanged.
- Decided overnight: the conversion check walks public properties whose type has a string `TypeConverter` (and a
  public setter) and follows other classes; strings and collections are skipped, and the value is tried with
  `ConfigurationBinder.GetValue`, the binder's own conversion, because the slice's Approach and Out of scope say so.
- Row 4 (`ProcessRunTests.UnconvertibleOption_ExitsWith64`) passed when first run: rows 1-3 had already put the
  conversion problem into the `StartupException`, which `RunOrProcessAsync` turns into 64.
- Open manual check (overnight): `.claude/skills/slice-implement/SKILL.md` step 5 still says `DOTNET_ENVIRONMENT=dev`;
  the night run may not edit `.claude/`, so the owner changes it to `Development` (with `dev` the optional
  `config.dev.json` is simply not found, so the smoke run is unchanged).
- Smoke script (plan section 8, `DOTNET_ENVIRONMENT=Development`): exit 2 as expected; with no environment
  `-p "Hotels()"` loads `config.Production.json` and exits 0.
- Review fix: the conversion walk follows a nested class only when its section has values
  (`child.GetChildren().Any()`), so an options class that refers to itself, or a property whose type graph loops,
  no longer recurses until the stack overflows (an uncatchable crash). Test:
  `StartupValidationTests.Unconvertible_option_in_a_self_referencing_class_is_listed`.
- Closed (2026-12-16, overnight): gate green with 0 warnings and style clean (Cqrs.Abstractions 28, Architecture 24,
  App 90, Console 280, Cmd 306, Asp 55, ConsoleBookingApp 93, BookingApp 4, WeatherSample 31, WeatherDesktop 20,
  WeatherWeb 33); the runner's earlier gate with `-Linux` was green too. D50's P8 sentence about `config.dev.json` and
  `config.prod.json` is marked superseded by F33.
- Reviewer note: row 10 shows both environment files are next to the app (a required `AddSettingsFile`) and that
  `CreateApp`'s `Environment` is `Production` or `Development`, but not that `CreateApp` loaded that file: the files are
  `{}`, so it is covered only through `config.{app.Environment}.json` in `ConsoleBookingAppEntry`. A sharper test would
  look for a source whose path ends in the environment's file.
- Reviewer note: `StartupValidation`'s conversion walk looks under the property's name, so a property with
  `[ConfigurationKeyName]` is not found, and it follows only class-typed nested properties, not structs; both fail safe
  (Microsoft's `InvalidOperationException` comes out unchanged) and are not in the guide's list of exceptions.
- Reviewer note: the walk uses `GetProperties(Public | Instance)`, so a derived options class hiding a base property
  with `new` could list the same conversion problem twice (rare).
- Reviewer note: on the fallback `File.Exists` is checked before `SettingsFilesProvider.Read`, so an optional file
  deleted between the two throws `FileNotFoundException` instead of adding nothing (a negligible race, as before).
- Reviewer note: `StartupArgumentsTests` still passes `--environment dev` in one test; harmless (it is not about file
  names) but out of step with the generic-host names.
- Owner decides (overnight): whether to file a fixes slice for the conversion walk's gaps above (`ConfigurationKeyName`,
  struct-typed nested options, a property hidden with `new`). Options: a new fixes slice, or leave them (they fail
  safe). Chosen for now: left as notes, no slice added, so M6 can be complete.
