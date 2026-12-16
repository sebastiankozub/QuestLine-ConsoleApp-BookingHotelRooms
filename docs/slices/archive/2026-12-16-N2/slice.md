# N2 App package

Status: done
Plan row: | N2 App package | New App project (replaces P1). The binder becomes a small public API (`text → typed value`, also used by P6 converters), next to `RequiredArgument` and a base builder (`Services`, `Configuration`, `OnStart`) that Console's app builder extends. App references Cqrs.Abstractions and the configuration packages, not Cqrs. P2, P8 and P9 are then built here. Decided before the M6 night run (design D50): projects `Commandeer.App` and `Commandeer.App.Tests` in `Commandeer.sln` and `Commandeer.Ci.slnf`; the base builder is the public, unsealed `Commandeer.App.AppBuilder` (`Services`, `Configuration`, `Logging`, `Environment`, `Arguments<T>()`, `RequiredArgument`, `AddSettingsFile`, `Options<T>`, `OnStart`; `AppBuilder.Create(args)` alone, `await app.BuildAsync()` → `ServiceProvider` after validators and `OnStart`), and `CommandeerApp` becomes `public sealed class CommandeerApp : AppBuilder` with `CreateBuilder` unchanged; `app.Logging` (D45) moves into it unchanged; the binder's public part is `public static class ValueBinder` (`CanBind(Type)`, `TryBind(string, Type, out object?)`, `TypeName(Type)`), which Console's `ArgumentBinder` calls; App takes FluentValidation 12.0.0 and the `Microsoft.Extensions` Configuration (.CommandLine, .Json, .Binder), Options (.ConfigurationExtensions), DependencyInjection and Logging 9.0.0 packages, nothing else; the dependency rule gets App's row (Cqrs.Abstractions only) and App in the Console, Cmd and Asp rows, and the FluentValidation test allows Cqrs and App. | M | N1 | Console binds command arguments through App's binder; App has no reference to Cqrs; a console tool can read typed startup arguments with App alone; tests: `AppBuilder.Create(args)` with `BuildAsync` runs `OnStart` once and returns the provider; the architecture tests cover App (no Cqrs, FluentValidation allowed). |

## Goal

A developer can build a small console tool on `Commandeer.App` alone (services, configuration, logging, required
startup arguments, `OnStart` work, and text turned into typed values with the public `ValueBinder`), and a console
app's `CommandeerApp` is that same builder with text commands on top, so both start the same way.

## Out of scope

- `Arguments<T>()`, `StartupException` and exit 64 for bad startup arguments: P2.
- `Environment`, `AddSettingsFile`, `Options<T>`, registering `IConfiguration` and options in `BuildAsync`, and the
  booking sample's configuration changes: P8.
- Validators for startup arguments and options in `BuildAsync`: P9 (N2 only adds the FluentValidation package and
  allows it in the architecture tests).
- Converters for types that are not `IParsable<T>` (an overload of `ValueBinder`): P6.
- NuGet metadata and packing App: N5.
- Any change to what a command line binds or to its messages: Console keeps its behaviour, only the conversion
  moves.

## Segment and rules

Segment app: the new `Commandeer.App` (startup) under `Commandeer.Console` (design 2.2, D19, D50), plus the
architecture tests, the user guide and the design doc. Rules:

- App references `Commandeer.Cqrs.Abstractions` only, never `Commandeer.Cqrs`: params and cqrs meet only in
  Console (2.2). The dependency rule gets App's row; Console, Cmd and Asp rows add App.
- App takes exactly the packages D50 lists (FluentValidation 12.0.0; `Microsoft.Extensions.Configuration`,
  `.Configuration.CommandLine`, `.Configuration.Json`, `.Configuration.Binder`, `.Options`,
  `.Options.ConfigurationExtensions`, `.DependencyInjection`, `.Logging` 9.0.0), nothing else.
- Narrowest access: only `AppBuilder` and `ValueBinder` are new public types; everything else internal and sealed,
  with `///` docs on every public and internal member (the project generates its doc file).
- Bad declarations fail at startup, before `OnStart` (a bad `Logging:LogLevel` stays a startup failure, D45).
- The framework never writes to the console itself.
- Framework tests do not reference `samples/`. A new project goes into `Commandeer.sln` and `Commandeer.Ci.slnf`.
- When public behaviour changes, the user guide changes in the same slice.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | the types `string`, `int`, `int?`, an enum, `DateRange`, `DateOnly`, `decimal`; and `object`, `List<int>`, a plain class | `ValueBinder.CanBind(type)` | true for the first group (string, enum or `IParsable<T>` of itself, nullable too), false for the second | `ValueBinderTests.CanBind_accepts_strings_enums_and_parsables` (TestCase) | [x] |
| 2 | text and a bindable type: "42"/`int`, "5"/`int?`, "sgl"/an enum with `Sgl`, "2026-12-01"/`DateOnly`, "1.5"/`decimal` (invariant culture), "H1"/`string` | `ValueBinder.TryBind(text, type, out value)` | true, and `value` is the typed value (42, 5, `Sgl`, 1 Dec 2026, 1.5m, "H1") | `ValueBinderTests.TryBind_converts_text` (TestCase) | [x] |
| 3 | "abc"/`int`, "7"/an enum with no member 7, "2026-13-01"/`DateOnly` | `TryBind` | false, `value` null | `ValueBinderTests.TryBind_refuses_bad_text` (TestCase) | [x] |
| 4 | a type `CanBind` refuses (`object`) | `TryBind("x", typeof(object), out _)` | `ArgumentException` naming the type | `ValueBinderTests.TryBind_on_an_unbindable_type_throws` | [x] |
| 5 | `int`, `long`, `uint`, `int?`, `DateRange`, `decimal` | `ValueBinder.TypeName(type)` | "whole number" for the first four, "date or date range", "Decimal" | `ValueBinderTests.TypeName_names_the_type_for_messages` (TestCase) | [x] |
| 6 | Console's command lines (`ArgumentBinder` now calls `ValueBinder` for `CanBind`, `TryBind` and `TypeName` and has no conversion of its own) | the existing command-line tests run | they pass unchanged: same values, same messages ("'abc' is not a valid whole number for 'nights'. Usage: ...") | existing `CommandLineParserTests`, `ConsoleCommandsTests`, `CommandeerAppTests` | [x] |
| 7 | `AppBuilder.Create(["--nights", "3", "-p", "X()", "--script", "f.cmdr", "--output", "json"])` | `RequiredArgument("nights")`, then `RequiredArgument("hotels")` | "3" (Commandeer's switches and their values are left out, as in Console today); then `ArgumentException` "Missing required argument --hotels <value>." | `AppBuilderTests.RequiredArgument_reads_the_app_arguments`, `AppBuilderTests.RequiredArgument_missing_throws` | [x] |
| 8 | an App-only builder with a singleton in `Services` and two `OnStart` actions that record their order and resolve the singleton | `await app.BuildAsync()` | each action ran once, in the order added, before `BuildAsync` returned; the returned `ServiceProvider` resolves the same singleton instance | `AppBuilderTests.BuildAsync_runs_OnStart_once_and_returns_the_provider` | [x] |
| 9 | an App-only builder already built | `BuildAsync()` again | `InvalidOperationException` (a builder builds once); the `OnStart` actions did not run again | `AppBuilderTests.BuildAsync_twice_throws` | [x] |
| 10 | an App-only builder whose first `OnStart` action resolves a disposable singleton and whose second one throws | `BuildAsync()` | the action's exception comes out unchanged and the provider is disposed (the singleton was disposed) | `AppBuilderTests.BuildAsync_disposes_the_provider_when_OnStart_fails` | [x] |
| 11 | an App-only builder with a recording logger provider added through `app.Logging` and `Logging:LogLevel:Default` = "Warning" in `app.Configuration`; a second one with "Loud" | `BuildAsync()`, then an `ILogger` from the provider logs an information and a warning entry | the first: only the warning is recorded; the second: `InvalidOperationException` "Logging:LogLevel:Default is 'Loud', which is not a log level (...)." and no `OnStart` action ran (D45 unchanged, now in App) | `AppBuilderLoggingTests.Configured_level_filters_entries`, `AppBuilderLoggingTests.Unknown_level_fails_before_OnStart` | [x] |
| 12 | `CommandeerApp.CreateBuilder(args)` | inspected and used as today | it is an `AppBuilder`; `app.OnStart(...)` still returns `CommandeerApp` for chaining; every existing Console, Cmd and Asp test passes unchanged (logging, `RequiredArgument`, one build per builder, startup order) | `CommandeerAppTests.Builder_is_an_AppBuilder` plus the existing suites | [x] |
| 13 | the built assemblies and made-up graphs | the architecture tests run | App's row allows only `Commandeer.Cqrs.Abstractions`, and the built App assembly passes it (no Cqrs); a made-up `Commandeer.App → Commandeer.Cqrs` is reported; Console's built assembly references App and passes its row (App, Cqrs, Abstractions); Cmd and Asp rows include App; no framework assembly but Cqrs and App references FluentValidation | `DependencyRuleTests.App_references_only_abstractions`, `DependencyRuleTests.App_must_not_reference_cqrs`, `DependencyRuleTests.Console_references_only_app_cqrs_and_abstractions` (renamed from `Console_references_only_cqrs_and_abstractions`), `DependencyRuleTests.Only_cqrs_and_app_reference_fluentvalidation` (renamed) | [x] |
| 14 | the docs | read | the user guide's package table lists `Commandeer.App` (`AppBuilder`, `ValueBinder`) and `CommandeerApp` as built on it; getting-started has a short "A tool with App alone" part (`AppBuilder.Create(args)`, `RequiredArgument`, `ValueBinder.TryBind`, `OnStart`, `await app.BuildAsync()`); `Commandeer.Console/README.md` and CLAUDE.md-level package lists name App | by hand | [x] |

## Approach

1. `Commandeer.App/Commandeer.App.csproj` (net8.0, nullable, implicit usings, `GenerateDocumentationFile`), with
   D50's packages and a reference to `Commandeer.Cqrs.Abstractions`; `InternalsVisibleTo` `Commandeer.App.Tests`,
   `Commandeer.Console`, `Commandeer.Console.Tests`, `Commandeer.Cmd`, `Commandeer.Cmd.Tests`, `Commandeer.Asp`,
   `Commandeer.Asp.Tests` (only those that need an internal). `Commandeer.App.Tests/Commandeer.App.Tests.csproj`
   (NUnit, as `Commandeer.Console.Tests`). Add both to `Commandeer.sln` (`dotnet sln add`, lesson: `--in-root`
   if a folder is involved; the framework projects sit at the root) and `Commandeer.Ci.slnf`.
2. `Commandeer.App/ValueBinder.cs`: `public static class ValueBinder` with `CanBind`, `TryBind`, `TypeName`,
   moved from `Commandeer.Console/Commands/ArgumentBinder.cs` (`CanBind`, `TryConvert`, `TryParse<T>`, `TypeName`);
   `TryBind` unwraps `Nullable<T>` itself, converts the text as given (the caller trims) and throws
   `ArgumentException` for a type `CanBind` refuses. Rows 1 to 5 test-first in `Commandeer.App.Tests/ValueBinderTests.cs`.
3. `ArgumentBinder` calls `ValueBinder` and keeps counts, display names and usage; `CommandRegistry` calls
   `ValueBinder.CanBind` (or `ArgumentBinder.CanBind` forwards). Row 6. Deleted: `ArgumentBinder`'s `TryConvert`,
   `TryParse<T>`, `TryParseMethod` and `TypeName`.
4. Move `Commandeer.Console/Core/CommandeerSwitches.cs` and `Commandeer.Console/Core/LoggingConfiguration.cs` into
   App (namespace `Commandeer.App`, still internal); Cmd's uses follow the namespace. Their `<see cref>`s point at
   `AppBuilder` where they named `CommandeerApp`.
5. `Commandeer.App/AppBuilder.cs`: public, unsealed (`///` says it is designed for inheritance),
   `protected AppBuilder(string[] args)` and `public static AppBuilder Create(string[] args)`; `Services`,
   `Configuration`, `Logging` (the private `AppLoggingBuilder` moves with it), `RequiredArgument`,
   `OnStart(Func<IServiceProvider, Task>)` returning `AppBuilder`, and `public Task<ServiceProvider> BuildAsync()`.
   One internal core shared with Console, for example
   `internal Task<ServiceProvider> BuildCoreAsync(Action<IServiceCollection> register, Action<IServiceProvider> check)`:
   guard one build, register, build the provider, read `LoggerFilterOptions` (bad level fails here), run `check`,
   run the `OnStart` actions, dispose the provider on any failure. Rows 7 to 11 test-first in
   `Commandeer.App.Tests/AppBuilderTests.cs` and `AppBuilderLoggingTests.cs`.
6. `CommandeerApp : AppBuilder` (public sealed): the constructor calls the base; `Services`, `Configuration`,
   `Logging`, `RequiredArgument` and the `OnStart` list go; `public new CommandeerApp OnStart(...)` calls the base
   and returns `this`; `StartAsync` calls the base core with the `RunMode` and `AddCommandeerWithAliases` registration
   and the hooks' `Check`, then builds the session as today. The internal `Arguments` (raw command line, read by
   Cmd's `RunOrProcessAsync`) is renamed `CommandLine`, so P2's public `Arguments<T>()` does not clash with it.
   The "already built" message stays as today's for `CommandeerApp`. Row 12.
7. Architecture: `Commandeer.Architecture.Tests.csproj` references App; `DependencyRule.Allowed` gets
   `["Commandeer.App"] = ["Commandeer.Cqrs.Abstractions"]` and App in the Console, Cmd and Asp rows (its summary no
   longer says "only N2 App is still to come"); the tests of row 13. `Commandeer.Console.csproj` references App and
   drops the packages App now brings (Configuration, Configuration.CommandLine, DependencyInjection, Logging) only if
   nothing else needs them directly.
8. Docs (row 14): `docs/user-guide/README.md` (packages table), `docs/user-guide/getting-started.md` ("A tool with
   App alone"), `Commandeer.Console/README.md`, `CLAUDE.md`'s framework list if it names the packages.

## Docs

- User guide: README.md (packages table: `Commandeer.App` row; Console's row says `CommandeerApp` builds on
  `AppBuilder`), getting-started.md (a short App-alone part).
- `Commandeer.Console/README.md`: the package list and status.
- Design doc: 2.2 already describes App; at close, D50's N2 part gets anything decided overnight (below), and D45
  notes that logging setup now lives in App.
- `CLAUDE.md`: the framework list names `Commandeer.App`.

## Manual check

- `dotnet build` and `dotnet test` (the smoke script runs in `SmokeScriptTests`); `nightctl gate`.
- Plan section 8 by hand: the booking app's `-p --script ../scripts/smoke.cmdr --continue` run prints the same as
  before and exits 2.

## Notes

- Decided overnight: N2 builds only `Services`, `Configuration`, `Logging`, `RequiredArgument`, `OnStart`,
  `Create` and `BuildAsync` on `AppBuilder`; `Arguments<T>()` comes with P2, and `Environment`, `AddSettingsFile`,
  `Options<T>` and the `IConfiguration`/options registration in `BuildAsync` with P8, because the plan's P2 and P8
  rows build them and N2's row names only the base builder's `Services`, `Configuration`, `OnStart` and logging.
- Decided overnight: `CommandeerSwitches` moves into App (internal), because `AppBuilder.Create(args)` must leave
  Commandeer's own switches out of the app's arguments "as today" (D50, P2) and App cannot see Console.
- Decided overnight: `AppBuilder.OnStart` returns `AppBuilder` and `CommandeerApp` hides it with
  `new CommandeerApp OnStart(...)`, because D50 keeps `CommandeerApp`'s API unchanged and today's `OnStart` returns
  `CommandeerApp` for chaining.
- Decided overnight: the internal raw command line on `CommandeerApp` is renamed from `Arguments` to
  `CommandLine`, because P2 adds the public method `Arguments<T>()` to the base (D50) and C# does not allow a
  property and a method of the same name.
- Decided overnight: `ValueBinder.TryBind` throws `ArgumentException` for a type `CanBind` refuses, and does not
  trim, because Console's binder checks `CanBind` at startup and trims before converting; the public method should
  not silently accept a type it cannot bind.
- Decided overnight: App takes FluentValidation now although P9 first uses it, because N2's plan row and D50 list
  the package for N2; the architecture test allows it in App and does not require it.
- Seen overnight (slice-new, before any N2 code): the gate on the untouched tree failed once in
  `ConsoleHostTests.InterruptJustAfterTheLineIsRead_CancelsIt` ("Waited 00:00:10 for the prompt again.", F29's test)
  and passed when run alone: a load-sensitive flake, not caused by N2. If it recurs, it is a follow-up for F29's test,
  not for this slice.
- Decided overnight: `AppBuilder.BuildAsync`'s "already built" message is "The app was already built: a builder builds
  once. Create another builder for another app.", while `CommandeerApp` keeps today's message (passed to the shared
  `BuildCoreAsync`), because the slice keeps `CommandeerApp`'s message and names no text for App alone.
- Decided overnight: the raw command line stays an internal property of `CommandeerApp` (now `CommandLine`), not of
  `AppBuilder`, because only Cmd's `RunOrProcessAsync` reads it and the narrowest access works.
- Decided overnight: `AppBuilder`'s constructor and `OnStart` throw `ArgumentNullException` for null, so
  `CommandeerApp.OnStart(null)` now fails at once instead of at the build, because the conventions ask for documented
  argument checks on public members; no existing test relied on the old behaviour.
- Decided overnight: `Commandeer.Console.csproj` drops its direct Configuration, Configuration.CommandLine,
  DependencyInjection and Logging package references, because Console gets them through App (Approach 7); App shows
  its internals only to `Commandeer.App.Tests`, `Commandeer.Console` (the shared build core) and `Commandeer.Cmd`
  (`CommandeerSwitches`).
- Smoke script run by hand (`-p --script ../scripts/smoke.cmdr --continue`, `DOTNET_ENVIRONMENT=dev`): exit 2, the
  same lines as `smoke.expected.txt` apart from the dates the real clock moves and the LoggingBehavior warning on
  stderr; no `*.json.saved` files left. `SmokeScriptTests` compares it exactly with the fixed clock and passes.
- Reviewers' notes fixed at close: `CommandeerApp`'s remarks say again that handlers and validators are added to
  `Services` when the app starts (a hand-registered handler counts, a second one is an error), and that a console app
  starts with `RunAsync`, `BuildSessionAsync` or `RunOrProcessAsync`, not the inherited `BuildAsync` (which builds
  without the commands and uses up the one build); getting-started says the same. `AppBuilder.Create`'s and
  `CommandeerApp.CreateBuilder`'s docs list every switch left out (`--timeout`, `--app-account`, and the `=`
  spellings too). `AppBuilder`'s remarks no longer say an app cannot derive from it, but that a derived class outside
  the framework cannot change the build. The "A tool with App alone" snippet has `using
  Microsoft.Extensions.DependencyInjection;`.
- Left for P2 and P9 (reviewers' nit, still true): getting-started's "What fails at startup" opens with `RunAsync`,
  `BuildSessionAsync` and `-p`; an App-alone `BuildAsync` fails at startup too (the App section says so). P2 and P9
  extend that section with `StartupException` anyway.
- Reviewers confirmed, no change: examples 1 to 13 are covered by the named tests without weakened assertions; the
  provider is disposed once on an `OnStart` or level failure; only `AppBuilder` and `ValueBinder` are new public types.
- Manual checks done overnight: `dotnet build` and `dotnet test` through `nightctl gate` (0 warnings, all green) and
  the smoke run above; nothing needs a person.
