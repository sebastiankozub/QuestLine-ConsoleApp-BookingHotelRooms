# S4 Polished console output

Status: done (2026-12-14)
Plan row: | S4 Polished console output | `BookingTextFormatter` (from H2a) gets one consistent layout: the banner once at startup instead of before every prompt, one success and one failure layout, aligned columns for `Hotels`, `RoomTypes` and `Bookings`, help with usage and aliases. `Search` takes "tomorrow" from the local date, not `DateTime.UtcNow` (shortly after local midnight it starts on today, seen in N1). Fix the spelling in messages and type names (`succesfully`, `RoomAvaialabilityServiceResult`, `BookingAppIdentifierLenght`, `ConstrainedLenghtStringConverter`). | M | H2a | formatter tests per value shape; the smoke script's expected output is updated in the same commit. |

## Goal

A user of the booking console sees the banner once, then one short line or an aligned table per command,
the same way for every command (`✓` for success, `✗` with the error for failure, as in
[MVP samples 1.3–1.4](../../commandeer-mvp-samples.md#13-its-own-text)), and help that shows each command's usage
and alias.

## Out of scope

- Hotel California, a second console sample next to this one (`Book` with no way to cancel, the background service
  that extends stays, docker compose): **S4b**. The booking sample keeps its names.
- `Book(...)` itself and the `B-0042` line of MVP 1.4: S4b (simple version), then S1 (store port and event).
- Live views that redraw the console (`Watch`, `Tail`, the hotel's own `Lobby()` view): A12 and S4c (optional, M11).
- Colours, history and Tab completion: S5. The prompt already came from `config.json`; S4 only changes its text.
- Aliases in the framework's `CommandInfo`: the formatter gets them from the app's own `UserInterfaceOptions`.
  Framework help with aliases would be a console-layer slice, and none is planned.
- A reusable table or plain-text formatter in the framework: A7. The table helper stays in the sample.
- Removing `TestCommand` and `QueryAutoAdded`: S1.
- Startup records and `IOptions<T>` wiring from MVP 1.1: N2, P2, P8.

## Segment and rules

Sample only (`samples/BookingApp`): no framework project changes.

- Persistence and display stay in the app; the framework never writes to the console itself. The banner is
  written by the app (`OnStart`), not by the host.
- Handlers return expected failures as a failed `Result` and let faults throw (D12). Layout changes only in
  the formatter.
- Framework tests do not reference `samples/`.
- Renames keep the bytes they don't change (lessons: Python with `newline=''` and `encoding='utf-8'`, never `sed -i`).
  Check that `✓`/`✗` were written as characters in C#, and check the bytes (lessons: unicode escapes).

## Examples

All in `samples/BookingApp/ConsoleBookingAppTest`. The `Run` helper uses the same wiring as `Main` (see Approach 2).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | rows `["H1","Hotel California","6"]`, `["H22","Ritz","12"]` | `TextTable.Of` | each column padded to its widest cell, two spaces between columns, no trailing spaces; no rows gives an empty string | `TextTableTests.Of_PadsColumnsToTheWidestCell`, `TextTableTests.Of_NoRows_IsEmpty` | [x] |
| 2 | two hotels / room types / bookings in the fake data (one booking without a rate) | `Hotels()`, `RoomTypes(H1)`, `Bookings(H1)` | `✓` line, then an aligned table: hotels `Id Name Rooms Types`; room types `Code Description Rooms Amenities Features`; bookings `Arrival Departure Type Rate` with an empty rate cell | `BookingTextFormatterTests.Lists_AreAlignedTables` (one case per query) | [x] |
| 3 | a query whose list is empty | `Bookings(H1)` with no bookings | `✓ none` | `BookingTextFormatterTests.EmptyList_SaysNone` | [x] |
| 4 | availability 2 then 0 | `Availa(H1, 20270115-20270116, DBL)` | `20270115  2` and `20270116  0`, one per line, after `✓` | `BookingTextFormatterTests.AliasedAvailability_PrintsOneLinePerDay` | [x] |
| 5 | periods 3, 3, 0, 0, 1 | `Search(H1, 5, SGL)` | the periods text is unchanged: `(20270101 - 20270102,3),`, a blank line, `(20270105,1),` | `BookingTextFormatterTests.Search_PrintsAggregatedPeriodsAndGaps` | [x] |
| 6 | a command returning `Unit`, and `Save()` | `AddRoom(H1, 104, SGL)`, `Save()` | `✓` and `✓ Saved`; `succesfully` appears nowhere | `BookingTextFormatterTests.Commands_PrintCheckMark` | [x] |
| 7 | a validation failure with two field details | a failing line | `✗ [Validation] message`, then each detail on its own line indented two spaces; the session goes on | `BookingTextFormatterTests.Failure_IsCrossWithCodeAndDetails` | [x] |
| 8 | an unknown command, a misspelled one, a malformed line | `NoSuchCommand()`, `Serch(H1, 30, SGL)`, `Search(H1` | `✗` with the framework's message (with "Did you mean Search?" and the usage for the misspelling), then `Try Help().` | `BookingTextFormatterTests.LineThatIsNoCommand_PointsToHelp` | [x] |
| 9 | aliases `Availability → Availa` | `Help()` | a table of usage and alias per command, sorted, built-ins last: `Availability(hotelId, yyyyMMdd \| yyyyMMdd-yyyyMMdd, roomType)  Availa` | `BookingTextFormatterTests.Help_ShowsUsageAndAliases` | [x] |
| 10 | a normal exit, and an exit whose output write fails | `Exit()` | nothing is printed for a normal exit; a failed exit prints `✗` with the error | `BookingTextFormatterTests.Exit_PrintsNothing`, `BookingTextFormatterTests.FailedExit_PrintsCross` | [x] |
| 11 | three lines typed | the session runs | the banner appears exactly once, before the first prompt; the prompt is `booking> ` | `BookingTextFormatterTests.Banner_IsWrittenOnceAtStartup` | [x] |
| 12 | local time 2027-01-10 00:30 in UTC+2 (UTC is still 2027-01-09) | `Search(H1, 3, SGL)` | the service is asked for 2027-01-11 to 2027-01-13 | `BookingHandlersTests.Search_StartsTomorrowInLocalTime` | [x] |

## Approach

1. Spelling, with a byte-keeping script, one rename per commit step and a build after each:
   `RoomAvaialabilityServiceResult` → `RoomAvailabilityServiceResult` (`BookingApp/Service/RoomAvailabilityService.cs`
   and its users), `BookingAppIdentifierLenght` → `BookingAppIdentifierLength` and
   `ConstrainedLenghtStringConverter` → `ConstrainedLengthStringConverter` (`BookingUtils/FrameworkExtensions/`,
   files renamed with `git mv`). Grep the sample for other misspellings in messages.
2. `ConsoleBookingApp/BookingConsole.cs` (new, internal static): `Configure(CommandeerApp app, UserInterfaceOptions ui)`
   sets aliases, the prompt `booking> `, the banner write in `OnStart`, and `AddTextOutput` with
   `new BookingTextFormatter(ui.CommandsAliases)`. `ConsoleBookingAppEntry.Main` and the test `Run` helper both call it,
   so example 11 tests the real wiring. `Main` sets `Console.OutputEncoding = UTF8` so `✓`/`✗` show on Windows.
3. `ConsoleBookingApp/TextTable.cs` (new, internal): `Of(IEnumerable<IReadOnlyList<string>> rows)` (example 1).
4. `ConsoleBookingApp/BookingTextFormatter.cs`: rewrite `Format` to the MVP 1.3 shape (examples 2–10). The banner
   stays a public constant but is no longer part of the prompt. Delete `Success`, the `Command: [...]`/`Command result:`
   header and the old `Failure` text.
5. `ConsoleBookingApp/Handlers/Search.cs`: take `TimeProvider` (registered as `TimeProvider.System` in `Configure`)
   and use `GetLocalNow()` (example 12). A small fake `TimeProvider` goes in `ConsoleBookingAppTest/Fakes.cs`.
6. `ConsoleBookingAppTest/BookingTextFormatterTests.cs`: update the existing tests to the new layout, add the new ones.
7. Smoke script (plan section 8): update the expected output to the new layout.

Deletes: the per-prompt banner, the `executed succesfully` / `Command result:` / `Failed to execute given command`
texts, and the `Success`/`Failure` helpers that built them.

## Docs

- `samples/BookingApp/README.md`: sample output in the new layout.
- `docs/commandeer-implementation-plan.md`: section 8 expected output; tick S4 at close (slice-close). The S4b row
  and checklist entry are added with this slice.
- `docs/commandeer-mvp-samples.md` 1.3: the formatter sketch matches the code (help with aliases, `✓ none`).
- `Commandeer.Console/README.md`, the design doc and the CQRS doc: no change (no framework behaviour changes).
- `docs/user-guide`: no change. Check that the output pages do not quote the old booking text.

## Manual check

Run the plan's section 8 commands. Expected after S4:

```
Help()                                       -> table of usage and aliases, Availa next to Availability
Search(H1, 30, SGL)                          -> ✓ then (<local tomorrow> - <+29 days>,2),
Availability(H1, 20270115, SGL)              -> ✓ then 20270115  2
Availa(H1, 20240901-20240903, DBL)           -> ✓ then three lines, 3 free each
Availability(H1, 2027, SGL)                  -> ✗ [Parse] not a valid date or date range, with usage
Search(ZZ, 5, SGL)                           -> ✗ [NotFound] Hotel with given id ZZ not found
NoSuchCommand()                              -> ✗ not found, Try Help().
Serch(H1, 30, SGL)                           -> ✗ Did you mean Search? with its usage
Hotels()                                     -> ✓ then an aligned table
Exit()                                       -> nothing, the app closes
```

Also check by hand: the banner shows once in Windows Terminal and in the old console host, and `✓`/`✗` are not `?`.
After local midnight, `Search` starts on the local tomorrow.

## Notes

- Implementation: the prompt stays in `config.json` (`booking> `) instead of moving into code, because it was already
  configured there. `TimeProvider.System` is registered in `Main` with the domain services, not in `Configure`
  (it isn't about the console's look); the test `Run` helper registers it too.
- Examples approved by the user on 2026-12-14. Branch: `feature/s4-hotel-california` (S4 and S4b, one commit each).

- Decided with the user (2026-12-14): the Hotel California work is the separate slice S4b, after S4, on the same
  branch. S4b (changed the same day: a new sample, not a rename; the booking sample stays):
  `samples/HotelCalifornia` with `HotelCalifornia.Console` and its tests, a simple `Book` with no cancel
  or checkout, a background service that keeps extending stays, and docker compose. `Exit()` still works (no
  framework change), and stopping the compose project is the only way to stop the stays from growing.
- Closed on 2026-12-14 at the user's request with the manual checks unconfirmed: `✓`/`✗` in Windows Terminal and the
  old console host, the banner once with the launch profile, and `Search` after local midnight (covered by
  `Search_StartsTomorrowInLocalTime` with a fixed time). The smoke script was run piped and matched.
- Review (medium, 2026-12-14): five minor findings, none blocking, moved to the fixes track as F10.
- The layout follows MVP 1.3 (`✓`/`✗`) instead of keeping the old wording. The Search periods text is kept
  as it is, because it is the original task's format.
