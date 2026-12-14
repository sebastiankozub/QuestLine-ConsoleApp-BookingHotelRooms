# F8 Output review leftovers

Status: done
Plan row: | F8 Output review leftovers | Minor findings from the H2a and H2b reviews (2026-12-14). H2a: design 3.3's and MVP 1.3's example formatters print a type name for `Help()` and `Unit` for `Exit()`; the user guide's `AuditSink` misses `ICommand<T>`; `IOutputSink.WriteAsync`'s doc says "once per line" (not for blank lines, twice when it throws, nothing at close after `Exit()`); formatters that match `Exit` before `IsFailure` hide a failed exit write (booking and doc formatters); `ConsoleHostOptions.Output` takes `Console.Out` when the builder is created, so a later `Console.SetOut` misses the prompt; `RunAsync()` in a test scans the test host (fail when no command is found?); no test that a session fault ends `RunAsync`; `BookingTextFormatter.Format` has no XML doc; the README's "Changed" list still describes `ShowError`. H2b: with a prompt set and no output attached, the prompt prefixes every default JSON line, so stdout is not clean JSON lines (document it, or leave the prompt out under the JSON default); when the line (an unpaired surrogate) or the request can't be written, the `Unexpected` retry throws too and the JSON output writes nothing for that line (write `request` as null and replace invalid text on the retry). | S | H2a, H2b | each item fixed or dropped with a reason; build and tests green. |

## Goal

An app developer can copy any formatter or sink from the docs and get correct output for help, exit and
failed writes; a JSON output writes a line for every outcome, even one whose line or request JSON can't hold;
and the prompt follows `Console.SetOut`.

## Out of scope

* A new look for the booking console (banner once, columns, spelling): **S4**. F8 only moves the booking
  formatter's failure check before `Exit`; the smoke output stays byte for byte the same.
* Clean JSON for scripts and other programs without a prompt in the way: **A3** (`-p` runs write no prompt).
  F8 only documents what the interactive JSON default does with a prompt (decision 2).
* Exposing a request's kind (command or query) on `SessionOutcome` or `CommandInfo` for sinks like
  `AuditSink`: not planned; the doc example checks the type itself.
* Sinks resolved from DI, `BuildSessionAsync`: **H3**. Recording sink and transcripts: **X1**.

## Segment and rules

* **app** (`Commandeer.Console`): `ConsoleHostOptions`, `CommandeerApp.RunAsync`, `CommandSession`'s retry,
  `JsonFormatter`, `IOutputSink` docs. The **sample**: `BookingTextFormatter`. Docs: design 3.3, MVP 1.3,
  user guide, README. Nothing in cqrs or params changes.
* The framework never writes to the console itself: the prompt still goes only to `app.Console.Output`;
  F8 only reads `System.Console.Out` late instead of early.
* Bad declarations fail at startup: unchanged; an app that finds no command still runs (decision 1).
* Handlers return expected failures as a failed `Result` (D12): a request or line JSON can't write is a
  fault of that output and still gets `Unexpected`, now with something written.
* Framework tests do not reference `samples/` (row 6 lives in the sample's tests).
* Lesson "Python edits on Windows": pass `encoding='utf-8'` for any scripted doc edit.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `CreateBuilder`, then `Console.SetOut(writer)` (restored after), `app.Console.Prompt = "> "`, input empty | `RunAsync(test assembly)` | `writer` holds `"> "`: the prompt goes to the console's writer at run time, not the one at build time; setting `app.Console.Output` still wins | `CommandeerAppTests.ConsoleSetOut_AfterCreateBuilder_GetsThePrompt` (non-parallel) | [x] |
| 2 | a console host over a session whose `ExecuteAsync` throws `InvalidOperationException("boom")`, input `A()`, `B()` | `RunAsync()` | throws that exception; `B()` is never read; `CloseAsync` is not called | `ConsoleHostTests.SessionFault_EndsRunAsync` (new class) | [x] |
| 3 | `JsonFormatter`, an outcome whose line is `"Note(\uD800)"` and whose error message holds a lone `\uDC00` | `Format` | one parseable JSON line; each lone surrogate is written as U+FFFD; the rest of the text unchanged | `JsonFormatterTests.LoneSurrogates_AreReplaced` | [x] |
| 4 | a session with a sink that throws on the first write | a line runs | the retry outcome has the same line and kind, `Request = null`, and `Unexpected(message)` (decision 3) | `CommandSessionTests.ThrowingSink_GetsUnexpectedWithoutRequest_OthersGoOn` (was `ThrowingSink_GetsUnexpected_OthersGoOn`) | [x] |
| 5 | a session with `TextSink(writer, new JsonFormatter())`, a request with a public property whose getter throws `"nope"` | the line runs and succeeds | the writer holds one JSON line: `"request":null`, `"error":{"code":"Unexpected","message":"nope",…}` | `CommandSessionTests.JsonOutput_RequestItCannotWrite_StillWritesTheLine` | [x] |
| 6 | `BookingTextFormatter`, an exit outcome with `Unexpected("disk full")` | `Format` | the failure text (`Failed to execute given command  [Exit()]` … `disk full`), not "Application is closing..."; a successful exit is unchanged | `BookingTextFormatterTests.FailedExit_ShowsTheFailure` | [x] |
| 7 | docs: design 3.3 and MVP 1.3 formatters | read | `Kind` first: failure, then help prints each command's usage, exit prints its own text (or nothing), then values; no type name, no `Unit` | by hand | [x] |
| 8 | docs: user guide `OrdersTextFormatter` (output-and-prompt, getting-started) | read | the failure check comes before `Exit` | by hand | [x] |
| 9 | docs: user guide `AuditSink` | read | records `ICommand` and `ICommand<T>` requests (a small `IsCommand` helper on the type's interfaces), not queries, help or exit | by hand | [x] |
| 10 | `IOutputSink.WriteAsync` XML doc, `BookingTextFormatter.Format` XML doc, README "Changed" list | read | the sink doc says: every outcome but blank lines, the exit outcome at end of input unless `Exit()` closed the session, and once more as `Unexpected` when it throws; `Format` has a summary; the `ShowError` bullet says what replaced it | by hand | [x] |
| 11 | user guide "JSON, the default" | read | says that a prompt goes to the same writer, so set none (the default) when another program reads the JSON (decision 2) | by hand | [x] |

## Approach

1. `Commandeer.Console/ConsoleHostOptions.cs`: `Output` backed by a nullable field; the getter returns
   `System.Console.Out` when none was set (row 1).
2. `Commandeer.Console.Tests/ConsoleHostTests.cs` (new): a throwing `ICommandSession` fake and a counting
   reader (row 2). No production change expected: the host already does not catch.
3. `Commandeer.Console/JsonFormatter.cs`: replace lone surrogates with U+FFFD in the text it writes itself
   (line, error code, message, detail field and message) (row 3). Values and requests go through the
   serializer unchanged. *Not needed: `Utf8JsonWriter` already does it (see Notes); only the doc changed.*
4. `Commandeer.Console/Core/CommandSession.cs`: the retry is `outcome with { Request = null, Result = … }`
   (rows 4–5); update its comment and the docs of `IOutputSink`.
5. `Commandeer.Console/IOutputSink.cs`: the `WriteAsync` doc (row 10).
6. `samples/BookingApp/ConsoleBookingApp/BookingTextFormatter.cs`: failure before `Exit`; XML doc on
   `Format` (rows 6, 10); a test in `ConsoleBookingAppTest/BookingTextFormatterTests.cs`.
7. Docs (rows 7–11), see below.

Nothing is deleted.

## Docs

* `docs/user-guide/output-and-prompt.md`: `OrdersTextFormatter` order, `AuditSink`, "Failures in an output"
  (the retry has no request), "JSON, the default" (prompt on the same writer; lone surrogates as U+FFFD),
  "The prompt" (`Console.Out` at run time).
* `docs/user-guide/getting-started.md`: `OrdersTextFormatter` order.
* `docs/commandeer-framework-design.md`: 3.3's `OrdersTextFormatter`.
* `docs/commandeer-mvp-samples.md`: 1.3's `BookingTextFormatter` (Help and Exit).
* `Commandeer.Console/README.md`: the `ShowError` bullet in "Changed"; a line for F8's behaviour changes
  (retry without request, lone surrogates in JSON, prompt follows `Console.SetOut`).
* The plan is ticked at close (slice-close).

## Manual check

* Smoke script, plan section 8: output unchanged, banner and prompt before every line, `Exit()` prints
  "Application is closing...".
* End of input (Ctrl+Z, Enter) at the booking prompt: the exit text as today.

## Notes

Decisions (confirmed by the owner on 2026-12-14):

1. **No command found: dropped.** `RunAsync()` in a test scans the test host and runs with only `Help` and
   `Exit`; that stays allowed. An app with no commands of its own is legal, if pointless, and tests pass
   their assemblies explicitly.
2. **Prompt under the JSON default: document, don't drop.** The prompt is empty by default, so stdout is
   clean JSON lines unless the app sets one; silently ignoring a prompt the app set would surprise more.
   Machine use without a prompt is A3's `-p`.
3. **The retry carries no request**, for every sink, not only JSON: the request may be what failed to write,
   and a failure outcome needs only line, kind and error. Lone surrogates are replaced by `JsonFormatter`
   always (not only on the retry), so a line typed with one is written normally.
4. Branch: `fix/f8-output-review-leftovers` from `master` (the fixes track's group; M1 is merged).

Implementation notes:

* Row 2 passed when first written: the host already lets a session fault through (no catch since H2a). The
  test guards it from here on.
* Row 3 passed without code: `Utf8JsonWriter` already replaces a lone surrogate with U+FFFD, written as the
  escape `\uFFFD` (the first expected text had the raw character; the example holds). The H2b review's
  "the line can't be written" was wrong; only the request part was real (rows 4–5).
* Row 4 changed an existing expectation by decision 3: `ThrowingSink_GetsUnexpected_OthersGoOn` (renamed) and
  `CommandeerAppTests.UnserializableValue_GivesUnexpectedJson` (`"request":{}` → `"request":null`).
* `ConsoleHostOptions.Output` now throws `ArgumentNullException` when set to null (before, null failed later
  at the first prompt).
* Smoke script and an end-of-input run: byte-identical to `master` (built from a worktree, compared with `cmp`).

Closed 2026-12-14:

* Review (`/code-review`, high): four nits, all fixed: the `JsonFormatter` remark showed a raw U+FFFD for
  the `\uFFFD` escape; `ConsoleHostOptions.Output`'s doc now says the JSON default keeps the writer it got
  when the run started (only the prompt follows a `Console.SetOut` made during the run); a class summary on
  `ConsoleHostTests`; a re-wrapped `ICommandSession` doc line.
* Rows 7–11 (docs) confirmed by the owner; smoke and end-of-input checks run (byte-identical to `master`).
* Decision 3 recorded as D24 in the design.
* Lesson added: unicode escapes written by the edit tool came out as the raw character (test and XML doc).
