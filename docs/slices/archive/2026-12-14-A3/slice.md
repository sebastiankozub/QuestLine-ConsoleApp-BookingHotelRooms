# A3 `-p` runs and scripts

Status: done
Plan row: | A3 `-p` runs and scripts | `app -p "line"` (repeatable, in order) and `app -p --script <file> [--continue]` run lines in this new process and exit; exit codes 0, 1, 2, 70 from each `SessionOutcome`. One runner (lines in, outcomes to the sinks, exit code out) serves `-p` here and `-r` in R2. The earlier `run`/`script` keywords and the short form `app Search H1 30 SGL` are not used (design D16). Ctrl+C in these runs comes with A2. Decided before the M3 night run (design D26–D29): the app ends `Main` with `return await app.RunOrProcessAsync(assemblies);` (Cmd; `RunAsync` stays the prompt only); misused switches exit 64 with a message on stderr before anything is built; lines stop at the first failure unless `--continue`, which exits with the first failure's code; `#` lines and blank lines in a script are skipped; `RunMode` (`Prompt`, `Process`, `Embedded`) is registered in DI, and the booking banner is written only for `Prompt`; `CloseAsync` runs at the end of a `-p` run, but JSON on stdout leaves the exit outcome out. | M | H2b | tests per form and exit code; shell examples in the README. |

## Goal

An app developer ends `Main` with `return await app.RunOrProcessAsync();`, and a user (or a CI job) can then run
`app -p "line"` (repeated) or `app -p --script file [--continue]` in a new process, get the app's own output for each
line and an exit code that says how it went (0, 1, 2, 70; 64 for misused switches), while `app` alone still opens
the prompt.

## Out of scope

- `--output json` replacing the app's console text: **A9**. A3 only keeps the JSON default (no output attached) and
  leaves its exit outcome out. `--output` is not parsed in A3.
- `-r`, `--running`, `--pid` and `CommandeerAttach.TryRunClientAsync`: **R2** (R3 for the `-r` prompt). A3 only
  rejects `-p` together with `-r`, and `-r` reaching `RunOrProcessAsync` (see example 6).
- The attach pipe, `EnableAttach`, mapping and caller identity: R1, R8.
- Ctrl+C during a `-p` run: **A2**.
- `samples/BookingApp/scripts/smoke.cmdr`, `smoke.expected.txt`, the in-process smoke test, the two-process tests
  and the `TryRunClientAsync` line in the booking `Main`: **S6**.
- Session variables (`$name = ...`, `$_`) in scripts: **A11**.
- Startup-argument records (`app.Arguments<T>()`) and settings helpers from MVP 1.1: N2, P2, P8.
- The old `run`/`script` keywords and the short form `app Search H1 30 SGL`: dropped by D16, not built.

## Segment and rules

Layer: app (Console and Cmd), plus the booking sample.

- `Commandeer.Cmd` holds the runner, the switch parsing and `RunOrProcessAsync` (N3, D26). Console gets only the
  seam: `RunMode`, the raw arguments, building a session with a given mode and outputs (`InternalsVisibleTo`
  already exists). Console must not reference Cmd; `Commandeer.Architecture.Tests` already checks it.
- The framework never writes to the console itself, except the JSON default (H2b) and the 64 message on stderr,
  which D27 asks for.
- Misused switches fail before anything is built: no services, no `OnStart`.
- Handlers return expected failures as a failed `Result`; a handler that throws gives `Unexpected`, exit 70 (D12).
- Params and cqrs don't reference each other. Framework tests do not reference `samples/`.
- Request types in test classes stay private unless a test runs them as commands (lessons: test assemblies are
  scanned as apps); `Commandeer.Cmd.Tests` passes its own types or assembly to the runner explicitly.
- Every public and internal member gets XML docs; new types are `internal sealed` unless the app needs them.

## Examples

Cmd tests live in `Commandeer.Cmd.Tests/ProcessRunTests.cs` (class `ProcessRunTests`) unless named otherwise. They
call `RunOrProcessAsync` through an internal overload that takes the stderr writer, with a recording output and
`app.Console.Output` set to a `StringWriter`.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | an app with a recording output and a prompt set | `-p "Note(x)"` (and the long form `--process "Note(x)"`) | the line runs, the output gets its outcome and then one exit outcome (`CloseAsync`), no prompt is written, nothing is read from `Input`, exit code 0 | `ProcessRunTests.OneLine_RunsWithoutPromptAndExitsZero` | [x] |
| 2 | the same app | `-p "Fail()"`, `-p "Bad("`, `-p "Boom()"` (handler throws), `-p "Help()"`, `-p "Exit()"` | exit codes 1, 2, 70, 0, 0, each taken from the line's `SessionOutcome` (failed result 1, parse error 2, `Unexpected` 70) | `ProcessRunTests.ExitCode_FollowsTheOutcome` | [x] |
| 3 | the same app | `-p "Note(a)" -p "Fail()" -p "Note(b)"` | lines run in order and stop at the first failure: `Note(b)` never runs; exit 1; the exit outcome still reaches the output | `ProcessRunTests.RepeatedLines_StopAtTheFirstFailure` | [x] |
| 4 | the same app | `-p "Bad(" -p "Fail()" -p "Note(b)" --continue` | every line runs; exit 2, the **first** failure's code | `ProcessRunTests.Continue_RunsEveryLineAndExitsWithTheFirstFailure` | [x] |
| 5 | a script file with a blank line, `# comment`, `  # indented comment`, `Note(a)`, `Note(b)` | `-p --script <file>` | only `Note(a)` and `Note(b)` run, in order; exit 0 | `ProcessRunTests.Script_SkipsBlankAndCommentLines` | [x] |
| 6 | a script `Fail()`, `Exit()`, `Note(c)` | `-p --script <file> --continue` | `Exit()` ends the script: `Note(c)` never runs, the exit line adds no failure, exit 1 (the earlier failure's code) | `ProcessRunTests.Script_ExitEndsItAndKeepsTheFailure` | [x] |
| 7 | an app with an `OnStart` that records it ran | `-p`; `-p --script`; `-p --script missing.cmdr`; `-p "X()" -r "Y()"`; `--script f.cmdr`; `-p "X()" --script f.cmdr`; `-p --script a.cmdr --script b.cmdr`; `--continue`; `-r "X()"` | exit 64, a message on stderr naming the switch (for `-r`: that `-r` needs `CommandeerAttach.TryRunClientAsync(args)` first in `Main`), `OnStart` never ran, the output got nothing | `ProcessRunTests.MisusedSwitches_Exit64BeforeAnythingIsBuilt` | [x] |
| 8 | an app with no output attached | `-p "Note(x)" -p "Note(y)"` | `app.Console.Output` holds exactly two JSON lines (H2b's standard), no exit outcome line and no prompt | `ProcessRunTests.JsonDefault_LeavesTheExitOutcomeOut` | [x] |
| 9 | an app with `Input` holding `Note(x)` | no `-p` (only app arguments such as `--name v`) | the prompt runs as `RunAsync` does (prompt written, line read), exit code 0 | `ProcessRunTests.WithoutP_RunsThePrompt` | [x] |
| 10 | an `OnStart` that reads `RunMode` from the services | `RunAsync`; `BuildSessionAsync`; `RunOrProcessAsync` with `-p`; `RunOrProcessAsync` without it | `Prompt`; `Embedded`; `Process`; `Prompt` | `CommandeerAppTests.RunMode_IsRegisteredForTheHost` (first two), `ProcessRunTests.RunMode_IsProcessOnlyForP` (last two) | [x] |
| 11 | `CreateBuilder(["--hotels", "h", "-p", "--script", "f", "--continue", "--bookings", "b"])` | `RequiredArgument("bookings")` and `RequiredArgument("hotels")` | `b` and `h`: Commandeer's own switches (and the values of `--script`) are left out of the app's arguments | `CommandeerAppTests.RequiredArgument_SkipsCommandeerSwitches` | [x] |
| 12 | the booking app wired as `BookingConsole.Configure` does | a `-p "Hotels()"` run; a prompt run | the `-p` output is the hotels table without the banner; the prompt run still starts with the banner once | `BookingTextFormatterTests.Banner_IsNotWrittenForAProcessRun` (new), `Banner_IsWrittenOnceAtStartup` (kept) | [x] |
| 13 | the built booking console | the shell lines under **Manual check** | output and `$LASTEXITCODE` as written there | by hand | [x] |

## Approach

1. `Commandeer.Console/RunMode.cs` (new): `public enum RunMode { Prompt, Process, Embedded }` with XML docs (D28).
2. `Commandeer.Console/Core/CommandeerSwitches.cs` (new, internal): the switch names Commandeer owns (`-p`,
   `--process`, `-r`, `--running`, `--script`, `--continue`, `--output`, `--pid`) and which take a value, so
   `CreateBuilder` can leave them out of the app's configuration and Cmd parses the same list.
3. `Commandeer.Console/CommandeerApp.cs`: keep the raw arguments (internal), build the configuration from the
   arguments without Commandeer's switches, register `RunMode` in `StartAsync` (`RunAsync` Prompt,
   `BuildSessionAsync` Embedded), and an internal way for Cmd to build a session with `RunMode.Process` and its
   own outputs (the app's outputs, or the JSON default on `Console.Output`). Update the class and method docs
   (`RunAsync` stays the prompt only).
4. `Commandeer.Cmd/ProcessArguments.cs` (new, internal): parses the raw arguments into lines and scripts in order
   plus `--continue`, or a 64 message; checks script files exist. Each `-p` is followed by a line or by
   `--script <file>`.
5. `Commandeer.Cmd/ExitCodes.cs` (new, internal): 0, 1, 2, 64, 70 and the mapping from a `SessionOutcome`.
6. `Commandeer.Cmd/ProcessRunner.cs` (new, internal): lines in, each through `ExecuteAsync`, stop at the first
   failure unless continuing, `Exit()` stops, `CloseAsync` at the end, exit code out. Written so R2 can feed it the
   client's lines.
7. `Commandeer.Cmd/ExitOutcomeFilter.cs` (new, internal): wraps the stdout JSON default so it leaves exit outcomes
   out (D29); A9 will reuse it.
8. `Commandeer.Cmd/CommandeerAppExtensions.cs` (new, public static): `RunOrProcessAsync(this CommandeerApp app,
   params Assembly[] assemblies)` returning `Task<int>`, plus the internal overload with the stderr writer.
9. Tests: `Commandeer.Cmd.Tests/ProcessRunTests.cs`, `Commandeer.Console.Tests/CommandeerAppTests.cs` (examples
   10, 11). Keep `CmdPackageTests`.
10. Booking sample: `ConsoleBookingApp.csproj` references `Commandeer.Cmd`; `ConsoleBookingAppEntry.Main` returns
    `await app.RunOrProcessAsync(...)` (startup failures still exit 1 through its catch); `BookingConsole.Configure`
    writes the banner only when `RunMode` is `Prompt`. Test in `BookingTextFormatterTests` (example 12).
11. Docs (below).

Deletes: nothing in the framework. The booking `Main`'s fixed `return 0` goes.

## Docs

- `docs/user-guide/`: a new page `runs-and-scripts.md` (forms, script file rules, exit codes, `--continue`, output
  in a `-p` run, `RunMode`), linked from `docs/user-guide/README.md`'s page list and the packages table (Cmd);
  `getting-started.md` ends `Main` with `RunOrProcessAsync`.
- `Commandeer.Console/README.md`: the Cmd row (no longer empty), shell examples for `-p` and `--script` with
  `$LASTEXITCODE`, status table and "Changed" list.
- `docs/commandeer-framework-design.md`: 8 "Current state" and 6.3 only if the built behaviour differs (it should
  not).
- No change to `docs/commandeer-cqrs.md`.

## Manual check

Smoke script (plan section 8) at the prompt, unchanged output. Then from
`samples/BookingApp/ConsoleBookingApp` after `dotnet build`:

```powershell
$env:DOTNET_ENVIRONMENT = "dev"                     # config.dev.json, as the launch profile sets it
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p "Hotels()"
echo $LASTEXITCODE                                   # 0, the hotels table, no banner
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p "Hotels()" -p "Search(ZZ, 5, SGL)" -p "Hotels()"
echo $LASTEXITCODE                                   # 1, the table once, then the NotFound line
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p "Availability(H1, 2027, SGL)"
echo $LASTEXITCODE                                   # 2
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p --script <scratch>.cmdr --continue
echo $LASTEXITCODE                                   # first failure's code
dotnet run --no-build --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p
echo $LASTEXITCODE                                   # 64, message on stderr
```

## Notes

- Decided overnight: each `-p` takes either a line or `--script <file>`, and they run in the order given
  (`-p "A()" -p --script f.cmdr` runs `A()` then the file), because design 6.3 and D27 describe `-p --script` as
  the script form of `-p` and say only that `-p` without a line or `--script` is misuse.
- Decided overnight: Commandeer's own switches and their values are left out of what `RequiredArgument` reads,
  because D26 has the app read its arguments (`RequiredArgument("hotels")`) before `RunOrProcessAsync` sees `-p`,
  and the configuration's command-line parser would otherwise take the token after `--continue` as its value
  (`--continue --bookings b` would lose `--bookings`).
- Decided overnight: A3 gives the booking `Main` its `RunOrProcessAsync` line and the banner rule, and S6 adds the
  `TryRunClientAsync` line with R2, because the A3 row asks for the booking banner only at `Prompt` and for shell
  examples, which need the sample to accept `-p`.
- Decided overnight: `RunOrProcessAsync` sits in a public static class `CommandeerAppExtensions` in namespace
  `Commandeer.Cmd`, because D26 names the method as a Cmd extension on `CommandeerApp` and an app calls it as an
  extension, never by the class name.
- Decided overnight: `-r` reaching `RunOrProcessAsync` exits 64 with a message that `CommandeerAttach.TryRunClientAsync(args)`
  must come first in `Main`, because D26 puts the `-r` client before the builder, so `-r` arriving here means
  that line is missing.
- Decided overnight: `Cancelled` and every other failed result exit 1, only `Unexpected` exits 70, because 6.3
  maps "failed result" to 1 and "unexpected" to 70; Ctrl+C behaviour is A2's.
- Decided overnight: an exception while building (a missing handler, a failing `OnStart`) propagates from
  `RunOrProcessAsync` as it does from `RunAsync`; the booking `Main` turns it into exit 1 as today, because D27
  gives 64 only to misused switches and nothing asks for a new code.
- Examples approved overnight (night run, `.claude/autonomous.md`): they follow the plan row, D26-D29 and design 6.3.
- Decided overnight: `--output` and `--pid` are passed over with their values in A3 (left out of `RequiredArgument`,
  not checked by the runner), because the slice leaves `--output` to A9 and `--pid` to R2, and D27's 64 cases for
  them need those slices' behaviour.
- Decided overnight: `Exit()` given with `-p` (not only in a script) also ends the run, and an exit outcome never
  counts as a failure, because D27 says `Exit()` ends the run and adds no failure, and one runner serves lines and scripts.
- The internal seam in Console is `CommandeerApp.Arguments`, `CommandeerApp.Outputs` and
  `CommandeerApp.BuildHostSessionAsync(RunMode, outputs, assemblies)`; it is not called `BuildSessionAsync` so the
  public method's `<see cref>`s stay unambiguous.
- Manual check (example 13) run overnight from Git Bash with `$?` in place of `$LASTEXITCODE`: `-p "Hotels()"` 0, the
  table without the banner; `Hotels()`, `Search(ZZ, 5, SGL)`, `Hotels()` 1 after the NotFound line; `Availability(H1,
  2027, SGL)` 2; a scratch script with comments, a blank line, a NotFound and a parse error under `--continue` 1, every
  line shown; `-p` alone 64 with the message on stderr. The prompt smoke script gave the expected output.
- Fixed after review: any `--script` not consumed as `-p --script <file>` is misuse (64, naming `--script`), also
  when other `-p` items exist, so `-p "X()" --script f.cmdr` and `-p --script a.cmdr --script b.cmdr` no longer
  drop a script and exit 0 (Approach step 4; example 7 gained both cases).
- Reviewers found nothing that must be fixed before the close; examples 1-12 assert what they say, scope and
  conventions match the slice, and nothing out of scope was built.
- Open after review (A9): `--output` and `--pid` always take the next argument as their value, even `-p`, so
  `app --output -p "X()"` runs the prompt with exit 0 and no message. A9 makes `--output` without `json` (also
  followed by a switch) exit 64, as D27 says; the A9 row in the plan says so now.
- Open after review: both parsers (`ProcessArguments`, `CommandeerSwitches`) scan every argument, so an app value
  spelled like a switch (`--title -p`, `--mode --continue`) is taken as Commandeer's. Rare; runs-and-scripts.md
  now says app values must not look like Commandeer's switches.
- Open after review: the `--name=value` and `/name value` forms that `AddCommandLine` accepts are not recognised
  for Commandeer's switches (`-p --script=f.cmdr` exits 64 "-p needs a line or a script"; `--output=json` reaches
  the app's configuration). runs-and-scripts.md now says only the separate-argument form is supported.
- Open after review (theoretical race): a script file is checked when the arguments are parsed but read during the
  run; if it disappears in between, `FileNotFoundException` propagates after the session is built, `CloseAsync`
  is skipped and the sinks get no exit outcome.
- Fixed at close: `ProcessRunTests.LineThenScript_RunInTheOrderGiven` and `ExitLine_EndsTheRun` pin down the
  documented order of `-p "A()" -p --script f.cmdr` and an `Exit()` given with `-p`; the "one line in, one JSON
  line out" wording (runs-and-scripts.md, README 2.7) now leaves `Exit()` out, which writes no JSON line (D29);
  the user guide's Next links run output-and-prompt, runs-and-scripts, embedding, dispatcher-only; testing.md
  shows a `-p` run with `RunOrProcessAsync` and its exit code; the doc comments of `BookingConsole.Configure`,
  `CommandeerApp.RunAsync` and `BuildSessionAsync` are rewrapped.
- Closed overnight: `dotnet build` 0 warnings, `dotnet test` green; the smoke script at the prompt gave the
  expected output; no `*.json.saved` files.
