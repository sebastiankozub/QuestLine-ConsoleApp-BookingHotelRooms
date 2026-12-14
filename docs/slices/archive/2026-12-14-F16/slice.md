# F16 Runs review leftovers

Status: done
Plan row: | F16 Runs review leftovers | Minor findings from the A3 and A9 reviews (2026-12-14), in Cmd's `-p` runner and its docs. Commandeer's switches in the `=` form (`--script=f.cmdr`, `--output=json`) are not recognised, as runs-and-scripts.md says, but `app --script=f.cmdr` alone then quietly opens the prompt and `--output=json` reaches the app's configuration: report an argument that is one of Commandeer's switches followed by `=` as misuse (64). A `-p` line that starts with `-` is taken as a missing line (64): say so in runs-and-scripts.md. `Exit()` in a `-p` line or a script ends the whole run, later `-p` items included, while the guide says only that it ends the script: say so. The mixed order `-p "A()" -p --script f.cmdr` (the line, then the file) and `-p "Exit()" -p "B()"` have no test of their own. `--output json` finds the console's text outputs by writer reference (`app.Console.Output`, and `System.Console.Out` when the run starts), so an output that writes to stdout through a writer of its own keeps writing text next to the JSON: say so in the guide. getting-started.md says both `RunOrProcessAsync` and `RunAsync` "then run the prompt loop", which a `-p` run does not; testing.md shows only `RunAsync`: add testing a `-p` run with `RunOrProcessAsync` and its code. Nits: rewrap the long doc lines in `BookingConsole.cs` (class summary), the `CommandeerApp.RunAsync` and `BuildSessionAsync` summaries, `TextSink.cs` (the `Writer` doc), Commandeer.Console/README.md around the `--output json` sentence and docs/user-guide/README.md (the page list); move `ProcessItem` out of `ProcessArguments.cs` into its own file. Decided before the M3 night run (design D34): one of Commandeer's switches written with `=` gives "<switch> takes its value after a space: write '<switch> <value>', not '<switch>=<value>'." (`--script`, `--output`, `--pid`, `--timeout`, `-p`, `-r`) or "--continue takes no value." and 64, nothing built. | S | A3, A9 | tests: `--script=f.cmdr` and `--output=json` give 64 naming the switch; the mixed order and `-p "Exit()" -p "B()"` each pinned; each doc item and nit fixed or dropped with a reason. |

## Goal

A user who writes one of Commandeer's switches with `=` (`app --script=f.cmdr`, `app -p "A()" --output=json`,
`app -r "A()" --timeout=5`) gets exit code 64 and a message that shows the form to write instead, rather than a
prompt that opens quietly or a value that reaches the app's configuration; and the guide says exactly what `Exit()`
and a `-p` line starting with `-` do.

## Out of scope

* Accepting the `=` form (or `/script`): the switches stay space-separated (design D34 only adds the hint).
* Checking `=` forms in an app that ends `Main` with `RunAsync` only: `RunAsync` reads no Commandeer switch; only
  `RunOrProcessAsync` (`-p`) and `CommandeerAttach.TryRunClientAsync` (`-r`) report misuse.
* Case variants (`--Script=f.cmdr`): switches are matched exactly, as today.
* A `-r` line that starts with `-` (it is read as a bare `-r`, the prompt): unchanged, not in the row.
* The `-r` prompt and attach leftovers of F17 and F18.

## Segment and rules

Segment: Cmd (`ProcessArguments`, `ClientArguments`, a new `ProcessItem.cs`), with doc nits in Console
(`CommandeerApp`, `TextSink`), the booking sample (`BookingConsole.cs`) and the user guide.

* Misuse is found while the arguments are checked, before anything is built: exit 64, message on stderr, no
  services, no `OnStart`, no prompt, nothing connected (design 6.3, D27).
* Misuse is reported left to right, at the argument where it becomes certain (F13, `ClientArguments.Parse`); the
  `-p` runner keeps its documented order (a switch misused where it is read first).
* A value read for a switch (the line after `-p`, the file after `--script`, the value after `--pid`) is never
  itself checked as a switch, except where it is already refused for starting with `-`.
* The app's own `--name=value` arguments are not Commandeer's and stay untouched.
* Framework tests do not reference `samples/`.

## Examples

Message form (D34): `<switch> takes its value after a space: write '<switch> <value>', not '<switch>=<value>'.`,
where `<switch>` is the spelling written (`-p`, `--process`, `-r`, `--running`, `--script`, `--output`, `--pid`,
`--timeout`) and `<value>` the text after the first `=`; `--continue=<anything>` gives `--continue takes no value.`

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app ending with `RunOrProcessAsync` | `--script=f.cmdr` (alone) | 64, stderr `--script takes its value after a space: write '--script f.cmdr', not '--script=f.cmdr'.`; no prompt, no `OnStart`, nothing on the console | `ProcessRunTests.SwitchWithEquals_Exit64WithAHint` || [x] |
| 2 | the same | `-p "A()" --output=json` | 64, `--output ... write '--output json', not '--output=json'.` | `ProcessRunTests.SwitchWithEquals_Exit64WithAHint` || [x] |
| 3 | the same | `-p=A()`, `--process=A()`, `-r=A()` (no other `-r`), `--running=A()`, `-p "A()" --pid=42`, `-p "A()" --timeout=5` | 64 with the hint naming that spelling | `ProcessRunTests.SwitchWithEquals_Exit64WithAHint` || [x] |
| 4 | the same | `-p "A()" --continue=yes` | 64, `--continue takes no value.` | `ProcessRunTests.SwitchWithEquals_Exit64WithAHint` || [x] |
| 5 | the same | `-p --script=f.cmdr` and `-p --output=json` (the `=` form right after `-p`) | 64 with the `--script` (or `--output`) hint, not "-p needs a line or a script" | `ProcessRunTests.SwitchWithEquals_Exit64WithAHint` || [x] |
| 6 | the same | `--output=json -p` (left to right: the `=` form comes before the bare `-p`) | 64 with the `--output` hint | `ProcessRunTests.SwitchWithEquals_Exit64WithAHint` || [x] |
| 7 | the same | `--orders=o.json -p "Note(a)"` (an app's own `=` argument) | runs, 0 | `ProcessRunTests.AppArgumentWithEquals_IsLeftToTheApp` || [x] |
| 8 | an app with `TryRunClientAsync` first in `Main` | `-r "A()" --timeout=5`, `-r "A()" --pid=42`, `-r --script=f.cmdr`, `-r "A()" --output=json`, `-r "A()" --continue=1` | 64 with the hint (or `--continue takes no value.`), nothing connected | `AttachClientTests.Switch_with_equals_gives_64` || [x] |
| 9 | the same | `-r "A()" --pid=42 --output xml` | 64 naming `--pid=42` (the first misuse, left to right) | `AttachClientTests.Misuse_is_reported_left_to_right` (new row) || [x] |
| 10 | an app ending with `RunOrProcessAsync` | `-p "-Note(a)"` (a line starting with `-`) | 64, `-p needs a line or a script: ...` | `ProcessRunTests.MisusedSwitches_Exit64BeforeAnythingIsBuilt` (new row) || [x] |
| 11 | the same | `-p "Exit()" -p "Note(b)"` | 0; outcomes `Exit()` only, `Note(b)` does not run | `ProcessRunTests.ExitFirst_EndsTheRunBeforeLaterItems` || [x] |
| 12 | a script `Note(a)`, `Exit()`, `Note(c)` | `-p --script f -p "Note(b)"` | 0; outcomes `Note(a)`, `Exit()`: `Exit()` in a script ends the whole run, the later `-p` item included | `ProcessRunTests.ScriptExit_EndsTheWholeRun` || [x] |
| 13 | a script `Note(b)`, `Note(c)` | `-p --script f -p "Note(d)"` (the file, then the line) | 0; `Note(b)`, `Note(c)`, `Note(d)` in that order (the line-then-file order is `LineThenScript_RunInTheOrderGiven`) | `ProcessRunTests.ScriptThenLine_RunInTheOrderGiven` || [x] |
| 14 | runs-and-scripts.md | read | the `=` form gives 64 with the hint (replacing "not recognised"); a `-p` line starting with `-` is a missing line (64); `Exit()` ends the whole run, later `-p` items included; the writer-reference caveat of `--output json` is there | by hand || [x] |
| 15 | attach.md | read | the 64 row of `-r` lists a switch written with `=` | by hand || [x] |
| 16 | getting-started.md | read | only `RunAsync` and `RunOrProcessAsync` without `-p` run the prompt loop; a `-p` run runs its lines and exits | by hand || [x] |
| 17 | testing.md | read | testing a `-p` run with `RunOrProcessAsync` and its exit code is there | by hand || [x] |
| 18 | the nits | read | `ProcessItem` in `Commandeer.Cmd/ProcessItem.cs`; the long doc lines named in the row rewrapped to 120 columns (table rows stay one line) or dropped with a reason under Notes | by hand || [x] |

## Approach

1. `Commandeer.Console/Core/CommandeerSwitches.cs`: add an internal helper that recognises one of Commandeer's
   switches written with `=` and returns its misuse message (D34 wording), with XML docs. It lives here because both
   parsers in Cmd use it and the switch list is here.
2. `Commandeer.Cmd/ProcessArguments.cs`: at each argument read as a switch, and for the argument after `-p` /
   `--process`, report the hint first (examples 1-6, 10); update the `Parse` summary's misuse list and order.
3. `Commandeer.Cmd/ClientArguments.cs`: the same check, left to right, including the argument after `-r`
   (examples 8, 9); update the `Parse` summary.
4. `Commandeer.Cmd/ProcessItem.cs`: move `ProcessItem` out of `ProcessArguments.cs`, unchanged.
5. Tests: `Commandeer.Cmd.Tests/ProcessRunTests.cs` (examples 1-7, 10-13), `Commandeer.Cmd.Tests/AttachClientTests.cs`
   (8, 9).
6. Docs: `docs/user-guide/runs-and-scripts.md`, `docs/user-guide/attach.md`, `docs/user-guide/getting-started.md`,
   `docs/user-guide/testing.md` (check), then the nits: `samples/BookingApp/ConsoleBookingApp/BookingConsole.cs`,
   `Commandeer.Console/CommandeerApp.cs` (`RunAsync`, `BuildSessionAsync`), `Commandeer.Console/TextSink.cs`,
   `Commandeer.Console/README.md` (section 2.7 and the status row of `-p`), `docs/user-guide/README.md`.

Nothing is deleted except the `ProcessItem` class body in `ProcessArguments.cs` (moved).

## Docs

* User guide: runs-and-scripts.md, attach.md, getting-started.md, testing.md as above.
* `Commandeer.Console/README.md`: section 2.7 says the `=` form gives 64; the status row of runs from the command
  line gets "(F16)" for the `=` hint.
* Design doc: none beyond D34, which already holds the decision; 6.3 only if it says the `=` form is ignored.
* CQRS doc: none.

## Manual check

* Smoke script (plan section 8) still passes: `SmokeScriptTests` in the gate.
* From `samples/BookingApp/ConsoleBookingApp`:
  `dotnet run --no-launch-profile -- --hotels hotels.json --bookings bookings.json --script=../scripts/smoke.cmdr; $LASTEXITCODE`
  shows the `--script` hint on stderr and 64, and no prompt opens.
* `dotnet run --no-launch-profile -- -r "Help()" --timeout=5; $LASTEXITCODE` shows the `--timeout` hint and 64.

## Notes

* Decided overnight: the `=` check also runs in the `-r` client (`ClientArguments`), because D34 lists `--pid` and
  `--timeout`, which only the client reads, and the F12 slice's out-of-scope list sends `--timeout=5` to F16.
* Decided overnight: `<value>` in the hint is the text after the first `=` as written (`--output=json` gives
  `write '--output json'`), because D34's message names both forms and the user's own value makes the fix
  copyable.
* Decided overnight: an `=` form right after `-p` / `-r` gets the hint, not "-p needs a line or a script",
  because D34 says one of Commandeer's switches written with `=` gives the hint, and the hint names the real fix.
* The row's two order tests already exist in spirit since A3 (`LineThenScript_RunInTheOrderGiven` is the line then
  the file; `ExitLine_EndsTheRun` has `Exit()` between two lines); examples 11-13 pin the cases they leave open:
  `Exit()` as the first item, `Exit()` in a script before a later `-p` line, and the file before the line.
* The `--output json` writer-reference caveat is already in runs-and-scripts.md ("The match is by writer..."), and
  testing.md already shows a `-p` run with `RunOrProcessAsync` and its exit code: check both and keep them.
* Decided overnight: `CommandeerSwitches.RemoveFrom` also leaves a switch written with `=` out of the app's
  arguments, because `CreateBuilder` reads the arguments into the configuration before the run checks them, and
  `-p=A()` (a short switch with `=`) made that configuration throw a `FormatException` instead of giving 64; the row
  also says `--output=json` must not reach the app's configuration. The check message is
  `CommandeerSwitches.EqualsMisuse`, used by `ProcessArguments.Parse` and `ClientArguments.Parse`.
* Red, green: examples 1-9 failed first for the expected reason (no 64: the prompt read input, `-p=A()` threw
  `FormatException`, the client sent the line or opened its prompt, "-p needs a line or a script" for the `=` form
  after `-p`). Examples 10-13 passed at once: they pin behaviour that already existed since A3.
* Nits: `TextSink.Writer`'s doc was already within 120 columns and is left as is; the user guide's page list and
  README's status row are table rows and stay one line (example 18). Of `BookingConsole.cs` only the `app` param
  line was over 120 (the class summary was not); it is rewrapped. In `CommandeerApp` the `RunAsync` and
  `BuildSessionAsync` summaries and their `assemblies` params are rewrapped; other long lines there are outside the
  row.
* testing.md (example 17) and the writer-reference caveat in runs-and-scripts.md were already there: checked and kept.
* Manual checks run overnight: `--script=../scripts/smoke.cmdr` on the booking sample gave the `--script` hint and
  64 with no prompt; `-r "Help()" --timeout=5` gave the `--timeout` hint and 64; the smoke script with
  `-p --script` ran and exited 2 as its header says.
* Review (night run, 2026-12-14): no must-fix finding. Notes for the owner, still true at close:
  * `CommandeerSwitches.RemoveFrom` also drops a switch written with `=` in an app that calls only `RunAsync`, so
    `app --output=json` (or `--timeout=5`) there is left out of the configuration without a word and the prompt opens;
    only `RunOrProcessAsync` and `TryRunClientAsync` give the 64. This follows the row ("must not reach the app's
    configuration"); at close runs-and-scripts.md and the README's "Changed" section say so.
  * The `=` check runs on every argument a switch has not taken as its value, so an app value spelled like
    `--output=json` after one of the app's own `--name` arguments (`--title --output=json`) gives 64. The guide
    already says an app value must not be spelled like a switch; accepted.
  * A value taken by `--pid`, `--timeout` or `--script` is never checked for `=`: `-p A() --pid --timeout=5` reports
    `--pid works only with -r`, not the `--timeout` hint, following the slice rule that a value read for a switch is
    not checked as a switch.
  * `-r=A()` alone in an app with `TryRunClientAsync`: the client matches switches exactly and is skipped, so the 64
    comes from `RunOrProcessAsync`'s `ProcessArguments`, before anything is built (consistent with example 3).
  * Nit: `ProcessItem.cs`'s first summary line is about 124 columns, kept from the move as the slice asks
    ("unchanged"); it can be rewrapped with the other 120-column nits.
  * Fixed at close: the blank line before the `orders.cmdr` fence in runs-and-scripts.md is back, and
    `CommandeerSwitches.WithValue` now sits with the other fields, after `Process` and `Running` that its
    initialiser reads.
