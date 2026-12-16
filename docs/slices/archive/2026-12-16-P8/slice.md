# P8 Configuration in DI

Status: done
Plan row: | P8 Configuration in DI (was F2) | Command-line arguments become part of `app.Configuration`, which is registered as `IConfiguration`; `AddOptions()`, and `app.Options<T>(section)` binds a section. `--Section:Key value` overrides a file setting: settings files are added with `app.AddSettingsFile(path, optional)`, which keeps them before the command line, so overrides apply to values read at any time (decided 2026-12-13). The booking app drops its manual `IConfigurationRoot` registration. Decided before the M6 night run (design D50): built in App on `AppBuilder`. `app.Environment` is `--environment`, else `DOTNET_ENVIRONMENT`, else `Production`. `AddSettingsFile(path, optional = false)` adds JSON without reload, before the command line, resolves a relative path against `AppContext.BaseDirectory` and returns the builder. `Options<T>(section)` returns `OptionsBuilder<T>`; a missing section binds defaults. The booking sample binds `UserInterfaceOptions` with `Options<T>` (its formatter takes `IOptions<UserInterfaceOptions>`), loads `config.{app.Environment}.json` as optional, and drops `MyFirstClass`, `SecondOptions` and their config.json sections. | S | N2 | tests: a handler gets `IOptions<T>`; a command-line value wins over a file; `IConfiguration` resolves; the environment's three sources in order; a relative settings path found from another current directory; a missing optional file and a missing section are no error, a missing required file is. |

## Goal

An app developer adds settings files with `app.AddSettingsFile(path, optional)` (found next to the app, before the
command line, so `--Section:Key value` overrides them), binds a section with `app.Options<T>(section)` so handlers and
services take `IOptions<T>`, resolves `IConfiguration`, and reads `app.Environment` (`--environment`, else
`DOTNET_ENVIRONMENT`, else `Production`), on `AppBuilder` alone or on `CommandeerApp`.

## Out of scope

- Validators for the startup-argument record or for options bound with `Options<T>`, their messages prefixed with the
  section, and `StartupException` from them: P9.
- Reloading a settings file when it changes: D50 says no reload.
- Settings formats other than JSON (XML, INI, user secrets), and environment variables as a configuration source
  beyond `DOTNET_ENVIRONMENT` for `Environment`: nothing in the plan or D50 asks for them.
- `Commandeer.Asp`'s generic-host path: a generic host has its own configuration, environment and `IConfiguration`.
- An `IHostEnvironment`-like type: D50 makes `Environment` a plain string.
- The booking sample's unused `UserCommands` section in `config.json`: the plan row names only the `MyFirstClass` and
  `SecondOptions` sections.

## Segment and rules

Segment app: `Commandeer.App` (`AppBuilder`), plus the booking sample, the user guide, the README and the design doc.
Rules:

- App references `Commandeer.Cqrs.Abstractions` only (2.2, D50); the packages it needs (Configuration.Json,
  .CommandLine, .Binder, Options.ConfigurationExtensions) are already in its csproj, nothing new is added.
- Narrowest access: `Environment`, `AddSettingsFile` and `Options<T>` on `AppBuilder` are the only new public members,
  each with `///` docs; anything else stays internal or private.
- Inside `AppBuilder` the property `Environment` hides `System.Environment`: write `System.Environment` there.
- The framework never writes to the console itself.
- Framework tests do not reference `samples/`.
- When public behaviour changes, the user guide changes in the same slice.

## Examples

Unit tests use `sealed class WidthOptions { public int Width { get; set; } = 40; public string Title { get; set; } =
""; }` bound from section `UserInterface`, and JSON files written by the test into `AppContext.BaseDirectory` under a
unique name (deleted in `TearDown`). Tests that set `DOTNET_ENVIRONMENT` or the current directory are
`[NonParallelizable]` and restore what they changed.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `AppBuilder.Create(["--UserInterface:Width", "80"])` | `app.Configuration["UserInterface:Width"]` | `"80"`: the app's command-line arguments are part of `Configuration` (Commandeer's own switches are not: `-p X()` adds no key) | `AppConfigurationTests.Command_line_is_part_of_configuration` | [x] |
| 2 | a builder | `await app.BuildAsync()`, resolve `IConfiguration` | the same values as `app.Configuration` (`UserInterface:Width` is `"80"`) | `AppConfigurationTests.Configuration_resolves_as_IConfiguration` | [x] |
| 3 | a settings file `{"UserInterface":{"Width":60,"Title":"File"}}` and `["--UserInterface:Width", "80"]` | `app.AddSettingsFile(name)` (after `Create`), `BuildAsync`, read `IOptions<WidthOptions>` bound with `app.Options<WidthOptions>("UserInterface")` | `Width` 80 (the command line wins over the file, though the file was added later), `Title` `"File"` | `AppConfigurationTests.Command_line_wins_over_a_settings_file` | [x] |
| 4 | two settings files adding `UserInterface:Title` `"First"` then `"Second"` | `AddSettingsFile(first).AddSettingsFile(second)` | `Title` is `"Second"`: later files win among files; `AddSettingsFile` returns the same builder for chaining | `AppConfigurationTests.Later_settings_file_wins_and_calls_chain` | [x] |
| 5 | a settings file in `AppContext.BaseDirectory`, the current directory set to a temp folder | `AddSettingsFile("<name>.json")` (relative) | its values are read: a relative path resolves against `AppContext.BaseDirectory`; an absolute path to a file in the temp folder is used as is | `AppConfigurationTests.Relative_path_is_found_next_to_the_app` | [x] |
| 6 | no such file | `AddSettingsFile("missing.json", optional: true)`; then `AddSettingsFile("missing.json")` | the first adds nothing and is no error; the second throws `FileNotFoundException` naming the file | `AppConfigurationTests.Missing_optional_file_is_no_error_missing_required_file_is` | [x] |
| 7 | no `UserInterface` section | `app.Options<WidthOptions>("UserInterface")`, `BuildAsync`, `IOptions<WidthOptions>` | the defaults (`Width` 40), no error; `Options<T>` returns Microsoft's `OptionsBuilder<WidthOptions>` (its `Name` is the default name) | `AppConfigurationTests.Missing_section_binds_defaults` | [x] |
| 8 | `DOTNET_ENVIRONMENT` set to `Staging` or unset, and `--environment Dev` given or not | `AppBuilder.Create(args).Environment` | `--environment` given: `"Dev"`; else the variable: `"Staging"`; neither (or both empty): `"Production"` | `AppConfigurationTests.Environment_from_the_command_line_then_the_variable_then_Production` (TestCase) | [x] |
| 9 | a `CommandeerApp` with `Options<WidthOptions>("UserInterface")`, `--UserInterface:Width 80`, and a command whose handler takes `IOptions<WidthOptions>` and returns `Width` | the line is run in a session | the outcome's value is 80: a handler gets `IOptions<T>` | `CommandeerAppTests.Handler_gets_options_bound_with_Options` | [x] |
| 10 | `Options<T>` with a null or empty section; `AddSettingsFile` with a null or empty path | the call | `ArgumentException` (`ArgumentNullException` for null) | `AppConfigurationTests.Bad_section_or_path_is_refused` | [x] |
| 11 | the booking sample: `CreateApp(args, output)` uses `app.AddSettingsFile("config.json").AddSettingsFile($"config.{app.Environment}.json", optional: true)`, `app.Options<UserInterfaceOptions>("UserInterface")`, `BookingTextFormatter` takes `IOptions<UserInterfaceOptions>`, no `IConfigurationRoot` registration, `MyFirstClass`, `SecondOptions` and their sections gone; `RunAsync` no longer reads `DOTNET_ENVIRONMENT` itself; `SmokeScriptTests` passes `--environment dev` in place of the `"dev"` parameter | the existing booking tests and the smoke script run | they pass: the booking app starts and prints as before | existing `SmokeScriptTests`, `TwoProcessTests`, `LoggingProcessTests`, `AppProcessTests`, `BookingTextFormatterTests` | [x] |
| 12 | the booking app as a process with `--UserInterface:CommandPrompt "hi> "` at the prompt (stdin `Exit()`) | it runs | the prompt shown is `hi> `: a command-line value overrides `config.json` in the sample | `AppProcessTests.Command_line_overrides_a_setting` | [x] |
| 13 | the docs | read | getting-started's "Startup arguments, settings and startup work" uses `AddSettingsFile`, `Options<T>`, `Environment` and the override order; "A tool with App alone" says `BuildAsync` registers `IConfiguration`; README status; MVP sample 1.1 matches the booking code | by hand | [x] |

## Approach

1. `Commandeer.App/AppBuilder.cs`: in the constructor add the filtered arguments to `Configuration` as its
   command-line source (keep the source, or its index, so files go before it), call `Services.AddOptions()`, and set
   `Environment` (`_arguments["environment"]`, else `System.Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")`,
   empty counting as not set, else `"Production"`). Add `AddSettingsFile(string path, bool optional = false)`: resolve a
   relative path with `Path.Combine(AppContext.BaseDirectory, path)`, build a `JsonConfigurationSource` (no reload,
   `ResolveFileProvider()`), insert it before the command-line source in `Configuration.Sources` (append when the app
   removed that source), return `this`. Add `Options<T>(string section) where T : class` returning
   `Services.AddOptions<T>().Bind(Configuration.GetSection(section))`. In `BuildCoreAsync` add
   `Services.TryAddSingleton<IConfiguration>(Configuration)` before `register`, so an app's own registration stays.
   Update the class remarks, `Configuration`'s docs and `BuildAsync`'s docs. Rows 1 to 8 and 10 test-first in the new
   `Commandeer.App.Tests/AppConfigurationTests.cs`.
2. `Commandeer.Console.Tests/CommandeerAppTests.cs`: row 9 (a private request and handler as the lessons say, or a
   public one with its handler if the scan needs it).
3. Booking sample: `ConsoleBookingAppEntry.CreateApp(string[] args, TextWriter? output = null)` as in row 11;
   `BookingConsole.Configure` takes `IOptions<UserInterfaceOptions>`; `BookingTextFormatter` takes
   `IOptions<UserInterfaceOptions>?`; `Configuration/Options.cs` keeps only `UserInterfaceOptions` (with `///` docs);
   `config.json` loses `FirstOptions` and `SecondOptions`; `config.dev.json` and `config.prod.json` lose
   `MyFirstClass` and `MySecondClass` (they stay as `{}` so the environment file pattern still shows);
   `SmokeScriptTests`, `BookingTextFormatterTests` adapted to the new signatures; row 12 in `AppProcessTests`.
4. Docs (row 13), the design doc 5.2 and D50 (anything decided overnight), README status line for M6.

Deleted: `MyFirstClass`, `SecondOptions`, their config sections, the sample's `IConfigurationRoot` registration and
`SetBasePath(Directory.GetCurrentDirectory())`.

## Docs

- User guide: getting-started.md ("Startup arguments, settings and startup work", "A tool with App alone").
- `Commandeer.Console/README.md`: the `Commandeer.App` row and the M6 status (P8 done).
- Design doc 5.2: check it says what P8 built; D50's P8 part gets what was decided overnight.
- `docs/commandeer-mvp-samples.md` 1.1: already shows `AddSettingsFile` and `Options<T>`; check it matches.
- `samples/BookingApp/README.md`: `--environment dev` next to `DOTNET_ENVIRONMENT`.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate`.
- Plan section 8 by hand: the booking app's `-p --script ../scripts/smoke.cmdr --continue` run prints the same as
  before and exits 2.
- By hand: `dotnet run --project samples/BookingApp/ConsoleBookingApp -- --hotels hotels.json --bookings
  bookings.json --UserInterface:CommandPrompt "hi> "` shows `hi> ` as the prompt, started from the repository root
  (settings found next to the app).

## Notes

- Decided overnight: the booking formatter takes `IOptions<UserInterfaceOptions>` built with `Options.Create` from the
  section read at configure time, and `BookingConsole` reads the prompt and aliases from it then, because the plan row
  asks for the formatter to take `IOptions<UserInterfaceOptions>` but `AddTextOutput`, `Aliases` and
  `Console.Prompt` take values before the services are built; `Options<UserInterfaceOptions>` registers the same
  section for handlers.
- Decided overnight: `IConfiguration` is registered with `TryAdd` in the shared build, so an app that registers its
  own keeps it, because D50 says `BuildAsync` registers it and says nothing about replacing the app's.
- Decided overnight: a key the app adds with `Configuration.AddJsonFile` directly still goes after the command line
  (and wins over it); only `AddSettingsFile` keeps files before the command line, because the plan row puts the
  ordering in `AddSettingsFile`.
- Decided overnight: an empty `--environment` or `DOTNET_ENVIRONMENT` counts as not set, as `RequiredArgument` and
  `Arguments<T>()` treat an empty value.
- Decided overnight: `config.dev.json` and `config.prod.json` stay as `{}` after their sections are removed, because
  the plan row keeps loading `config.{app.Environment}.json` and drops only the sections.
- Decided overnight: a missing required settings file throws `FileNotFoundException` (naming the path given and the
  full path) when `AddSettingsFile` is called, and a file that fails to load (bad JSON) is taken out of
  `Configuration` again before the exception goes on, because the plan row asks for the error at the call and a
  source left behind would fail every later change to the configuration.
- Decided overnight (review fix): settings files live in one configuration source of Commandeer's own
  (`SettingsFilesSource`), placed before the command line when the builder starts; `AddSettingsFile` reads the file
  into that source's provider instead of inserting a source, so `ConfigurationManager` does not rebuild its providers
  and a value set through `app.Configuration[...]` before the call stays (it wins over files and the command line),
  because the reviewer found `Sources.Insert` dropped such values and getting-started promises a fixed order whatever
  the order of the calls. A bad JSON file still throws `InvalidDataException` and adds nothing.
- Manual checks run overnight: the smoke script (`-p --script ../scripts/smoke.cmdr --continue --environment dev`
  from `ConsoleBookingApp`) prints the booking text and exits 2; started from the repository root with
  `--UserInterface:CommandPrompt "hi> "` and stdin `Exit()`, the app showed the banner and `hi> ` and exited 0.
- Left as it was: the booking app's launch profiles still set `DOTNET_ENVIRONMENT=dev`, which `app.Environment`
  reads; the first profile's arguments (` sfsd --wer `) were already not valid startup arguments before P8.
- Manual checks run at close (2026-12-16): `nightctl gate` green (0 warnings, style clean, Linux not run); the smoke
  script with `DOTNET_ENVIRONMENT=dev` from `ConsoleBookingApp` printed the booking text and exited 2, no
  `*.json.saved` left; started from the repository root with `--UserInterface:CommandPrompt "hi> "` and stdin
  `Exit()`, the app showed `hi> ` and exited 0.
- Reviewers' notes kept at close: `AddSettingsFile`'s fallback (the app removed Commandeer's settings source, so the
  file goes after the command line) has no test, and its `catch` calls `Configuration.Sources.Remove`, which rebuilds
  every provider and drops values set through the indexer; `SettingsFilesProvider`'s JSON providers and their
  `PhysicalFileProvider`s are never disposed (harmless without reload); the public `WidthQuery` in
  `CommandeerAppTests` widens the command set of every test that scans that assembly. All three went to F31, added
  to M6.
- Reviewers' notes confirmed at close: every example row has a test asserting what it says; the single
  `SettingsFilesSource` is sound because `ConfigurationManager.Sources.Add` loads only the new provider and the
  indexer writes to every provider, and a value set in code wins only because the files' provider takes a file's
  values when it is added, before any later indexer write (now said in D50); scope and public members match the
  slice; the docs are updated.
- Fixed at close: the sample's `UserInterfaceOptions` is `public sealed`, as CLAUDE.md asks of a rewritten class.
- Owner decides (overnight): the booking sample's `config.prod.json` is loaded only with `--environment prod`, since
  the default environment is `Production` and the sample looks for `config.Production.json`. Options: rename it to
  `config.Production.json` so the default picks it up, keep it as an empty placeholder for `--environment prod`, or
  delete it. Kept as it is for now (`{}`, documented in the booking README and D50).
- Seen at close: one gate run had `ConsoleHostTests.InterruptJustAfterTheLineIsRead_CancelsIt` (F29's, untouched by
  P8) time out waiting 10 s for the prompt; it passed three times alone and in the next full gate. A flake to watch.
