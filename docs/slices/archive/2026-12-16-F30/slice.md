# F30 Logging setup review leftovers

Status: done
Plan row: | F30 Logging setup review leftovers | Findings from the A5 review (2026-12-16), in Console. A bad `Logging:LogLevel` value also stops a `-p` run (`RunOrProcessAsync` builds its session through the same `StartAsync`), which the docs now say, but no test covers it: add one in `Commandeer.Cmd.Tests`. `LoggingConfiguration.Parse` trims the value before matching, but its message quotes the untrimmed value: quote what was matched, or the value as written on purpose. Owner decides: `LoggingConfiguration` rejects numeric levels ("2"), which .NET's own `LoggerFilterConfigureOptions` accepts through `Enum.TryParse`, so a config.json copied from a generic-host app that uses numbers fails at startup (D45 chose names only). Decided by the owner (2026-12-16): keep names only, so a numeric level such as "2" stays a startup failure; F30 changes no parsing, and only pins this with a test and says so in the docs. | S | A5 | tests: a `-p` run with a bad level exits with the startup failure before `OnStart`; the message's quoted value; the numeric-level decision recorded in D45 and pinned by a test. |

## Goal

A console app's developer whose `Logging:LogLevel` holds a bad value sees the same startup failure in a `-p` run as
at the prompt, with a message that quotes the value Commandeer compared, and the guide tells them that numeric
levels such as "2" (which a generic host accepts) are refused on purpose.

## Out of scope

- Accepting numeric levels, or any other change to what `LoggingConfiguration` accepts: the owner kept names only
  (2026-12-16, plan row).
- Taking `Microsoft.Extensions.Logging.Configuration` or reading provider sections (`Logging:Console:...`): D45
  stays as it is.
- A generic host's logging (Asp): the host reads its own configuration with .NET's rules; nothing changes there.
- Catching the startup failure inside `RunOrProcessAsync` and turning it into an exit code: it throws, as
  `RunAsync` does, and the app's `Main` prints it (getting-started.md, "What fails at startup").

## Segment and rules

Segment app (`Commandeer.Console`, `Commandeer.Cmd` tests), plus the user guide and the design doc. Rules: bad
declarations fail at startup, not when typed, and before `OnStart`; persistence and display stay in the app, the
framework writes nothing to the console on a startup failure; internal types stay internal and sealed with `///`
docs; framework tests do not reference `samples/`; when public behaviour changes, the user guide changes in the
same slice.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a console app with an output and an `OnStart` action, `Logging:LogLevel:Default` = "Loud" in `app.Configuration`, arguments `-p "Note(x)"` | `RunOrProcessAsync` runs | it throws `InvalidOperationException` "Logging:LogLevel:Default is 'Loud', which is not a log level (Trace, Debug, Information, Warning, Error, Critical, None)."; `OnStart` did not run; the output got no outcome; nothing was written on the console or the error writer | `ProcessRunTests.BadLogLevel_FailsAtStartupBeforeOnStart` | [x] |
| 2 | the same app with `-p "Note(x)" --output json` | `RunOrProcessAsync` runs | the same exception and message; stdout (the console) stays empty, so a JSON consumer reads no line | `ProcessRunTests.BadLogLevel_FailsAtStartupBeforeOnStart` (a second case) | [x] |
| 3 | `Logging:LogLevel:Default` = " Loud " (spaces around it) | the app is built (`RunAsync`) | the message quotes the trimmed value: "Logging:LogLevel:Default is 'Loud', which is not a log level (...)." | `CommandeerAppLoggingTests.Unknown_level_message_quotes_the_trimmed_value` | [x] |
| 4 | `Logging:LogLevel:Default` = " Warning " | the app runs `Note(x)` and `MissingHotel()` | the value is read as Warning: one line, the `NotFound` one (pins the trim that row 3's message follows) | `CommandeerAppLoggingTests.Level_with_spaces_around_it_is_read` | [x] |
| 5 | `Logging:LogLevel:Default` = "2" (and, as a second case, a category key with "4") | the app is built (`RunAsync`, and `BuildSessionAsync`) | `InvalidOperationException` "Logging:LogLevel:Default is '2', which is not a log level (...)." (the category's path in the other case); no `OnStart` action ran | `CommandeerAppLoggingTests.Numeric_level_fails_at_startup` | [x] |
| 6 | the user guide and the design doc | read | getting-started.md ("Logging" and "What fails at startup") says levels are names only and that a number such as "2", which a generic host accepts, stops the app at startup; D45 records the owner's decision (2026-12-16) to keep names only | by hand (grep) | [x] |

## Approach

1. `Commandeer.Cmd.Tests/ProcessRunTests.cs`: rows 1 and 2 (`[TestCase]` over the two argument lists), using the
   class's `CreateApp`, `_sink`, `_console`, `_error` and `Run(app)`; the configuration through
   `app.Configuration.AddInMemoryCollection(...)`.
2. `Commandeer.Console.Tests/CommandeerAppLoggingTests.cs`: rows 3, 4 and 5, next to
   `Unknown_level_fails_at_startup`.
3. `Commandeer.Console/Core/LoggingConfiguration.cs`: `Parse` quotes the trimmed `value` in its message (row 3);
   update its `///` summary to say the value is trimmed and that numbers are refused on purpose (owner, D45). No
   other change to parsing.
4. `docs/user-guide/getting-started.md`: the "Logging" paragraph and the "What fails at startup" bullet (row 6).
5. `docs/commandeer-framework-design.md`: D45's text gets the owner's decision on numbers (row 6), at close or here.

Nothing is deleted.

## Docs

- User guide: getting-started.md (above). hosting.md and dispatcher-only.md need no change (a host reads its own
  configuration).
- Design doc: D45 (numbers refused, decided by the owner 2026-12-16; the message quotes the trimmed value); the
  app row's "logging setup (A5, D45)" part may add F30 at close.
- `Commandeer.Console/README.md`: status line for F30 at close, if it lists the review leftovers.

## Manual check

- Smoke script (plan section 8) piped into the booking sample: every reply as before (its config.json level is
  the name Warning).
- Optional: run the booking sample with `-p "Help()"` after setting `Logging:LogLevel:Default` to "2" in a copy of
  its config.json, see the startup message and a non-zero exit from its `Main`; put the file back.

## Notes

- Decided overnight: the message quotes the trimmed value (what was matched), not the value as written, because
  the plan row names that option first and the comparison was made on the trimmed text; padding is not what made
  the value wrong.
- Decided by the owner (2026-12-16, plan row): numeric levels stay a startup failure; F30 changes no parsing.
- Decided overnight: a `-p` run's startup failure is pinned as the exception `RunOrProcessAsync` throws (no exit
  code, nothing written by the framework), because `RunOrProcessAsync`'s `///` docs and getting-started.md
  ("What fails at startup") already say it throws as `RunAsync` does.
- Implemented: rows 1, 2, 4 and 5 passed at once (they pin behaviour that already existed); row 3 was red on
  "' Loud '" and is green after `Parse` quotes the trimmed value. Row 6 checked by grep in getting-started.md and D45.
- Smoke script (plan section 8): same outcomes as before, exit 2, no `*.json.saved` left. The optional check ran too:
  with "2" in a copy of the booking sample's config.json, `-p "Help()"` printed "Application failed:
  Logging:LogLevel:Default is '2', which is not a log level (...)." and exited 1; the file was put back.
- Closed overnight (2026-12-16): `dotnet build` 0 warnings; `dotnet test` green (Cqrs.Abstractions 28, Architecture 22,
  WeatherSample 31, WeatherDesktop 20, BookingApp 4, Console 276, Asp 55, ConsoleBookingApp 89, WeatherWeb 33, Cmd 303);
  the smoke script by hand exits 2 as expected, no `*.json.saved` left. With F30, every M5 slice is done.
- Review note: row 2 now reads `-p "Note(x)" --output json`, the order its test case uses and the rest of
  `ProcessRunTests` uses; `-p --output json "Note(x)"` reaches the same startup failure, so no third case was added.
- Review note: a value made only of spaces ("   ") now gives "... is '', which is not a log level (...)": accurate
  but a little odd; no test pins it (optional for the owner).
- Review note: in `Numeric_level_fails_at_startup` the `started` counter is shared by the `RunAsync` app and the
  `BuildSessionAsync` app, so its Zero check covers both; the embedded half mainly pins the message.
- Review note: rows 1, 2, 4 and 5 pin behaviour that already existed; only row 3 needed a code change. No test was
  weakened to pass. The guide's "Logging" paragraph was reflowed at close.
