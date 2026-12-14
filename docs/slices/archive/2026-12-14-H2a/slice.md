# H2a Output sinks and text output

Status: done
Plan row: | H2a Output sinks and text output | The end of the flow stays the C# object: the session passes each `SessionOutcome` (line, kind, request, `Result<object>` with the handler's value) to every attached `IOutputSink`, in the order attached. Text is one choice: `TextSink(TextWriter, IOutputFormatter)` writes what a formatter makes of the outcome. `app.AddOutput(sink)`, `app.AddTextOutput(writer, formatter)`; several at once. Human-readable text is the app's choice: it injects its own formatter (or, from A7, the built-in plain-text one). Help's value is the command list; `CloseAsync()` sends the exit outcome at end of input. A throwing sink gets an `Unexpected` outcome for that line; the other sinks and the session go on. `IConsoleShell` is deleted: the booking shell becomes the sample's own `BookingTextFormatter`, injected with `app.AddTextOutput`, its header and prompt a console-host option (`app.Console.Prompt`). Until H2b, a console app with no output attached fails at startup with a message naming `AddTextOutput`. Split from H2 (2026-12-14), so S4, H3 and X1 can start before the JSON standard. | M | H1 | tests: two sinks see the same outcomes in order; a throwing sink; help and exit outcomes; no output attached fails at startup; booking output unchanged in the smoke script. |

## Goal

An app developer attaches any number of outputs (`app.AddOutput(sink)`, `app.AddTextOutput(writer, formatter)`)
and gets every outcome as the handler's C# object, in each of them, instead of implementing `IConsoleShell`;
the booking console looks exactly as before, now through its own `BookingTextFormatter`.

## Out of scope

* `JsonFormatter`, `app.AddJsonOutput(writer)` and JSON as the default when no output is attached: **H2b**.
  Until then an app with no output fails at startup.
* The built-in `PlainTextFormatter` and `IValueFormatter<T>`: **A7**.
* A new look for the booking console (banner once, aligned columns, spelling fixes, local "tomorrow"):
  **S4**. H2a keeps its text byte for byte, typos and the banner before every prompt included.
* Sessions from any `IServiceProvider`, `app.BuildSessionAsync()`, `app.AddEventOutput()`, sinks on the
  caller's `SynchronizationContext`, one command at a time: **H3**. H2a only promises that the session awaits
  sinks without `ConfigureAwait(false)`.
* `Help(Name)` with one `CommandInfo` as its value: **A1**.
* Sinks resolved from DI, or formatters that take services: **H3** (sinks are instances here).
* A recording sink and transcripts for tests as a package: **X1**.
* Exit codes from outcomes: **A3**.

## Segment and rules

* **app** (`Commandeer.Console`): `ICommandSession`, `CommandSession`, `ConsoleHost`, `CommandeerApp`, new
  `IOutputSink`, `IOutputFormatter`, `TextSink`, console-host options. The **sample** moves its shell to a
  formatter. Nothing in cqrs or params changes.
* params and cqrs never reference each other; app is the only place they meet: unchanged.
* The framework never writes to the console itself: output goes only to sinks the app attached, and the
  prompt only to the writer the app configured (see Notes, decision 2).
* Bad declarations fail at startup: no output attached is a startup failure, before `OnStart` runs.
* Handlers return expected failures as a failed `Result` (D12): a throwing *sink* is a fault and becomes
  `Unexpected`, with the same message rule as the session (the exception's own message).
* Framework tests do not reference `samples/`.
* Lesson "Read the layer below before adding a guard": the session already turns dispatcher faults into
  outcomes, so the console host stops catching (decision 1).

## Examples

Session examples use a `RecordingSink` (private to the test class) and the existing test handlers.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a session with sinks A then B | `Note(x)`, `Nope()`, `Fail()` | A and B each get three outcomes (result, parse error, failed result), equal to what `ExecuteAsync` returned, in line order; for each line A before B | `CommandSessionTests.Sinks_GetEveryOutcome_InTheOrderAttached` | [x] |
| 2 | a session with a sink | `""` and `"   "` | `ExecuteAsync` returns kind Blank; the sink gets nothing | `CommandSessionTests.BlankLine_GoesToNoSink` | [x] |
| 3 | a session with a sink | `Help()` (and an alias of it) | kind Help; `Result.Value` is the same list as `Commands`; the sink gets that outcome | `CommandSessionTests.Help_ValueIsTheCommandList` | [x] |
| 4 | an open session with a sink | `CloseAsync()` twice | the sink gets one outcome `("", Exit, null, Success(Unit))`; `IsClosed`; `ExecuteAsync` then throws as after `Exit()` | `CommandSessionTests.CloseAsync_SendsOneExitOutcome` | [x] |
| 5 | a session with a sink, after `Exit()` | `CloseAsync()` | nothing more reaches the sink (one exit outcome, line `Exit()`) | `CommandSessionTests.CloseAsync_AfterExit_SendsNothing` | [x] |
| 6 | sinks A (throws `"disk full"` once) then B | `Note(x)`, then `Note(y)` | A gets the `Note(x)` outcome, then the same line, kind and request with `Unexpected("disk full")`; B and the caller get the original; `Note(y)` reaches both normally | `CommandSessionTests.ThrowingSink_GetsUnexpected_OthersGoOn` | [x] |
| 7 | a sink that always throws, then B | `Note(x)` | the second throw is swallowed; B gets the outcome; `ExecuteAsync` returns it | `CommandSessionTests.SinkThatAlwaysThrows_DoesNotStopTheSession` | [x] |
| 8 | `TextSink(writer, formatter)` whose formatter returns `"a" + NewLine + "b"`, then `""` | two outcomes | the writer holds `"a" + NewLine + "b" + NewLine` once: empty text writes nothing; the formatter saw each outcome | `TextSinkTests.WritesTheFormattersText_AsLines` | [x] |
| 9 | an app with no output attached | `RunAsync(assembly)` | `InvalidOperationException` whose message names `AddTextOutput`; `OnStart` actions have not run | `CommandeerAppTests.NoOutputAttached_StopsRunAsync` | [x] |
| 10 | an app with `AddOutput(recording)` and `AddTextOutput(writer, formatter)`, `app.Console.Prompt = "> "` | input `Note()`, blank line, end of input | recording gets the `Note()` outcome then `("", Exit, …)`; writer has the formatter's text for both; the console output has `"> "` three times (before each read) | `CommandeerAppTests.Outputs_SeeEveryLine_UntilEndOfInput` | [x] |
| 11 | the same app | input `Exit()`, `Note()` | one exit outcome with line `Exit()`; `Note()` is never read | `CommandeerAppTests.Exit_GivesOneExitOutcome` | [x] |
| 12 | the booking app with `AddTextOutput(output, new BookingTextFormatter())` | each line of today's `BookingShellTests` | the same expected text as today, unchanged (search periods, availability, `Saved`, failures with code, "Try Help()", hotel lists, help with built-ins last, exit) | `BookingTextFormatterTests.*` (renamed from `BookingShellTests`, assertions unchanged) | [x] |
| 13 | the booking app, started from the launch profile | the smoke script (plan section 8) | the same output as before, banner and prompt included | by hand | [x] |

Existing tests that go: `CommandeerAppTests.SessionThatThrows_DoesNotEndTheHost`,
`UnknownOutcomeKind_IsShownAsError`, `ShellThatThrows_DoesNotEndTheSession` and
`ShowExitThatThrows_ReportsTheError_AndStillLeaves` (the host no longer shows or catches; 6, 7 and 10 cover
sinks). The other `CommandeerAppTests` move from `RecordingShell` to a recording sink with the same assertions.

## Approach

1. `Commandeer.Console/IOutputSink.cs` (new): `IOutputSink { ValueTask WriteAsync(SessionOutcome, CancellationToken) }`
   and `IOutputFormatter { string Format(SessionOutcome) }`, public, with XML docs.
2. `Commandeer.Console/TextSink.cs` (new, public sealed): `WriteLineAsync` of the formatter's text, nothing
   for empty text, then `FlushAsync` (a file writer shows each line at once).
3. `Commandeer.Console/ICommandSession.cs`: `CloseAsync(CancellationToken)`; docs say sinks get every outcome
   but blank ones; `OutcomeKind` docs drop `IConsoleShell`, `Help` says its value is the command list.
4. `Commandeer.Console/Core/CommandSession.cs`: takes `IReadOnlyList<IOutputSink>`; Help's value is
   `Commands`; delivers each non-blank outcome in order, a throwing sink gets the `Unexpected` copy (a second
   throw is swallowed); `CloseAsync`. Caller cancellation still passes through.
5. `Commandeer.Console/ConsoleHostOptions.cs` (new, public sealed): `Prompt` (default empty: nothing
   written) and `Output` (default `System.Console.Out`), the writer the prompt goes to.
6. `Commandeer.Console/Core/ConsoleHost.cs`: input, session, options; writes the prompt, reads, calls
   `ExecuteAsync`, and `CloseAsync` at end of input. No `Show` switch, no catch.
7. `Commandeer.Console/CommandeerApp.cs`: `AddOutput`, `AddTextOutput`, `Console` (the options);
   `RunAsync<TShell>` becomes `RunAsync(params Assembly[])`, defaulting to the entry assembly; the startup
   check for "no output attached", before handlers are checked and before `OnStart`.
8. `Commandeer.Console/ConsoleCommands.cs`: the doc comment that points to `IConsoleShell.ShowHelp`.
9. Tests: `CommandSessionTests` (1–7), new `TextSinkTests` (8), `CommandeerAppTests` (9–11, shell → sink).
10. Sample: `BookingShell.cs` → `BookingTextFormatter.cs` (one formatter, same strings; the prompt part
    leaves); `ConsoleBookingAppEntry.cs` sets `app.Console.Prompt` to the banner plus
    `UserInterface:CommandPrompt` and calls `AddTextOutput(Console.Out, new BookingTextFormatter())` and
    `RunAsync(typeof(ConsoleBookingAppEntry).Assembly)`; `BookingShellTests.cs` →
    `BookingTextFormatterTests.cs`. The `TextWriter` registration in DI goes.

**Deleted:** `IConsoleShell`, `RunAsync<TShell>`, `ConsoleHost.Show`, `BookingShell`, `RecordingShell` and
the four host tests named above.

## Docs

* `docs/user-guide/shell-and-prompt.md` → `output-and-prompt.md`: sinks, formatters, `TextSink`, several
  outputs, `app.Console.Prompt`, "no output fails until JSON (H2b)"; links from `README.md`,
  `getting-started.md` (its `OrdersShell` becomes `OrdersTextFormatter`) and `testing.md` (recording sink).
* `docs/user-guide/README.md`: the type table and the flow picture.
* `Commandeer.Console/README.md`: the flow picture, the package table, the example app, status.
* `docs/commandeer-framework-design.md`: 6.1 says H2a is done (the `IConsoleShell` paragraph goes; the
  threading paragraph keeps H3's part as planned); 3.3 gets a "until H2b" note on the JSON default.
* `samples/BookingApp/README.md`: `BookingTextFormatter` instead of `BookingShell`.
* `.claude/skills/project-status/SKILL.md`: drop `IConsoleShell`.
* The plan is ticked at close (slice-close).

## Manual check

* Smoke script, plan section 8, unchanged: banner and `UserInterface:CommandPrompt` before every line; every
  command's text as today; `Exit()` prints "Application is closing...".
* Ctrl+Z / end of input at the prompt prints the exit text with an empty line, as today.
* Temporarily remove `AddTextOutput` from the booking entry: `Application failed: …AddTextOutput…`, exit 1.

## Notes

Decisions (1–3 confirmed by the owner on 2026-12-14; 4–6 taken as the default):

1. **The console host stops catching.** The session already turns parse, dispatch and sink faults into
   outcomes, so an exception out of `ExecuteAsync` is a framework bug and ends `RunAsync` with it (the
   booking entry prints "Application failed"). Today the host catches and calls `ShowError`, which no longer
   exists.
2. **Prompt and its writer.** `app.Console.Prompt` (empty by default: nothing written) goes to
   `app.Console.Output` (`System.Console.Out` by default), so tests capture it. `app.Input` stays where it is;
   moving it to `app.Console.Input` would be tidier but is not needed here.
3. **TextSink writes lines.** The formatter returns the text without a trailing newline; `TextSink` adds
   one, and empty text writes nothing (a formatter can hide an outcome). The booking formatter keeps its
   blank lines inside the text.
4. **A throwing sink** gets `outcome with { Result = Failure(Unexpected(ex.Message)) }`: same line, kind
   and request. If it throws again it is ignored; nothing else can report it.
5. **`RunAsync()` without assemblies** scans the entry assembly (it used to scan `TShell`'s).
6. Branch: M1 is one group; stay on `feature/m1-output-as-data`.

Implementation notes:

* Smoke script and an end-of-input run (three lines, no `Exit()`) give byte-identical output to the build
  before H2a (compared with `cmp` against a worktree of `c657c9b`).
* Examples 2 and 11 passed when first written: nothing was delivered yet, and the session already closed on
  `Exit()`. They guard the behaviour from here on.
* For a lesson at close: Python on Windows reads and writes with cp1252 unless told `encoding='utf-8'`; a
  write that fails on a non-cp1252 character (`│`) has already truncated the file to zero bytes
  (`docs/user-guide/README.md`, restored from git).
* Review (xhigh): a sink that threw while the caller cancelled skipped the remaining sinks and the
  caller, after the command had run. Delivery now catches everything per sink
  (`CommandSessionTests.CancellationWhileDelivering_StillReachesEverySink`).

Closed 2026-12-14:

* Open manual check: removing `AddTextOutput` from the booking entry and seeing `Application failed: …AddTextOutput…`
  was not run by hand; example 9's test covers the same check.
* The nine minor review findings went to the plan as F8 (fixes track).
