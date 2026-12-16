# A5 Logging setup

Status: done
Plan row: | A5 Logging setup | `app.Logging` to configure `ILogger` providers; defaults to none. Decided before the M5 night run (design D37): `app.Logging` is an `ILoggingBuilder` with no providers by default that also reads configuration's "Logging" section; `Commandeer.Console` takes `Microsoft.Extensions.Logging` 9.0.0. The booking sample adds `Microsoft.Extensions.Logging.Console` 9.0.0 with `LogToStandardErrorThreshold = Trace` and config.json `Logging:LogLevel:Default` Warning. | S | C5 | logging behaviour writes through it in the sample; the sample's log lines go to stderr and a `-p` run's stdout is still only JSON. |

## Goal

An app developer writes `app.Logging.AddConsole(...)` (or any `ILoggerProvider`) on `CommandeerApp` and sets levels
in the app's configuration under `Logging:LogLevel`, and Commandeer's per-request lines (C5), its fault entries (C3),
event handler failures (C6) and the attach audit go there; with no provider added nothing is written. The booking
sample does this with its log lines on stderr, so a `-p --output json` run's stdout stays JSON only.

## Out of scope

- Generic-host and ASP.NET apps: they already have `builder.Logging` and the host's configuration (R4, hosting.md);
  `Commandeer.Asp` is not touched.
- Provider-specific configuration sections (`Logging:Console:LogLevel`, `Logging:Console:FormatterName`, ...): they
  need `Microsoft.Extensions.Logging.Configuration`, which D37 does not list (see Notes). Only `Logging:LogLevel` is
  read.
- Reloading levels when a settings file changes while the app runs.
- The C5 review's leftovers (the success line inside the `try`, the scope's text, the docs naming
  `Commandeer.Cqrs`): F26.
- Coloured console output: A4. Ctrl+C: done in A2 (its leftovers are F29).
- A logging package of the framework's own (Serilog and so on): an app adds the provider it wants.

## Segment and rules

- **app** (`Commandeer.Console`): `CommandeerApp.Logging`, a public `ILoggingBuilder` over `CommandeerApp.Services`;
  `Commandeer.Console` takes `Microsoft.Extensions.Logging` 9.0.0 (D37). The cqrs segment is unchanged: its
  behaviours already take an optional `ILoggerFactory` (D39, D41, D42).
- **sample** (`samples/BookingApp/ConsoleBookingApp`): adds `Microsoft.Extensions.Logging.Console` 9.0.0 (D37).
- Rules: params and cqrs never reference each other; the framework never writes to the console itself (a provider
  the app adds does); a bad level in configuration fails at startup, before `OnStart`, not at the first log line;
  framework tests do not reference `samples/`; test requests stay private unless a test needs them as commands
  (lessons).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a new `CommandeerApp` | the app reads `app.Logging` | it is an `ILoggingBuilder` whose `Services` is `app.Services`, and after the app is built the provider resolves an `ILoggerFactory` with no providers: a request runs and nothing is written anywhere (no exception, no output besides the outcome) | `CommandeerAppLoggingTests.Logging_has_no_providers_by_default` | [x] |
| 2 | an app that adds a recording provider with `app.Logging.AddProvider(...)` | a line runs `Note()` (succeeds) | the provider gets "NoteCommand ended with Succeeded in N ms." at Information, category `Commandeer.Cqrs.LoggingBehavior` | `CommandeerAppLoggingTests.Provider_added_to_Logging_gets_the_request_line` | [x] |
| 3 | example 2, and `app.Configuration` holds `Logging:LogLevel:Default` = `Warning` | a succeeding line and then a line whose handler returns `NotFound` | only the Warning line "… ended with NotFound in N ms." is written; the Information line is filtered out | `CommandeerAppLoggingTests.Configured_default_level_filters_lines` | [x] |
| 4 | example 2, `Logging:LogLevel:Default` = `Warning` and `Logging:LogLevel:Commandeer.Cqrs.LoggingBehavior` = `Information` | a succeeding line | its Information line is written: the longer category wins, as in .NET's own configuration rules | `CommandeerAppLoggingTests.Configured_category_level_overrides_the_default` | [x] |
| 5 | example 2, the configuration source (an in-memory collection) added to `app.Configuration` **after** the app read `app.Logging` and added its provider | the app runs a succeeding line with `Default` = `None` | nothing is written: the section is read when the app is built, not when `Logging` is first touched | `CommandeerAppLoggingTests.Configuration_added_later_is_read` | [x] |
| 6 | `Logging:LogLevel:Default` = `Warning` in configuration and `app.Logging.AddFilter("Commandeer.Cqrs.LoggingBehavior", LogLevel.Information)` in code | a succeeding line | it is written: a filter in code wins over configuration at the same or a less specific category, because configuration's rules come first | `CommandeerAppLoggingTests.Filter_in_code_wins_over_configuration` | [x] |
| 7 | `Logging:LogLevel:Default` = `Loud` | `RunAsync` (and `BuildSessionAsync`) | `InvalidOperationException` "Logging:LogLevel:Default is 'Loud', which is not a log level (Trace, Debug, Information, Warning, Error, Critical, None)." before any `OnStart` action runs; level names compare ignoring case (`warning` is fine) | `CommandeerAppLoggingTests.Unknown_level_fails_at_startup` | [x] |
| 8 | an app that also calls `app.Services.AddLogging(b => b.AddProvider(...))` itself, besides `app.Logging` | a succeeding line | both providers get the line once each: `app.Logging` and `Services.AddLogging` configure the same one `ILoggerFactory` | `CommandeerAppLoggingTests.Services_AddLogging_and_Logging_share_one_factory` | [x] |
| 9 | the built booking console, `DOTNET_ENVIRONMENT=dev`, config.json `Logging:LogLevel:Default` = `Warning` | `-p "Hotels()" -p "Search(ZZ, 5, SGL)" --continue --output json` as a real process | exit 1; every stdout line parses as one JSON object and there are two; stderr holds "SearchQuery ended with NotFound" and no "HotelsQuery ended with Succeeded" (Information filtered by config.json) | `LoggingProcessTests.P_run_logs_to_stderr_and_keeps_stdout_json` (sample test project) | [x] |
| 10 | the booking console at its prompt in a terminal | type `Search(ZZ, 5, SGL)` | the warning line from the console logger appears (stderr), next to the booking text's "✗ [NotFound] …" | manual | [ ] |

## Approach

1. `Commandeer.Console/Commandeer.Console.csproj`: add `Microsoft.Extensions.Logging` 9.0.0.
2. `Commandeer.Console/CommandeerApp.cs`: a public `ILoggingBuilder Logging` property (a small internal sealed
   `AppLoggingBuilder` over `Services`, or the same as a private nested class); in the constructor call
   `Services.AddLogging()` and register, first, an `IConfigureOptions<LoggerFilterOptions>` that reads
   `Configuration.GetSection("Logging:LogLevel")` when the options are built (key `Default` is the rule without a
   category, every other key a category rule), so configuration added later counts and the app's own filters
   (registered later) win at equal specificity. In `StartAsync`, after `BuildServiceProvider`, resolve
   `IOptions<LoggerFilterOptions>.Value` so a bad level throws `InvalidOperationException` before the hooks' checks
   and `OnStart`; dispose the provider as the existing `catch` does.
3. A new internal `Commandeer.Console/Core/LoggingConfiguration.cs` (the `IConfigureOptions<LoggerFilterOptions>`
   and its message), with `///` docs.
4. `Commandeer.Console.Tests/CommandeerAppLoggingTests.cs`: examples 1–8, with a recording `ILoggerProvider` and
   private requests and handlers (one returning `Error.NotFound`).
5. `samples/BookingApp/ConsoleBookingApp/ConsoleBookingApp.csproj`: `Microsoft.Extensions.Logging.Console` 9.0.0;
   `ConsoleBookingAppEntry.CreateApp`: `app.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace)`;
   `config.json`: `"Logging": { "LogLevel": { "Default": "Warning" } }`.
6. `samples/BookingApp/ConsoleBookingAppTest/LoggingProcessTests.cs`: example 9 with `AppProcess`.
7. Check `SmokeScriptTests` and `TwoProcessTests` still pass (stdout unchanged; stderr may now carry warnings).

Nothing is deleted.

## Docs

- `docs/user-guide/getting-started.md`: a "Logging" part under "Startup arguments, settings and startup work":
  `app.Logging.AddConsole(...)`, `Logging:LogLevel` in configuration, nothing written without a provider, stderr
  for `-p` runs, an unknown level failing at startup (also in "What fails at startup").
- `docs/user-guide/attach.md` (the audit paragraph) and `dispatcher-only.md` (C3 and C5 bullets): name `app.Logging`
  as the console app's way to register logging.
- `docs/user-guide/README.md`: `CommandeerApp.Logging` in the packages table if the row lists members.
- `Commandeer.Console/README.md`: status row and the logging bullet.
- `docs/commandeer-framework-design.md`: the status line (section 8 "app" row) and a D-row for the decisions below.
- `samples/BookingApp/README.md`: one line on the log lines on stderr and `Logging:LogLevel` in config.json.

## Manual check

- Smoke script (plan section 8) through `-p --script ../scripts/smoke.cmdr --continue`: stdout as
  `smoke.expected.txt`, exit 2, and stderr shows one warning for `Search(ZZ, 5, SGL)` only.
- Example 10 at the prompt in a terminal.

## Notes

- Decided overnight: `Logging:LogLevel` is read by Commandeer.Console itself with `Microsoft.Extensions.Configuration`
  (already referenced), mirroring .NET's rules (`Default` = no category, other keys category prefixes, level names
  ignoring case), instead of adding `Microsoft.Extensions.Logging.Configuration`, because D37 names only
  `Microsoft.Extensions.Logging` 9.0.0 for Console and autonomous.md forbids adding a dependency the docs don't
  give. Provider sections (`Logging:Console:...`) are therefore not read; an app sets provider options in code, as
  the booking sample does. The owner may prefer the package instead, which would also read provider sections.
- Decided overnight: configuration's rules are registered before any of the app's own filters, so `AddFilter` in code
  wins at equal specificity, because that is the order a .NET generic host gives (configuration first, then
  `builder.Logging` calls) and hosting.md points apps at the host's behaviour.
- Decided overnight: an unknown level is an `InvalidOperationException` when the app is built, before `OnStart`,
  because the slice rules say bad declarations fail at startup, not when used.
- Decided overnight: `app.Logging` registers `AddLogging()` always, so an `ILoggerFactory` with no providers exists in
  every `CommandeerApp`; D39's reason against a `NullLoggerFactory` does not apply, since `AddLogging` registers with
  `TryAdd` and an app's own `Services.AddLogging(...)` adds to the same factory (example 8).
- Implemented overnight: examples 5 and 8 passed already against the red stub (an `ILoggingBuilder` over `Services`
  without `AddLogging`): with no factory nothing is written (5), and `AddLogging` already shares one factory (8). They
  went on discriminating once `AddLogging` was called in the constructor (5 fails if the section is read early).
  Example 6 also covers the same-category cases (`Default` against `AddFilter(null, ...)`, a category against the same
  category), where only the registration order decides.
- Smoke script run overnight (`-p --script ../scripts/smoke.cmdr --continue`, `DOTNET_ENVIRONMENT=dev`): exit 2,
  stdout as `smoke.expected.txt` but for the date-relative `Search(H1, 30, SGL)` line (the expected file uses
  `SmokeScriptTests`' fixed clock), and stderr held one warning only, "SearchQuery ended with NotFound in 0 ms.".
- Open manual check (overnight): example 10, `Search(ZZ, 5, SGL)` at the booking prompt in a terminal shows the console
  logger's warning (stderr) next to "✗ [NotFound] …".
- Closed overnight (2026-12-16): build 0 warnings, every test project green, smoke script re-run at close (exit 2,
  stdout as `smoke.expected.txt` but for the date-relative `Search(H1, 30, SGL)` line, stderr one warning only,
  "SearchQuery ended with NotFound in 1 ms.").
- Review: examples 1-9 discriminate (example 3 relies on `AddLogging`'s default MinLevel Information, example 9 would
  fail without config.json's Warning, example 6's three cases cover the equal-specificity ones); no test was bent.
- Review: a bad level also stops a `-p` run (Cmd's `RunOrProcessAsync` builds its session through the same
  `StartAsync`); at close the `Logging` XML remarks, getting-started's "What fails at startup" and the Console README
  say so. No test covers it yet: F30.
- Review, for the owner: `LoggingConfiguration` rejects numeric levels ("2"), which .NET's own
  `LoggerFilterConfigureOptions` accepts, so a config.json copied from a generic-host app that uses numbers fails at
  startup. D45 records names only; confirm or change it (F30).
- Review, harmless: `LoggingConfiguration.Parse` trims the value before matching, but the message quotes the untrimmed
  value (F30).
- Review, intended behaviour change (D45): every `CommandeerApp` now has an `ILoggerFactory`, so `LoggingBehavior`
  always times requests and creates scopes, and `AttachSetup` gets a real (provider-less) factory instead of
  `NullLogger`. Output is unchanged with no provider; the C5/C6 XML docs ("null when the app has none") stay true for
  other containers.
- Review, for example 10: `ConsoleLoggerProvider` writes from its own background queue, so a warning line may
  interleave with the `booking> ` prompt on the terminal; look for it at the manual check. A `-p` run is safe: the
  session owns the provider and disposing it flushes the queue (example 9).
- Closed overnight: the `CommandeerApp.Logging` summary and the Console README's "Changed" bullet now cite D45 next to
  D37; the README's status row already named A5.
