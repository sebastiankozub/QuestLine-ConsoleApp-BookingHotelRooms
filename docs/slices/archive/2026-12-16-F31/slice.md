# F31 Configuration review leftovers

Status: done
Plan row: | F31 Configuration review leftovers | Findings from the P8 review (2026-12-16), in App. `AppBuilder.AddSettingsFile`'s fallback (the app removed the settings-files source, so the file is appended after the command line as `AddJsonFile` would) has no test; its `catch` calls `Configuration.Sources.Remove`, which makes `ConfigurationManager` rebuild every provider and drops values set through the indexer, which getting-started promises to keep: test the fallback and keep indexer values when a bad file is refused there (or say in the docs that this path does not keep them). `SettingsFilesProvider`'s `JsonConfigurationProvider` and the `PhysicalFileProvider` that `ResolveFileProvider` creates per file are never disposed, which is harmless while there is no reload: say so in a comment where they are created. `Commandeer.Console.Tests`' public `WidthQuery` joins the command set of every test that scans the test assembly: make it private (as the lessons say) if the scan allows, or say why it is public. | S | P8 | tests: a settings file added after the app removed Commandeer's settings source is read after the command line; a bad file refused on that path keeps a value set through the indexer (or the docs say it does not); the comment on non-disposal is there. |

## Goal

An app that took Commandeer's settings source out of `app.Configuration` still gets its `AddSettingsFile` files read
after the command line, as `AddJsonFile` would, and a bad file refused on that path no longer wipes the values the app
set through the indexer; the non-disposal of the files' providers and the public `WidthQuery` in the console tests are
explained where they are.

## Out of scope

- Reloading settings files on change (and so disposing their providers): not planned in M6.
- A separate heading for settings failures (`Startup settings are not valid:`): owner's question from P9, and F32's
  area if anywhere.
- Changing the normal path of `AddSettingsFile` (files in `SettingsFilesSource`, before the command line): P8 settled it.
- Renaming the booking sample's `config.prod.json`: owner's question recorded in D50.

## Segment and rules

- App (`Commandeer.App`: `AppBuilder.AddSettingsFile`, `SettingsFiles.cs`) and the console tests
  (`Commandeer.Console.Tests/CommandeerAppTests.cs`). No public API changes.
- Bad declarations fail at startup, not when typed; a refused file must leave the configuration as it was.
- Framework tests do not reference `samples/`.
- Lessons: "Test assemblies are scanned as apps" (keep test requests private unless a test needs them as commands).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `AppBuilder.Create(["--UserInterface:Width", "80"])`; the test removes the internal `SettingsFilesSource` from `app.Configuration.Sources` (as an app that clears or rearranges the sources would); then sets `app.Configuration["Commandeer:Attach:Enabled"] = "false"` | `app.AddSettingsFile(file)` with `{"UserInterface":{"Width":60}}` | `UserInterface:Width` is `60` (the file is the last source, after the command line, so it wins, as `AddJsonFile` would); `Commandeer:Attach:Enabled` is still `false`; the file's source is the last of `Configuration.Sources` | `AppConfigurationTests.Settings_file_goes_after_the_command_line_when_the_app_removed_the_settings_source` || [x] |
| 2 | as 1, the settings source removed, then `app.Configuration["UserInterface:Title"] = "Code"` | `app.AddSettingsFile(bad)` with invalid JSON | throws `InvalidDataException`; `UserInterface:Title` is still `Code`; `Configuration.Sources` holds no source for the bad file, so a later `app.Configuration["X"] = "y"` and a later good `AddSettingsFile` do not throw | `AppConfigurationTests.Bad_file_refused_on_the_fallback_keeps_values_set_in_code` || [x] |
| 3 | as 1, the settings source removed | `app.AddSettingsFile("missing-f31.json", optional: true)` and `app.AddSettingsFile("missing-f31.json")` | the optional one adds nothing and no error; the required one throws `FileNotFoundException` before any source changes (the existing check), and a value set in code stays | `AppConfigurationTests.Missing_file_on_the_fallback_adds_nothing_or_throws` || [x] |
| 4 | `SettingsFilesProvider.Add` and the fallback in `AddSettingsFile` create a `JsonConfigurationProvider` and, through `ResolveFileProvider`, a `PhysicalFileProvider` per file | read the code | a comment where they are created says they are not disposed because the file is read once with no reload (no watcher, nothing held open), and that turning reload on would need disposing them | by hand (reviewers) || [x] |
| 5 | `CommandeerAppTests.WidthQuery` is public; the scan (`CommandeerServiceCollectionExtensions`) takes `GetExportedTypes()`, so a private record is never a command and `Handler_gets_options_bound_with_Options` could not send `Width()` | read the code | `WidthQuery` stays public and its doc comment says why: the test sends it as a command, which needs a public type, and its private handler is found by every scan of the test assembly, so the other tests need no orphan handler for it (as the lessons allow) | by hand (reviewers); the console tests stay green || [x] |

## Approach

1. `Commandeer.App.Tests/AppConfigurationTests.cs`: add examples 1-3 (red for 2 today: the `catch` calls
   `Configuration.Sources.Remove`, which rebuilds every provider and forgets `UserInterface:Title`). Reach the
   settings source as `app.Configuration.Sources.OfType<SettingsFilesSource>().Single()` (App's internals are visible
   to its tests).
2. `Commandeer.App/AppBuilder.cs`, `AddSettingsFile`'s fallback: read and check the file before any source changes,
   so a bad file throws while `Configuration.Sources` is untouched and the `catch`/`Remove` goes away. One way: load
   a standalone `JsonConfigurationProvider` for the source first (reuse `SettingsFilesProvider`'s private
   `SettingsFile` wrapper, or a small internal helper in `SettingsFiles.cs`), and only then `Configuration.Sources.Add`
   it. Keep `Sources.Add` (it loads only the new provider; it does not rebuild the others).
3. `Commandeer.App/SettingsFiles.cs` and the fallback: the non-disposal comment (example 4).
4. `Commandeer.Console.Tests/CommandeerAppTests.cs`: `WidthQuery`'s doc comment (example 5).
5. Nothing is deleted except the fallback's `try`/`catch`.

## Docs

- `AppBuilder.AddSettingsFile`'s XML docs: say that when the app removed Commandeer's settings source the file goes
  last, after the command line, as `AddJsonFile` would, and that a refused file changes nothing.
- `docs/user-guide/getting-started.md` "Settings and options": one sentence on the same fallback, only if the XML
  docs' wording shows it is public behaviour an app can meet (an app that clears `app.Configuration.Sources`).
- Design D50 (at close): drop "(that fallback has no test)" and record what F31 settled.
- `Commandeer.Console/README.md`, the CQRS doc: no change.

## Manual check

- Smoke script (plan section 8) piped into the booking sample: it still starts and answers as before (it uses the
  normal `AddSettingsFile` path, so nothing should change).
- Read the two comments (examples 4 and 5).

## Notes

- Decided overnight: `WidthQuery` stays public and gets a comment saying why, because the plan row allows "or say why
  it is public", the scan takes only exported types (`CommandeerServiceCollectionExtensions.cs`, `GetExportedTypes`)
  and `docs/lessons.md` keeps test requests private "unless a test needs them as commands".
- Decided overnight: keep values set through the indexer when a bad file is refused on the fallback (fix the code)
  rather than only documenting the loss, because the plan row names that first and getting-started promises that a
  value set in code wins "also when a settings file is added after it".
- Decided overnight: a good file on the fallback goes last and wins over the command line and over values set in code
  before it, because that is what the plan row ("appended after the command line as `AddJsonFile` would") and
  `AppBuilder.Configuration`'s remarks already say for a source added directly.
- Examples approved overnight: they follow the plan row, D50 (P8's settled part) and the slice rules.
- Example 1 passed on its first run: `Sources.Add` already put the file last and kept the indexer values; the test
  pins it. Examples 2 and 3 were red as expected (the `catch`'s `Remove` forgot `UserInterface:Title`; an optional
  missing file added an empty source).
- Decided overnight: a missing optional file on the fallback adds no source at all (example 3's "adds nothing"),
  because the normal path adds nothing for it either.
- Decided overnight: the non-disposal comment sits on the new `SettingsFilesProvider.Read` (which both paths now use
  to read a file) plus a one-line pointer where `AddSettingsFile` creates the source, because the providers are
  created in those two places.
- Decided overnight: getting-started gets the one sentence on the fallback, because `AddSettingsFile`'s XML docs now
  state it as behaviour an app meets when it clears or rearranges `app.Configuration.Sources`.
- Close (overnight): gate green with 0 warnings (Windows; Linux not run by this phase, the slice touches no Linux
  code); the smoke script piped into the booking sample exits 2 as expected and `SmokeScriptTests` passes; no
  `*.json.saved` files. The manual check "read the two comments" was done by the reviewers.
- Fixed at close from the reviewers' notes (wording only): `AddSettingsFile`'s summary says "normally" and points to
  the remarks for the fallback; the `File.Exists` check after `Read` has a comment (false only for a missing optional
  file); `WidthQuery`'s comment says the lesson allows a public request a test sends as a command, not that it goes
  against it; getting-started says outright that a file on the fallback wins over the command line and over values
  set in code before it.
- Reviewer note, still true: `Bad_file_refused_on_the_fallback_keeps_values_set_in_code`'s step
  `app.Configuration["X"] = "y"` proves little, since the indexer setter never rebuilds providers; the
  `Configuration.Sources` count assertion is what pins "no source for the bad file". Left as is (tests are not
  changed at close).
- Owner decides (overnight): on the fallback the file is read twice (`SettingsFilesProvider.Read`, then again when
  `Configuration.Sources.Add` loads the new `JsonConfigurationProvider`); if it is deleted or corrupted between the
  two reads, `Sources.Add` throws after `ConfigurationManager` already listed the source, and the broken source stays
  and fails later changes (what the removed `catch`/`Remove` guarded). Options: (a) accept the race, as now; (b) wrap
  only `Sources.Add` in a `try`/`catch` that removes the source (runs only in the race, and then loses indexer
  values); (c) add the values already read through a `MemoryConfigurationSource`, so there is no second read. Chosen
  for now: (a), because the slice accepted the window and both reviewers rated it non-blocking.
