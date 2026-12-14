# A9 `--output json`

Status: done
Plan row: | A9 `--output json` | For `-p`: `--output json` replaces the app's own console text (such as the booking sample's formatter) with the JSON standard, so any app can be scripted. `-r` always answers in JSON. Decided before the M3 night run (design D29): only the text outputs writing to the console (`app.Console.Output`, `Console.Out`) are replaced, the app's other outputs keep running; `json` is the only value, anything else exits 64. Since A3, `--output` and its value are passed over by Cmd's `ProcessArguments` and left out of `RequiredArgument`; A9 parses them there, and `--output` followed by another switch (`app --output -p "X()"`, which A3 runs as the prompt) or by nothing exits 64 too. | S | A3 | tests: the switch, exit codes unchanged. |

## Goal

A user or CI job runs any app with `app -p "line" --output json` and gets one line of the JSON standard per line on
stdout in place of the app's own console text (the booking sample's tables), with the same exit codes, so
`(app -p "Book(...)" --output json | ConvertFrom-Json).value` works for every app.

## Out of scope

- `-r` answering in JSON, and `--output json` together with `-r`: **R2** (`-r` reaching `RunOrProcessAsync` stays
  exit 64, as in A3).
- `--pid` parsing and its 64 cases: **R2**.
- Other formats (`--output text`, `--output csv`) and serializer settings: not planned; `json` is the only value (D29).
- The `--output=json` and `/output json` forms: not recognised, as for every Commandeer switch since A3.
- Session variables in JSON (`$x = ...`, the variable a line assigned): **A11**.
- The smoke script as a `-p --script ... --output json` end-to-end test with two processes: **S6**.
- Ctrl+C during a `-p` run: **A2**.

## Segment and rules

Layer: app (Cmd, with a small seam in Console), plus the booking sample's tests.

- The parsing and the replacing live in `Commandeer.Cmd` (N3, D26); Console only shows Cmd which writer a
  `TextSink` writes to (internal, through the existing `InternalsVisibleTo`). Console does not reference Cmd.
- The framework never writes to the console itself, except the JSON default and this JSON output (both on
  `app.Console.Output`, which is stdout unless set) and the 64 message on stderr (D27).
- Misused switches fail before anything is built: no services, no `OnStart` (D27).
- Exit codes come from each `SessionOutcome` as in A3; `--output json` never changes them.
- JSON written to stdout in a `-p` run leaves exit outcomes out (D29): reuse `ExitOutcomeFilter`.
- Framework tests do not reference `samples/`; request types in test classes stay as A3 left them.
- Every public and internal member gets XML docs; new members are internal.

## Examples

Cmd tests in `Commandeer.Cmd.Tests/ProcessRunTests.cs` (class `ProcessRunTests`), using A3's helpers
(`app.Console.Output` is a `StringWriter`, stderr is captured).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app with `AddTextOutput(app.Console.Output, <formatter writing "TEXT">)` | `-p "Note(x)" -p "Note(y)" --output json` | `app.Console.Output` holds exactly two JSON lines (the standard, `Note(x)` then `Note(y)`), no `TEXT`, no exit outcome line, no prompt; exit 0 | `ProcessRunTests.OutputJson_ReplacesTheConsoleText` || [x] |
| 2 | the same app | `-p "Note(x)"` without `--output` | the formatter's `TEXT` as in A3, no JSON (the switch is what changes it) | `ProcessRunTests.OutputJson_ReplacesTheConsoleText` (second case) || [x] |
| 3 | an app with the console text output plus a recording output (`AddOutput`) and a text output on a separate `StringWriter` (a file) | `-p "Note(x)" --output json` | the recording output and the file output still get `Note(x)` **and** the exit outcome (`CloseAsync`); only the console text is replaced | `ProcessRunTests.OutputJson_KeepsTheOtherOutputs` || [x] |
| 4 | an app with a text output on `System.Console.Out` (set to a `StringWriter` for the test) while `app.Console.Output` is another writer; and an app with a text output on `System.Console.Error` | `-p "Note(x)" --output json` | the `Console.Out` text output is replaced (nothing on it, JSON on `app.Console.Output`); the `Console.Error` one keeps writing its text | `ProcessRunTests.OutputJson_ReplacesConsoleOutButNotStderr` (non-parallel) || [x] |
| 5 | an app with `AddJsonOutput(app.Console.Output)` | `-p "Note(x)" --output json` | exactly one JSON line (no duplicate, no exit outcome line) | `ProcessRunTests.OutputJson_ReplacesAnAppJsonOutputOnTheConsole` || [x] |
| 6 | an app with no output attached | `-p "Note(x)" --output json` | the same single JSON line as A3's default | `ProcessRunTests.OutputJson_WithNoOutputIsTheDefault` || [x] |
| 7 | the console text app | `--output json` with `-p "Fail()"`, `-p "Bad("`, `-p "Boom()"`, `-p "Help()"`; and `-p "Note(a)" -p "Fail()" -p "Bad(" --continue --output json` | exit codes 1, 2, 70, 0 and 1 (first failure) as without the switch; each line's JSON (`kind` `result` with `error`, `parseError`, `help`) is on `app.Console.Output`, with `--continue` one JSON line per line | `ProcessRunTests.OutputJson_KeepsTheExitCodes`, `ProcessRunTests.OutputJson_KeepsTheExitCodesWithContinue` || [x] |
| 8 | an app with an `OnStart` that records it ran | `-p "X()" --output xml`; `-p "X()" --output JSON`; `-p "X()" --output`; `--output -p "X()"`; `-p "X()" --output --continue`; `--output json` (no `-p`) | exit 64, a message on stderr naming `--output`, `OnStart` never ran, the outputs got nothing | `ProcessRunTests.MisusedSwitches_Exit64BeforeAnythingIsBuilt` (new cases) || [x] |
| 9 | `CreateBuilder(["--hotels", "h", "-p", "X()", "--output", "json", "--bookings", "b"])` | `RequiredArgument("bookings")`, `RequiredArgument("hotels")` | `b` and `h` (unchanged from A3, kept as a guard) | `CommandeerAppTests.RequiredArgument_SkipsCommandeerSwitches` (add `--output json` to its arguments) || [x] |
| 10 | the booking app wired as `BookingConsole.Configure` does, one hotel | `-p "Hotels()" --output json` | one JSON line with `"kind":"result"` and the hotel `H1` in `value`, no table, no banner | `BookingTextFormatterTests.OutputJson_ReplacesTheTable` || [x] |
| 11 | the built booking console | the shell lines under **Manual check** | output and exit code as written there | by hand || [x] |

## Approach

1. `Commandeer.Console/TextSink.cs`: keep the writer in an internal `Writer` property (XML docs), so Cmd can tell a
   text output on the console from one on a file. The public surface does not change.
2. `Commandeer.Cmd/ProcessArguments.cs`: parse `--output`: the next argument must be exactly `json`; missing, a
   switch (starts with `-`) or another value is misuse; `--output json` without `-p` is misuse. New property
   `bool OutputJson`. Update the class and `Parse` docs (no longer "passed over").
3. `Commandeer.Cmd/CommandeerAppExtensions.cs`: choose the outputs of a `-p` run: with `OutputJson`, every
   `TextSink` whose `Writer` is `app.Console.Output` or `System.Console.Out` (by reference) is left out and one
   `ExitOutcomeFilter(new TextSink(app.Console.Output, new JsonFormatter()))` takes the place of the first one
   left out (or comes first when none was); other outputs keep their order. Without it, as in A3. Update the
   `RunOrProcessAsync` docs (`--output json`, exit codes unchanged).
4. `Commandeer.Cmd/ExitOutcomeFilter.cs`: doc mentions `--output json` too; no code change expected.
5. Tests: `Commandeer.Cmd.Tests/ProcessRunTests.cs` (examples 1-8), `Commandeer.Console.Tests/CommandeerAppTests.cs`
   (example 9), `samples/BookingApp/ConsoleBookingAppTest/BookingTextFormatterTests.cs` (example 10).
6. Docs (below).

Deletes: nothing. The "passed over" handling of `--output` in `ProcessArguments.Parse` becomes real parsing
(`--pid` stays passed over).

## Docs

- `docs/user-guide/runs-and-scripts.md`: a section "JSON output with `--output json`" (what is replaced and what
  is kept, one JSON line per line, exit outcome left out, exit codes unchanged, the `ConvertFrom-Json` example);
  the forms table and the misuse list gain `--output`.
- `Commandeer.Console/README.md`: the "Runs from the command line" status row (`--output json` done, `-r` not
  yet), a shell example, the "Changed" list.
- `docs/commandeer-framework-design.md`: section 8 "Current state" app row gains `--output json` (A9); 6.3 and
  D29 only if the built behaviour differs (it should not).
- No change to `docs/commandeer-cqrs.md`.

## Manual check

Smoke script (plan section 8) at the prompt, unchanged output. Then from `samples/BookingApp/ConsoleBookingApp`
after `dotnet build` (Git Bash: `$?` in place of `$LASTEXITCODE`):

```powershell
$env:DOTNET_ENVIRONMENT = "dev"
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p "Hotels()" --output json
echo $LASTEXITCODE        # 0, one JSON line, no table, no banner
(dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p "Hotels()" --output json | ConvertFrom-Json).value
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p "Search(ZZ, 5, SGL)" --output json
echo $LASTEXITCODE        # 1, one JSON line with error NotFound
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p "Hotels()" --output xml
echo $LASTEXITCODE        # 64, message on stderr
```

## Notes

- Decided overnight: a "text output writing to the console" is a `TextSink` whose writer is, by reference,
  `app.Console.Output` or `System.Console.Out` when the run starts; custom `IOutputSink`s, event outputs and text
  outputs on other writers (files, `Console.Error`) are kept, because D29 names exactly those two writers and says
  the app's other outputs keep running. An app JSON output on the console (`AddJsonOutput(Console.Out)`) is a text
  output on the console too and is replaced, so the run never writes two JSON lines for one line.
- Decided overnight: the JSON output writes to `app.Console.Output` (stdout unless set) and is wrapped in
  `ExitOutcomeFilter`, because D29 says one JSON output to stdout without exit outcomes, the same as A3's default,
  which already writes there.
- Decided overnight: the value is compared exactly (`json`; `JSON` exits 64), because D29 says `json` is the only
  value and Commandeer's other switches are matched exactly since A3.
- Decided overnight: `--output json` without `-p` exits 64 ("works only with -p"), because A3 made `--continue`
  without `-p` misuse and D27 makes the matching `--pid` without `-r` misuse; a prompt run that ignored it would
  look like it worked. `-r` with `--output` is R2's.
- Examples approved overnight (night run, `.claude/autonomous.md`): they follow the plan row, D27, D29 and design
  6.3; size S, dependency A3 ticked.
- Implemented overnight: example 7's `--continue` case is its own test, `OutputJson_KeepsTheExitCodesWithContinue`,
  beside the four `OutputJson_KeepsTheExitCodes` cases, because it checks three JSON lines instead of one.
- Implemented overnight: example 11 (smoke script at the prompt, and the four `--output` command lines under
  **Manual check**) was run from `samples/BookingApp/ConsoleBookingApp`: output and exit codes as written (0, the
  hotel table from `ConvertFrom-Json`, 1 with `NotFound`, 64 with the message on stderr).
- Implemented overnight: the user guide's `README.md` and `output-and-prompt.md` also name `--output json`, where
  they say when Commandeer writes JSON to the console itself.
- Review (overnight): the console text outputs are matched by writer reference at run start (`app.Console.Output`,
  `Console.Out`), as D29 and the first decision above say. A text output on a writer the app built itself over
  stdout (`new StreamWriter(Console.OpenStandardOutput())`) or on a `Console.Out` captured before a later
  `Console.SetOut` is not detected and keeps writing its text next to the JSON. The user guide now says so.
- Review (overnight): example 4's test passes because it gives `AddTextOutput` the same synchronized `Console.Out`
  wrapper that `Console.SetOut` installs, which is how a real app writes it; the test is not bent.
- Review (overnight): `ProcessArguments.Parse` returns on a misused `--output` as soon as it sees it, so
  `-p X() -r Y() --output xml` reports the `--output` message rather than the `-p`/`-r` conflict. The exit code is
  still 64; recorded in R2's plan row to revisit.
- Review (overnight): the `Bad(` case of `OutputJson_KeepsTheExitCodes` checks only `"error":` with kind
  `parseError`; enough for example 7, though looser than the other cases. Example 3's test checks that the
  recording and file outputs get Result then Exit, not their position relative to the JSON output (order is not
  part of the example).
- Review (overnight): no must-fix findings. Nits fixed at close: re-wrapped the README paragraph after the
  `--output json` sentence and the M3 roadmap line, the long lines in the user guide's `README.md` and
  `runs-and-scripts.md`, and the new doc comment in `TextSink.cs`.
- Closed overnight: build 0 warnings, all tests green (Abstractions 25, Architecture 16, Cmd 42, Console 151,
  BookingApp 4, ConsoleBookingApp 77, WeatherSample 29, WeatherDesktop 12); smoke script and the four `--output`
  lines under **Manual check** re-run at close with the expected output and exit codes.
