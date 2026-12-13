# H1 Session API

Status: done (2026-12-13; branch session-and-output)
Plan row: | H1 Session API | Extract `ICommandSession` from `ConsoleLoop`: `ExecuteAsync(line, ct)` returns a `SessionOutcome` (line, request, `Result`, kind: result, help, exit, blank, parse error); `Commands`; `IsClosed`. The loop becomes the console host on top of it; `IConsoleShell` still works through it. | M | – | tests drive the session without any console; the loop tests pass through the console host; smoke script unchanged. |

## Goal

A framework developer (and, from H3, an app developer) can hand a line to a session and get back what
happened as data (kind, request, `Result`), with no console involved; the console prompt loop becomes one
host on top of that session.

## Out of scope

- Output items, renderers and sinks; deleting `IConsoleShell`: **H2**. Here the session returns data and
  the console host still calls the shell to show it.
- A public way for apps to get a session (`app.BuildSessionAsync()`), the session owning and disposing
  the service provider (`IAsyncDisposable`), caller-context sinks and one command at a time: **H3**.
  In H1 the session is built inside `RunAsync` and tests construct it directly (internals are visible to
  `UserInterfaceTest`).
- Ctrl+C and cancelling a running command: **A2**. H1 only passes the token on to the dispatcher.
- Run modes and exit codes taken from outcomes: **A3**.
- Catching handler exceptions in the pipeline: **C3**. Today the dispatcher already turns a handler's
  exception into `Error.Unexpected`; the session guards the rest of the way with the same rules.

## Segment and rules

Segment: **app** (`QuickConsole`). It uses params (`ConsoleCommands`) and cqrs (`IDispatcher`); it stays
the only place they meet.

- The session never reads input and never writes to the console; the console host owns `TextReader`
  input and calls the shell (design D8, D13).
- Handlers return expected failures as a failed `Result`; faults throw (D12). The session reports a
  throw as a failed outcome so one command cannot end the session.
- Bad declarations still fail at startup (`ConsoleCommands` and the F1 handler check run before the
  session is built).
- Framework tests do not reference `samples/`.
- Lesson: `UserInterfaceTest` is scanned as an app by `QuickConsoleAppTests`. Request types in the new
  session tests stay **private**; the session tests pass their types to `ConsoleCommands` directly.

## Examples

Session examples use a real dispatcher (`Dispatcher` with each handler registered by hand) and `ConsoleCommands` built
from private test requests: `Note(text)` succeeds, `Fail()` returns `Error.NotFound`, `Boom()` throws,
`Wait()` records the token it received.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a new session | `"   "` | kind `Blank`, no request, success; not closed | `CommandSessionTests.BlankLine_IsBlank` | [x] |
| 2 | a new session | `"Note(x)"` | kind `Result`, request `Note("x")`, the handler's success value; outcome carries the line | `CommandSessionTests.Command_IsSentAndItsResultReturned` | [x] |
| 3 | a new session | `"Fail()"` | kind `Result`, failed with the handler's `NotFound` error | `CommandSessionTests.HandlerFailure_IsAFailedResult` | [x] |
| 4 | a new session | `"Boom()"` (handler throws) | kind `Result`, failed with `Unexpected` and the exception's message; session still open | `CommandSessionTests.HandlerThatThrows_IsUnexpected_AndSessionGoesOn` | [x] |
| 5 | a new session | `"Nope()"` | kind `ParseError`, no request, `UnknownCommand` | `CommandSessionTests.UnknownCommand_IsAParseError` | [x] |
| 6 | a new session | `"Note x"` | kind `ParseError`, `InvalidFormat` | `CommandSessionTests.MalformedLine_IsAParseError` | [x] |
| 7 | a request whose constructor rejects a value | that line | kind `ParseError`, error code `Validation` (F6), never dispatched | `CommandSessionTests.RejectedArgument_IsAParseError_WithValidationCode` | [x] |
| 8 | a new session | `"Help()"`, also via alias and as `help()` | kind `Help`, request `HelpCommand`, success; nothing dispatched | `CommandSessionTests.Help_IsAnswered_NotDispatched` | [x] |
| 9 | a session | `Commands` | the app's commands by name, then `Help`, then `Exit` | `CommandSessionTests.Commands_ListAppCommandsThenBuiltIns` | [x] |
| 10 | a new session | `"Exit()"` | kind `Exit`, success; `IsClosed` is true | `CommandSessionTests.Exit_ClosesTheSession` | [x] |
| 11 | a closed session | `ExecuteAsync("Note(x)")` | throws `InvalidOperationException`; nothing dispatched | `CommandSessionTests.ClosedSession_RefusesLines` | [x] |
| 12 | a token | `ExecuteAsync("Wait()", token)` | the handler received that token | `CommandSessionTests.Token_ReachesTheHandler` | [x] |
| 13 | the console host and a recording shell | `Note(x)` then `Exit()` then `Note(x)` | the shell is shown `Note(x)` with its result, then exit; the line after `Exit()` is never read | `QuickConsoleAppTests.TypedRequests_AreShownByTheShell_UntilExit` (was `..._AreHandedToTheShell_...`) | [x] |
| 14 | the console host | end of input | the shell shows exit with an empty line (host concern, not a session outcome) | `QuickConsoleAppTests.EndOfInput_Leaves` (unchanged) | [x] |
| 15 | the console host | blank lines | prompt shown again, nothing shown by the shell | `QuickConsoleAppTests.BlankLines_ShowThePromptAgain` (unchanged) | [x] |
| 16 | the console host, a shell whose `ShowResult` throws | `Note(x)`, `Exit()` | the shell shows `Unexpected`, then exit | `QuickConsoleAppTests.ShellThatThrows_DoesNotEndTheSession` (adapted) | [x] |
| 17 | the other loop tests (help, aliases, structs, case, unknown command, startup work, F1 checks) | as today | pass unchanged through the console host | `QuickConsoleAppTests.*` | [x] |
| 18 | the booking app | its shell tests | pass unchanged: the booking shell shows results it is given instead of dispatching | `BookingShellTests.*` | [x] |
| 20 | review fix: the caller cancels the token | `Slow()` with a cancelled token | the cancellation passes through; no outcome | `CommandSessionTests.CallerCancellation_PassesThrough` | [x] |
| 21 | review fix: a handler's own timeout (`TaskCanceledException`, token not cancelled) | `Slow()` | kind `Result`, `Unexpected` with the timeout message: a fault, not a cancellation (same in the dispatcher) | `CommandSessionTests.HandlerTimeout_IsUnexpected_NotACancellation`, `DispatcherTests.CancellationNobodyAskedFor_IsUnexpected` | [x] |
| 22 | review fix: the dispatcher itself throws a wrapped exception | `Note(x)` | `Unexpected` with the outer message, the dispatcher's rule | `CommandSessionTests.DispatcherThatThrows_IsUnexpected_WithTheOuterMessage` | [x] |
| 23 | review fix: a shell's `ShowResult` throws a wrapped exception | `Note(x)`, `Exit()` | the error shows the outer message, as everywhere else; the session goes on | `QuickConsoleAppTests.ShellThatThrows_DoesNotEndTheSession` | [x] |
| 24 | review fix: the session throws | a line, `Exit()` | the host shows `Unexpected` and reads the next line | `QuickConsoleAppTests.SessionThatThrows_DoesNotEndTheHost` | [x] |
| 25 | review fix: an outcome kind the host does not know | a line, `Exit()` | the host shows `Unexpected` instead of nothing | `QuickConsoleAppTests.UnknownOutcomeKind_IsShownAsError` | [x] |
| 26 | review fix: the shell's `ShowExit` throws | `Exit()`, `Note(x)` | the error is shown and the app leaves (`Exit()` succeeded); the next line is not read. Passed at once: it pins down the chosen behaviour | `QuickConsoleAppTests.ShowExitThatThrows_ReportsTheError_AndStillLeaves` | [x] |
| 27 | review fix: a null line | `ExecuteAsync(null)` | `ArgumentNullException`; end of input is the host's business | `CommandSessionTests.NullLine_IsRejected` | [x] |
| 28 | review fix: a caller casts `Commands` to a collection | `Clear()` | `NotSupportedException`; the list is read-only | `CommandSessionTests.Commands_CannotBeChangedByCallers` | [x] |
| 19 | the booking app | smoke script (section 8) | output unchanged | **by hand** | [x] |

## Approach

1. `QuickConsole/ICommandSession.cs` (new, public): `ICommandSession` (`Commands`, `IsClosed`,
   `ExecuteAsync(line, ct)`), `SessionOutcome(Line, OutcomeKind Kind, Request, Result<object> Result)`,
   `OutcomeKind { Result, Help, Exit, Blank, ParseError }`.
2. `QuickConsole/Core/CommandSession.cs` (new, internal): parse, answer `Help`/`Exit`, send the rest
   through `IDispatcher.SendAsync(object, ct)`, catch to `Error.Unexpected`. Takes over
   `CommandsForHelp` ordering from the loop.
3. `QuickConsole/Core/ConsoleLoop.cs` → `QuickConsole/Core/ConsoleHost.cs`: reads lines, shows the
   prompt, handles end of input, calls `session.ExecuteAsync` and maps the outcome to the shell's
   `ShowResult` / `ShowError` / `ShowHelp` / `ShowExit`; still catches a throwing shell. **Deletes**
   `ConsoleLoop`.
4. `QuickConsole/IConsoleShell.cs`: `ExecuteAsync(line, request)` becomes
   `ShowResult(line, request, Result<object> result)`; the shell no longer dispatches. (Whole interface
   goes in H2.)
5. `QuickConsole/QuickConsoleApp.cs`: `RunAsync` builds the session from `ConsoleCommands` and the
   provider's `IDispatcher`, then runs the console host.
6. `samples/BookingApp/ConsoleBookingApp/BookingShell.cs`: `ExecuteAsync` → `ShowResult`; drop the
   `IDispatcher` dependency.
7. Tests: new `UserInterfaceTest/CommandSessionTests.cs`; adapt `RecordingShell` in
   `UserInterfaceTest/QuickConsoleAppTests.cs`.

## Docs

- `QuickConsole/README.md`: the flow diagram (line 18) and the `OrderShell` example (line ~108) show
  `ShowResult` instead of the shell calling `SendAsync`; table row (line 33) mentions the session and
  console host.
- Design doc: 6.1 note that `ICommandSession` exists (internal construction until H3); section 8
  "Current state" moves "session API" from open to done for app.
- CQRS doc: no change.

## Manual check

Smoke script, plan section 8, output unchanged:

```
Help()
Search(H1, 30, SGL)                          -> (<tomorrow> - <+29 days>,2),
Availability(H1, 20270115, SGL)              -> 20270115 - 2
Availa(H1, 20240901-20240903, DBL)           -> three lines, 3 free each
Availability(H1, 2027, SGL)                  -> failed, Parse error with usage
Search(ZZ, 5, SGL)                           -> failed, NotFound: hotel not found
NoSuchCommand()                              -> not found
Serch(H1, 30, SGL)                           -> not found, Did you mean Search? with its usage
Exit()
```

Also: an empty line shows the prompt again; Ctrl+Z / end of input closes as before.

## Notes

- `IAsyncDisposable` on `ICommandSession` (design 6.1) is left out until H3, when the session owns the
  provider.
- A constructor rejection (F6) has code `Validation` but kind `ParseError`: the kind says where it
  failed (before dispatch), the code says why.
- Review (medium) found three nits; the max review then showed that two of those fixes were wrong: letting
  every `OperationCanceledException` through turned a handler's own timeout into a cancellation, and showing
  the innermost exception's message lost informative outer ones (the dispatcher uses the outer). Examples
  20–28 replace them: only the caller's cancellation passes (session and dispatcher), one message rule
  (`ex.Message`) everywhere. The console host still shows a caller's cancellation as `Unexpected`; showing it
  as cancelled is in A2.
- Left for later slices, from the max review: an app's own `IDispatcher` is replaced by `AddQuickCqrs`
  (`AddSingleton`, not `TryAdd`) — pipeline behaviours (C2) are the extension point; a `ShowError` that
  throws still ends the app (as before H1); the design doc's embedding example needs an `IsClosed` check and
  a field-held session (H3); `SessionOutcome` equality compares `Result` by reference (no value equality on
  `Result`).
