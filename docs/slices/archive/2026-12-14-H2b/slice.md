# H2b JSON standard

Status: done
Plan row: | H2b JSON standard | Built in is `JsonFormatter` (`System.Text.Json`, one JSON object per line: line, kind, request, value or error with code, message and details from C1); `app.AddJsonOutput(writer)` for any writer, next to other outputs. **JSON is the default:** with no output attached the console host writes JSON to the console, replacing H2a's startup failure. Split from H2 (2026-12-14). | S | H2a, C1 | tests: an app with no output attached writes JSON per kind to the console; an error with details; a value that is a record, a list and `Unit`; JSON next to a text output. |

## Goal

An app developer writes no presentation code and still gets every outcome as one JSON line on the console
(or in any writer with `app.AddJsonOutput(writer)`), so a script or another program can read what each
line returned or why it failed.

## Out of scope

- Choosing `JsonSerializerOptions` (naming, converters, indentation): fixed in this slice; no slice plans it
  yet, add one when an app needs it.
- `--output json` for `-p` runs, exit codes: A3.
- Readable text without a formatter (`PlainTextFormatter`, `IValueFormatter<T>`): A7.
- `Help(Name)` and its `CommandInfo` with parameters in JSON: A1.
- The variable a line assigned (`"var"`): A11.
- JSON over the attach pipe (`-r`) and event lines (`--watch`): R2, R7.
- The booking sample's output: it keeps `BookingTextFormatter`; polishing it is S4.
- H2a's review leftovers: F8.

## Segment and rules

Segment: **app** (`Commandeer.Console`: outputs and the app builder). Nothing in params or cqrs changes;
`System.Text.Json` is in the shared framework, so no new package and no new row in
`Commandeer.Architecture.Tests`.

- The framework never writes to the console itself, except this one default: the console host's JSON output
  when the app attached none (design "Output is data", D8). It writes to `app.Console.Output`, the same
  writer as the prompt.
- Attaching any output replaces the default; `AddJsonOutput` is an output like the others.
- A value the serializer cannot write (a cycle, a delegate) is a fault of that output: H2a's rule applies
  (that output gets the outcome again as `Unexpected`, the others and the session go on). No new catch.
- `JsonFormatter` is public and sealed (an app may pass it to `AddTextOutput` or use it in its own sink);
  its options are private.
- Framework tests do not reference `samples/`.

### JSON shape (decided 2026-12-14: `Unit` is null, `details` always present, the default goes to `app.Console.Output`)

One object per line, no indentation, camelCase names, in this order:

```json
{"line":"Find(A)","kind":"result","request":{"name":"A"},"value":{"id":1,"name":"A"}}
{"line":"Find(Z)","kind":"result","request":{"name":"Z"},"error":{"code":"NotFound","message":"No item Z.","details":[]}}
{"line":"Fnd(A)","kind":"parseError","request":null,"error":{"code":"UnknownCommand","message":"...","details":[]}}
{"line":"Help()","kind":"help","request":{},"value":[{"name":"Find","usage":"Find(name)"}]}
{"line":"","kind":"exit","request":null,"value":null}
```

- `kind`: `result`, `help`, `exit`, `parseError` (blank lines reach no output).
- exactly one of `value` (success) and `error` (failure); `Unit` is `"value":null`.
- `error.details` is always there, empty when there are none (`[{"field":"from","message":"..."}]`).
- enums in values and requests as their names (`"SGL"`), `DateOnly` as `"2027-01-15"`, text not escaped
  beyond what JSON needs (`"Café ✓"` stays readable).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an outcome whose value is a record, and one whose value is a list of records | `JsonFormatter.Format` | one line each: `line`, `kind":"result"`, `request` with the request's properties, `value` an object / an array of objects; camelCase names | `JsonFormatterTests.RecordAndListValues_AreObjectAndArray` | [x] |
| 2 | a successful command whose value is `Unit` | `Format` | `"value":null`, no `error` | `JsonFormatterTests.UnitValue_IsNull` | [x] |
| 3 | a failed result `Error.Validation("Dates are wrong.", new ErrorDetail("from", "must be before to"))` | `Format` | `"error":{"code":"Validation","message":"Dates are wrong.","details":[{"field":"from","message":"must be before to"}]}`, no `value`; without details `"details":[]` | `JsonFormatterTests.Failure_HasCodeMessageAndDetails` | [x] |
| 4 | a parse error (unknown command) | `Format` | `"kind":"parseError"`, `"request":null`, `error` with code `UnknownCommand` | `JsonFormatterTests.ParseError_HasNoRequest` | [x] |
| 5 | a `Help()` outcome, and the exit outcome at end of input | `Format` | help: `"kind":"help"`, value an array of `{"name","usage"}`; exit: `{"line":"","kind":"exit","request":null,"value":null}` | `JsonFormatterTests.HelpAndExit` | [x] |
| 6 | a value with text `"Café ✓"`, an enum and a `DateOnly` | `Format` | one line (no newline inside), `"Café ✓"` as typed, the enum's name, `"2027-01-15"` | `JsonFormatterTests.Value_IsOneReadableLine` | [x] |
| 7 | an app with no output attached, `app.Console.Output` a `StringWriter`, input `Note(x)` then end of input | `RunAsync` | the writer holds two JSON lines: the result, then the exit; no startup failure | `CommandeerAppTests.NoOutputAttached_WritesJsonToTheConsole` (replaces `NoOutputAttached_StopsRunAsync`) | [x] |
| 8 | an app with `AddJsonOutput(file)` and `AddTextOutput(text, formatter)` | `RunAsync` with two lines | both writers get every outcome in order; `app.Console.Output` gets only the prompt (the default is not added) | `CommandeerAppTests.JsonOutput_NextToTextOutput` | [x] |
| 9 | `AddJsonOutput(null)` | called | `ArgumentNullException` | `CommandeerAppTests.AddJsonOutput_NullWriter_Throws` | [x] |
| 10 | a handler whose value has a cycle, JSON output and a recording sink attached | the line runs | the JSON output writes the same line as `Unexpected` (`"error":{"code":"Unexpected",...}`), the recording sink gets the real value, the session goes on | `CommandeerAppTests.UnserializableValue_GivesUnexpectedJson` | [x] |
| 11 | the booking sample | the smoke script | output byte for byte unchanged (it attaches its own formatter) | by hand (smoke script) | [x] |

## Approach

1. `Commandeer.Console/JsonFormatter.cs` (new): `public sealed class JsonFormatter : IOutputFormatter`; writes
   with `Utf8JsonWriter` (`line`, `kind`, `request`, then `value` or `error`), values and requests through one
   static `JsonSerializerOptions` (camelCase, `JsonStringEnumConverter`, `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`,
   no indentation); `Unit` written as null; serialized by runtime type (`GetType()`), so a record behind
   `object` keeps its properties.
2. `Commandeer.Console.Tests/JsonFormatterTests.cs` (new): rows 1–6, with private request and value types
   (lessons: test assemblies are scanned as apps).
3. `Commandeer.Console/CommandeerApp.cs`: `AddJsonOutput(TextWriter writer)` (a `TextSink` with a
   `JsonFormatter`); in `RunAsync`, **delete** the "No output is attached" startup failure and, when no
   output is attached, use a JSON `TextSink` on `Console.Output`. Update the XML docs of the class,
   `RunAsync` (the exception list) and `ConsoleHostOptions.Output`.
4. `Commandeer.Console.Tests/CommandeerAppTests.cs`: **delete** `NoOutputAttached_StopsRunAsync`; add rows 7–10.
5. `IOutputFormatter`'s and `TextSink`'s docs mention `JsonFormatter` next to the app's own formatter.

## Docs

- `docs/user-guide/output-and-prompt.md`: "Where output goes" gets the JSON default and `AddJsonOutput`, the
  JSON shape with an example per kind; drop the "fails at startup" paragraph. `docs/user-guide/README.md`
  and `getting-started.md` (the startup failure list loses "no output is attached").
- `Commandeer.Console/README.md`: status row "Outputs" (JSON default done), line 158, the "Changed" list, M1.
- `docs/commandeer-framework-design.md`: 3.3 and 6.1 lose "until H2b"; 6.1 shows the JSON shape and says it
  exists (plan slice H2b).
- `docs/commandeer-mvp-samples.md`: check 1.3–1.4 still read true (M1 check).
- Plan: tick H2b at close (slice-close).

## Manual check

- Smoke script (plan section 8): booking output unchanged.
- In `samples/BookingApp/ConsoleBookingApp/ConsoleBookingAppEntry.cs`, comment out the `AddTextOutput` line
  locally (do not commit), run the app and type `Hotels()`, `Search(ZZ, 5, SGL)`, `Serch(H1, 30, SGL)`,
  `Help()`, then Ctrl+Z: one JSON line each (the banner prompt still shows, since it is `app.Console.Prompt`),
  `Café`-style text and dates readable; then restore the line.
- `dotnet build` shows no new XML doc warnings.

## Notes

- Rows 8–10 passed as soon as `AddJsonOutput` existed (their red was the missing method); row 10 needs no
  new code, as planned: H2a's throwing-sink rule turns the serializer's `JsonException` into `Unexpected`.

- With no prompt set (the default) the console then shows pure JSON lines, so `app | ConvertFrom-Json`
  style use works; an app that sets a prompt mixes it into the same writer, as today.
- F8 (H2a review leftovers) is not a dependency and stays open.
- Manual check 2026-12-14: smoke output unchanged; with the booking app's `AddTextOutput` commented out
  locally, `Serch(...)`, `Help()` and end of input printed one JSON line each after the banner prompt
  (restored afterwards).
- Review (2026-12-14): fixed a nested `Unit` written as `{}` (now null everywhere, `NestedUnit_IsNullToo`),
  the missing `ArgumentNullException` doc on `Format`, and an inconsistent validation example in the user
  guide. Left for F9: the prompt prefixes default JSON lines when a prompt is set; an unwritable line or
  request makes the JSON output write nothing for that line.
