# F6-F7 Constructor rejection is validation, "did you mean"

Status: done
Plan rows:

| F6 Constructor rejection is validation | An `ArgumentException` thrown by a request's constructor becomes `Error.Validation`; anything else stays `Unexpected`. | S | – | tests for both. |
| F7 "Did you mean" | Unknown command reports the name, not the whole line, and suggests the closest name or alias by edit distance, with its usage. | S | – | tests: typo, no close match. |

Combined into one slice at the user's request. One commit.

## Goal

An app user who types a value the request rejects gets a validation error naming the parameter and the
usage, not an "unexpected" error; one who mistypes a command name is told which command they probably
meant and how to call it.

## Out of scope

- Per-field error details (`ErrorDetail`): C1. F6's parameter goes into the message for now; C4 moves it
  into a detail.
- Validation rules outside the constructor: FluentValidation in C4.
- Suggestions by prefix (`Avail` for `Availability`) or for parameter names: not planned.
- Suggesting a command when the line is malformed (`Serch(H1`): it stays an `InvalidFormat` error.

## Segment and rules

Segment: **params** (`ConsoleCommands`, `ArgumentBinder`, `CommandRegistry`). The booking sample changes
one shell test (F7's message).

- params and cqrs never reference each other.
- Handlers' failures are values; this slice only changes how params reports a line it cannot turn into a
  request.
- The framework never writes to the console: the suggestion is part of the error message, and the shell
  shows it.
- Framework tests do not reference `samples/`; test request types are private.

## Examples

### F6 Constructor rejection is validation

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `PickyCommand(int Value)` throws `ArgumentOutOfRangeException(nameof(Value))` for 0 | parse `Picky(0)` | `Validation`: `'value': Specified argument was out of the range of valid values. Usage: Picky(value)`; the `(Parameter 'Value')` suffix is dropped | `ConsoleCommandsTests.ValueRejectedByTheRequest_IsAValidationError` (replaces `ValueRejectedByTheRequest_IsAFailure_NotAnException`) | [x] |
| 2 | a constructor throwing `ArgumentException("must be a weekday")` without a parameter name | parse it | `Validation`: `must be a weekday Usage: ...` | `ConsoleCommandsTests.ArgumentExceptionWithoutParameter_IsAValidationError` | [x] |
| 3 | a constructor throwing `InvalidOperationException("boom")` | parse it | `Unexpected`: `boom` (unchanged) | `ConsoleCommandsTests.OtherConstructorException_StaysUnexpected` | [x] |

### F7 "Did you mean"

Close means: edit distance (ignoring case, a swap of two neighbouring letters counts as one edit) at most
2 and less than half the typed name's length. Ties go to the alphabetically first name.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 4 | commands `Echo`, `Done`, `Picky` | parse `Eho(x)` | `UnknownCommand`: `Command 'Eho' not found. Did you mean Echo? Usage: Echo(value)` | `ConsoleCommandsTests.UnknownCommand_SuggestsTheClosestName` (replaces `UnknownCommand_FailsAndNamesTheLine`) | [x] |
| 5 | the same | parse `ECOH(x)` | suggests `Echo` with `Usage: Echo(value)`: case is ignored, the swap counts as one edit | `ConsoleCommandsTests.UnknownCommand_SuggestsTheClosestName` (case) | [x] |
| 6 | alias `Repeat` of `Echo` | parse `Repaet(x)` | `Did you mean Repeat? Usage: Echo(value)` | `ConsoleCommandsTests.UnknownCommand_SuggestsAnAlias` | [x] |
| 7 | the same commands | parse `NoSuchCommand()` / `X()` / `Nope()` | `Command 'NoSuchCommand' not found.` / `Command 'X' not found.` / `Command 'Nope' not found.` (2 edits from `Done`, too far for 4 letters), no suggestion | `ConsoleCommandsTests.UnknownCommand_WithoutCloseName_OnlyNamesIt` (cases) | [x] |
| 8 | commands `Pick` and `Pack`, both at distance 1 from `Puck` | parse `Puck()` | `Did you mean Pack?` (alphabetically first) | `ConsoleCommandsTests.UnknownCommand_Tie_SuggestsTheFirstByName` | [x] |
| 9 | booking shell | `Nope()` / `Serch(H1, 30, SGL)` | `Command 'Nope' not found. Try Help() ...` / `... Did you mean Search? Usage: Search(hotelId, daysAhead, roomType) Try Help() ...` | `BookingShellTests.LineThatIsNoCommand_PointsToHelp` (updated and new case) | [x] |
| 10 | the running sample | type `Serch(H1, 30, SGL)` and `Availa(H1, 2027, SGL)` misspelt as `Avaia(H1, 2027, SGL)` | the suggestions are shown | by hand | [x] |

## Approach

1. `QuickConsole/ConsoleCommands.cs`: the catch turns an `ArgumentException` (and subclasses) into
   `Error.Validation` with the parameter's display name and the usage; anything else stays
   `Unexpected`. The unknown-command error names the command and adds the suggestion.
2. `QuickConsole/Commands/CommandRegistry.cs`: `Suggest(name)` over names and aliases, with the edit
   distance, ignoring case.
3. `UserInterfaceTest/ConsoleCommandsTests.cs`: examples 1–8; private request types for 2, 3 and 8.
4. `samples/BookingApp/ConsoleBookingAppTest/BookingShellTests.cs`: example 9.

Deletes: the `Unexpected` mapping for argument exceptions; the line-in-brackets message
`Command ['<line>'] not found.`.

## Docs

- `QuickConsole/README.md`: error codes section says constructor rejections are `Validation` and unknown
  names get a suggestion; "Changed" lists both.
- Design doc: 5.1 already describes both; section 8 moves "did you mean" to Done.
- CQRS doc: no change.

## Manual check

Smoke script (plan section 8): `NoSuchCommand()` now shows `Command 'NoSuchCommand' not found. Try Help()
...`; everything else unchanged. Then example 10.

## Notes

- Examples 2, 3 and 9 passed when first written: the code for examples 1 and 4–8 already covered them;
  before the slice, 2 and 9 would have failed.
- Review (low): an `ArgumentException` with an empty parameter name crashed the message builder; fixed
  with a test (`ArgumentExceptionWithEmptyParameterName_IsAValidationError`).
- Smoke script and the typo lines (`Serch`, `Avaia`) checked by piping them into the sample; the user
  confirmed by hand.
