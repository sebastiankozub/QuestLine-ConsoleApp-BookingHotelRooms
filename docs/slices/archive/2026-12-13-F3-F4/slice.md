# F3-F4 Case-insensitive names, blank line does not exit

Status: done
Plan rows:

| F3 Case-insensitive names | Command names and aliases match ignoring case; clash checks too. | S | – | tests: `exit()`, `SEARCH(...)`; names differing only by case clash at startup. |
| F4 Blank line does not exit | A blank or whitespace line shows the prompt again; only `Exit()` and end of input leave. | S | – | loop tests; smoke script unchanged. |

Combined into one slice at the user's request. One commit. F2 (configuration in DI) was dropped from
this slice and stays open in the plan.

## Goal

An app user can type command names and aliases in any case, and an accidental blank line no longer ends
the session.

## Out of scope

- Configuration in DI: F2, still open.
- "Did you mean" suggestions for unknown names: F7.
- Help showing names in the case the user typed: help keeps the declared names.

## Segment and rules

Segments: **params** (`CommandRegistry`, F3) and **app** (`ConsoleLoop`, F4). The booking sample changes
one shell test (F4).

- params and cqrs never reference each other.
- Bad declarations fail at startup: names or aliases that differ only by case clash when the registry
  is built.
- The framework never writes to the console.
- Framework tests do not reference `samples/`; test request types that must not become commands are
  private (see `docs/lessons.md`).

## Examples

### F3 Case-insensitive names

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | command `Echo` (alias `Repeat`, configured alias `Say`) | `echo(x)`, `ECHO(x)`, `say(x)`, `REPEAT(x)` | each becomes `EchoQuery("x")` | `ConsoleCommandsTests.Line_OrAlias_BecomesTheRequest` (new cases) | [x] |
| 2 | the app | `help()` then `exit()` | help is shown, then the app leaves | `QuickConsoleAppTests.BuiltIns_MatchIgnoringCase` | [x] |
| 3 | two request types named `Search` and `search` (by attribute) | build the commands | `Two commands are named 'search'.` | `ConsoleCommandsTests.NamesDifferingOnlyByCase_Clash` | [x] |
| 4 | alias `ECHO` on another command while `Echo` exists / alias `go` and `GO` on two commands | build the commands | `Alias 'ECHO' is also the name of a command.` / `Alias 'GO' is used by two commands.` | `ConsoleCommandsTests.AliasesDifferingOnlyByCase_Clash` (cases) | [x] |
| 5 | configured alias keyed by `echo` (command declared as `Echo`) | build, then `say(x)` | the alias is found and works | `ConsoleCommandsTests.ConfiguredAlias_FindsTheCommandIgnoringCase` | [x] |
| 6 | configured alias `ECHO` for `Echo` | build the commands | no error: the alias is the name itself and is ignored | `ConsoleCommandsTests.AliasSameAsItsNameIgnoringCase_IsIgnored` | [x] |

### F4 Blank line does not exit

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 7 | lines `""`, `"   "`, `Note(x)`, end of input | run | `Note` is sent, the prompt is shown 4 times, exit once with `""` at the end of input | `QuickConsoleAppTests.BlankLines_ShowThePromptAgain` | [x] |
| 8 | no lines | run | leaves with `""` (unchanged) | `QuickConsoleAppTests.EndOfInput_Leaves` (existing) | [x] |
| 9 | booking shell: a blank line then `Save()` | run | `Save` runs; only `Exit()` leaves without reading further | `BookingShellTests.BlankLine_KeepsTheSession`; `ExitOrBlankLine_LeavesWithoutReadingFurther` loses its `""` case and becomes `Exit_LeavesWithoutReadingFurther` | [x] |

## Approach

1. `QuickConsole/Commands/CommandRegistry.cs`: both dictionaries use `StringComparer.OrdinalIgnoreCase`;
   the alias-equals-name skip compares ignoring case.
2. `QuickConsole/Core/ConsoleLoop.cs`: `null` leaves; a blank or whitespace line continues.
   `QuickConsole/IConsoleShell.cs`: the `ShowExit` comment no longer mentions blank lines.
3. `UserInterfaceTest/ConsoleCommandsTests.cs`, `UserInterfaceTest/QuickConsoleAppTests.cs`: new tests;
   `RecordingShell` counts prompts.
4. `samples/BookingApp/ConsoleBookingAppTest/BookingShellTests.cs`: example 9.

Deletes: the blank-line exit in `ConsoleLoop`.

## Docs

- `QuickConsole/README.md`: key ideas say names match ignoring case; the blank-line behaviour; "Changed"
  lists both.
- Design doc: 5.1 already says names match ignoring case; 6.1 already says a blank line shows the prompt
  again; section 8 moves "case-insensitive names" and "blank line keeps the session" to Done.
- CQRS doc: no change.

## Manual check

Smoke script (plan section 8), output unchanged. Then by hand, with `DOTNET_ENVIRONMENT=dev`:

```
dotnet run --no-launch-profile -- --hotels hotels.json --bookings bookings.json
```

```
                                  (blank line)   -> prompt again, app keeps running
search(H1, 30, SGL)               -> same output as Search(H1, 30, SGL)
availa(H1, 20270115, SGL)         -> alias works in lower case
EXIT()                            -> leaves
```

## Notes

- Examples 2–5 passed when first written: the case-insensitive comparers from example 1 already covered
  them. Checked by putting case-sensitive comparers back: all five failed.
- The manual check (blank line at an interactive prompt) was confirmed by the user.
- Review (low): no findings.
