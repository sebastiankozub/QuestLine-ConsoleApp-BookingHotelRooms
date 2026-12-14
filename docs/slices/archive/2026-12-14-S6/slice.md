# S6 Scripts and a second window

Status: done
Plan row: | S6 Scripts and a second window | The smoke script becomes `samples/BookingApp/scripts/smoke.cmdr`, run with `-p --script` and checked by exit code and output in a test, replacing the manual list in section 8. The README shows driving a running booking console from a second terminal with `-r`. Decided before the M3 night run (design D27, D28, D32, D33): the script holds all ten lines of section 8; the test runs it in process through the runner with a fixed clock and `--continue`, compares stdout with `smoke.expected.txt` and expects exit 2; the booking `Main` gets D26's `TryRunClientAsync` line (A3 already gave it `return await app.RunOrProcessAsync(...)` and the banner only for `RunMode.Prompt`); it maps everything with `Require(AttachChecks.SameUser)`; one end-to-end test per OS starts the built booking console with its prompt open and drives it from a second process with `-r`, and runs `-p --script smoke.cmdr --output json`. | S | A3, R3, S4 | the smoke script test and the two-process test run in CI; manual `-r` check from a second terminal, including R3's open manual check: the `-r` prompt (`Help()`, a line, a failing line, `Exit()`), `--pid` with two instances, and closing the app while the prompt waits (the next line gives 70). |

## Goal

A developer runs the booking sample's smoke check as one command (`ConsoleBookingApp --hotels hotels.json
--bookings bookings.json -p --script ../scripts/smoke.cmdr --continue`, exit 2) that CI also checks, and a user
drives a running booking console from a second terminal with `ConsoleBookingApp -r "..."` or `ConsoleBookingApp -r`.

## Out of scope

- The sample README as a full tour (commands, aliases, configuration, formatter, scripts, `-r`, where each lives):
  **S7**. S6 adds only the "From a script" and "From another window" parts.
- `-r --watch` and `MapWatchAll()` (MVP samples 1.1, 1.6): **R7**. `Bookings(H1)` exists today; `RoomBooked` events: **S1**.
- `app.Arguments<BookingArgs>()` and `AddSettingsFile` in the booking `Main` (MVP samples 1.1): **N2, P2, P8**.
  The `config.{env}.json` loading and `RequiredArgument` stay as they are.
- A WinExe client read from `CONIN$` with `| Out-Host` (R3 row 11): **D4** (weather desktop).
- Leftovers already filed: the flaky `Client_name_defaults_to_the_entry_assembly`, the exit line after an idle
  close, `ParentConsole` attaching with only stdin missing: **F13**; F12's script-file race and `-r ""` test: **F12**;
  R8's review leftovers: **F14**.
- Ctrl+C, colours, history, completion in the booking console: **S5**, **A4**, **A6**.
- Changing any framework behaviour. If the smoke script's expected output shows a framework bug, the slice records
  it under Notes and the expected file holds today's output only when that output matches plan section 8.

## Segment and rules

Segment: the booking sample only (`samples/BookingApp`), its tests, the sample README and plan section 8. No change
to `Commandeer.*` projects.

- The booking `Main` is the D26 shape: `if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;`
  first (the `int` form, R2 Notes), `return await app.RunOrProcessAsync(...)` last; the `-r` client builds nothing,
  so `-r` works without `--hotels`/`--bookings` and before any config file is read.
- Everything is mapped with `MapAttachAll().Require(AttachChecks.SameUser)` (already there since R8, D32).
- The banner is written only for `RunMode.Prompt` (D28, A3): no banner in `-p` output or JSON.
- Exit codes are D27's: 0, 1, 2, 70 from the outcomes, 64 for misused switches; with `--continue` the first
  failure's code (the smoke script's first failure is `Availability(H1, 2027, SGL)`, a parse error, so 2).
- OS-specific behaviour is tested on the OS that has it (D33); the two-process tests run on both CI jobs.
- Persistence and display stay in the app; framework tests do not reference `samples/` (the new tests live in
  `ConsoleBookingAppTest`).
- Every public and internal member gets `///` docs (CLAUDE.md); new test-only seams in the sample are `internal`.

## Examples

Tests in `samples/BookingApp/ConsoleBookingAppTest`. `SmokeScriptTests` runs the app in process; `TwoProcessTests`
starts the built `ConsoleBookingApp` as real processes (`dotnet ConsoleBookingApp.dll ...` from the test output
folder, `DOTNET_ENVIRONMENT=dev`, working folder the test output folder, `--pid` always given so an instance left
open on the machine is never picked).

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `scripts/smoke.cmdr` with the ten lines of plan section 8 in order (comment lines allowed), the booking app built as `Main` builds it, a fixed clock (`FakeTimeProvider`, a fixed local date) and its console output on a `StringWriter` | `--hotels hotels.json --bookings bookings.json -p --script smoke.cmdr --continue` through `RunOrProcessAsync` | stdout equals `scripts/smoke.expected.txt` (line endings normalised to `\n`); no banner; exit 2 | `SmokeScriptTests.Smoke_script_gives_the_expected_output` || [x] |
| 2 | as row 1 | the same without `--continue` | stdout is the expected output up to and including the `Availability(H1, 2027, SGL)` failure and nothing after it; exit 2 | `SmokeScriptTests.Smoke_script_stops_at_the_first_failure_without_continue` || [x] |
| 3 | `smoke.expected.txt` | read against plan section 8 | each line's text matches what section 8 says it shows (`✓` and the usage table with `Availa`, the 30-day search from the fixed tomorrow, `20270115  2`, three lines of 3, the `[Parse]` error with usage, `[NotFound]`, the `Try Help()` line, `Did you mean Search?`, the hotels table); `Exit()` writes nothing | by hand, once, when the expected file is written || [x] |
| 4 | no booking instance needed | a real process `ConsoleBookingApp -r --continue` (no `--hotels`, no `--bookings`, no `DOTNET_ENVIRONMENT`) | exit 64, stderr names `--continue`, nothing about `hotels` or a config file: the client line comes before the builder | `TwoProcessTests.Client_line_runs_before_the_app_is_built` || [x] |
| 5 | a real process `ConsoleBookingApp --hotels hotels.json --bookings bookings.json` with stdin redirected and kept open, its stdout showing the prompt `booking> ` | a second process `ConsoleBookingApp -r "Hotels()" --pid <pid>` | the second exits 0 with one JSON line on stdout: `"kind":"result"`, the line `Hotels()`, a value holding `H1`; the first process's stdout shows the hotels table for that remote line | `TwoProcessTests.Second_process_drives_the_running_console` || [x] |
| 6 | as row 5 | `-r "Search(ZZ, 5, SGL)" --pid <pid>`, then `Exit()` on the first process's stdin | the client exits 1 with a JSON line whose error code is `NotFound`; the first process is still running after the client exits and ends with 0 after `Exit()` | `TwoProcessTests.Second_process_drives_the_running_console` || [x] |
| 7 | no instance needed | a real process `ConsoleBookingApp --hotels hotels.json --bookings bookings.json -p --script <smoke.cmdr> --continue --output json` | exit 2; stdout is nine lines, each a JSON object whose `line` is the script's line in order (`Exit()` gives none, D29); no banner | `TwoProcessTests.Smoke_script_runs_in_a_process_with_json_output` || [x] |
| 8 | the booking console with its prompt open in one terminal | in a second terminal `ConsoleBookingApp -r`, then `Help()`, `Search(H1, 30, SGL)`, `NoSuchCommand()`, `Exit()` | the prompt `ConsoleBookingApp[<pid>]> `, a JSON reply per line (`Help()` lists only mapped commands), the first terminal shows the outcomes of the remote lines in booking text, and keeps running after `Exit()` | by hand (two terminals; R3 row 12) | [ ] |
| 9 | two booking consoles running; then one closed while a `-r` prompt waits on it | `ConsoleBookingApp -r "Hotels()"`; `-r --pid <one>`; at the prompt a line after closing that app | exit 64 naming both pids; the prompt drives the chosen one; "The running app closed the connection." and exit 70 | by hand (R3 open manual check) | [ ] |
| 10 | the sample README | read as written | it shows the smoke script run (`-p --script scripts/smoke.cmdr --continue`, exit codes) and driving a running console from a second terminal with `-r "line"` and `-r`; every command in it runs as written from the folder it names | by hand || [x] |

## Approach

1. `samples/BookingApp/ConsoleBookingApp/ConsoleBookingAppEntry.cs`: add
   `if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;` as the first statement of
   `Main`. Split the builder part of `RunAsync` into an `internal` method the tests call (for example
   `CreateApp(string[] args, ...)` returning the configured `CommandeerApp`), with a way for a test to set
   `app.Console.Output` before `BookingConsole.Configure` captures it and to give the environment name (today read
   from `DOTNET_ENVIRONMENT`) without setting a process-wide variable. Keep `Console.OutputEncoding = UTF8` in the
   real run only, not in the seam, so tests don't change the global console. `Main` behaves as before.
2. `samples/BookingApp/scripts/smoke.cmdr` (new): the ten lines of plan section 8, in order, with a `#` header
   comment saying how to run it.
3. `samples/BookingApp/ConsoleBookingAppTest/ConsoleBookingAppTest.csproj`: link `..\scripts\smoke.cmdr` and
   `..\scripts\smoke.expected.txt` into the output (`scripts\`), copied if newer.
4. `ConsoleBookingAppTest/SmokeScriptTests.cs` (new): rows 1 and 2 red first (no script yet), then
   `smoke.expected.txt` (new, `samples/BookingApp/scripts/`): write it from the run's output only after checking
   each line against plan section 8 (row 3). Replace `TimeProvider` after the app's own registration (last wins).
   Make sure the file keeps the UTF-8 `✓`/`✗` (lessons: check the bytes).
5. `ConsoleBookingAppTest/TwoProcessTests.cs` (new): rows 4 to 7. Start processes with `ProcessStartInfo`
   (`dotnet`, the `ConsoleBookingApp.dll` path next to the test assembly; check that the referenced exe's
   `.runtimeconfig.json` is copied, else run it from the ConsoleBookingApp project's own output folder), stdout and
   stderr read asynchronously, a generous timeout and a kill in `finally` so a failed test never leaves the console
   running (lessons: a running sample locks the build). Wait for `booking> ` on the first process's stdout before
   the `-r` client starts. No `[Platform]`: the same tests run on the Linux and Windows CI jobs.
6. `samples/BookingApp/README.md`: replace the "Planned polish" mention of S6 with two short sections, "From a
   script" (the `-p --script ../scripts/smoke.cmdr --continue` run from `ConsoleBookingApp`, the exit codes, that a
   test compares the output with `smoke.expected.txt`) and "From another window" (`-r "Hotels()"`, `-r` prompt,
   `--pid`, `Exit()` leaves the app running; same user only).
7. `docs/commandeer-implementation-plan.md` section 8: the list of commands becomes a pointer to
   `samples/BookingApp/scripts/smoke.cmdr` and `smoke.expected.txt`, with the one-line run command and the expected
   exit 2; keep the build/test lines. (The section header text "From S6 on" stays true.)

Nothing is deleted except the manual command list in plan section 8, which moves into the script and its expected file.

## Docs

- `samples/BookingApp/README.md`: "From a script" and "From another window" (step 6).
- `docs/commandeer-implementation-plan.md` section 8 (step 7); ticking S6 and the M3 row is `slice-close`'s.
- No change to `Commandeer.Console/README.md`, the design doc, the CQRS doc or `docs/user-guide` (no public
  framework behaviour changes); `slice-close` updates the README's status line.

## Manual check

- `dotnet build`, `dotnet test` (0 warnings).
- From `samples/BookingApp/ConsoleBookingApp/bin/Debug/net8.0` with `DOTNET_ENVIRONMENT=dev`:
  `ConsoleBookingApp --hotels hotels.json --bookings bookings.json -p --script <repo>/samples/BookingApp/scripts/smoke.cmdr --continue; $LASTEXITCODE`
  gives the expected output (today's dates in the `Search` line) and 2.
- The same script piped into the prompt (`Get-Content smoke.cmdr | ConsoleBookingApp --hotels ... --bookings ...`)
  shows the banner once and the same outcomes as before.
- Rows 8 and 9 in two terminals.

## Notes

- Decided overnight: the two-process tests (rows 4 to 7) are one set of tests without `[Platform]`, run by both the
  Linux and the Windows CI jobs, because D33 asks for "one end-to-end test per OS" and both jobs already build and
  test `ConsoleBookingAppTest` (`Commandeer.Ci.slnf` and `Commandeer.sln`); the OS-specific pipe code under them is
  already covered by `[Platform]` tests in `Commandeer.Cmd.Tests`.
- Decided overnight: the `-r` lines in the tests always pass `--pid`, because a booking console left open on the
  machine (lessons) would otherwise make the client exit 64 for two instances.
- Decided overnight: the real-process `-p --script --output json` run (row 7) checks the shape (nine JSON lines in
  script order, exit 2) and not the text, because its `Search` line depends on today's date; the exact output is
  row 1's, in process with a fixed clock, as the plan row says.
- Decided overnight: `Main` uses `return Environment.ExitCode;` after `TryRunClientAsync`, not D26's bare `return;`,
  because the booking `Main` returns `int` and R2's Notes record that form for such apps (MVP samples 1.1 uses it).
- Examples approved overnight (night run, .claude/autonomous.md): they follow the plan row, design D26, D27, D28,
  D29, D32 and D33, MVP samples 1.5 and 1.6, and the slice rules. 10 rows, four by hand (rows 3, 8, 9, 10).
- Row 3 checked overnight: `smoke.expected.txt` was written from the in-process run (fixed clock 2027-01-10 12:00 UTC,
  so `Search` shows `(20270111 - 20270209,2),`) and each line matches plan section 8; `Exit()` writes nothing. Help
  also lists the sample's `QueryAutoAdded()` and `TestCommand()` (`Handlers/Samples.cs`), as it does today.
- Row 10 checked overnight: the README's `-p --script` run gives the expected output and exit 2 from
  `ConsoleBookingApp`; with a console running (started with stdin redirected), `dotnet run --no-build
  --no-launch-profile -- -r "Hotels()"` gave one JSON reply and 0, and the `-r` prompt fed `Help()`,
  `Search(H1, 30, SGL)`, `NoSuchCommand()`, `Exit()` printed `ConsoleBookingApp[<pid>]> ` and a reply per line, and the
  console kept running. The README uses `--no-build` for `-r` because a running console holds its build output (lessons).
- Rows 4 to 6 were red without the `TryRunClientAsync` line (row 4: exit 1, "Missing required argument --hotels";
  row 5: no hotels table in the console); row 7 passed at once, as `-p --script --output json` already worked.
- Seen overnight, not changed (out of scope): the `-r` reply for `Search` shows its periods as `{}`, because
  `RoomAvailabilityServiceResult` is a struct with public fields, which the JSON standard does not write; and a remote
  `NoSuchCommand()` does not show in the running console, as `docs/user-guide/attach.md` ("Not mapped") says.
  Piping `smoke.cmdr` into the prompt gives one `✗ Invalid command format` per `#` line, as the prompt does not skip
  comments; `Get-Content smoke.cmdr | Where-Object { $_ -notmatch '^#' } | ...` shows the banner once and the same
  outcomes as before.
- Open manual check (overnight): row 8 in two real terminals: `ConsoleBookingApp -r`, then `Help()`,
  `Search(H1, 30, SGL)`, `NoSuchCommand()`, `Exit()`; the prompt, a JSON reply per line, the first terminal shows the
  remote outcomes in booking text and keeps running.
- Open manual check (overnight): row 9: two booking consoles, `ConsoleBookingApp -r "Hotels()"` exits 64 naming both
  pids, `-r --pid <one>` drives the chosen one, and closing that app while the prompt waits gives "The running app
  closed the connection." and exit 70 on the next line.
- Closed overnight (2026-12-14, night run): `dotnet build` 0 warnings, `dotnet test` green (Commandeer.Cqrs.Abstractions.Tests
  25, Commandeer.Architecture.Tests 16, WeatherDesktopTest 12, WeatherSampleTest 29, BookingAppTest 4,
  Commandeer.Console.Tests 151, ConsoleBookingAppTest 82, Commandeer.Cmd.Tests 149; the Linux-only cases skipped on
  Windows); the smoke script is now row 1's test; no `*.json.saved` files. Rows 8 and 9 stay open (above), so the plan
  row's manual part is still the owner's.
- Review (night run): nothing to fix before closing. Rows 1, 2 and 4 to 7 each check what the row says (the exact
  expected text, the prefix up to the parse error, exit codes 2, 64, 0, 1 and 0, no banner, nine JSON lines in script
  order, the running console alive after the client exits); no test is bent to pass. Scope matches the slice: nothing
  under `Commandeer.*` changed, and the out-of-scope items (R7, N2/P2/P8, S5/S7) are untouched. Approach steps 1 to 7
  are all present; `AppProcess` is `internal sealed`, every new member has `///` docs, the test fixtures are
  `public class` like 36 of the 39 existing ones; no `docs/user-guide` change, as no public framework behaviour changed.
- Review: `smoke.expected.txt` is UTF-8 without a BOM and starts with the `✓` bytes e2 9c 93 (lessons: check the
  bytes); `.gitattributes` has `* text=auto` and the test normalises line endings, so a CRLF checkout is fine. The
  comment on `SmokeScriptTests.Now` (local and UTC date agree) holds on every machine because `FakeTimeProvider` gets
  `localOffset` `TimeSpan.Zero` (`Fakes.cs`), not the machine's zone.
- Review, filed as F15: `SmokeScriptTests.SetUp` calls `Directory.SetCurrentDirectory(Folder)` for the whole test
  process and never restores it (harmless today: no test depends on the working folder and nothing is
  `Parallelizable`; restore it in TearDown, or give `CreateApp` a base path); row 5 accepts `HotelCalifornia`
  anywhere in the first process's stdout as the hotels table (nothing before prints it; the header line would tie it
  to the table); `ConsoleBookingAppEntry` is a non-sealed `internal class` with only static members (pre-existing);
  and the two "Seen overnight" items above (`Search` periods as `{}` in JSON, the prompt not skipping `#` lines).
- Review, checked and not filed: the note that `AppProcess` (line 145) could leave a stray `\r` when a `\r\n` pair
  is split across two reads does not hold: `StringBuilder.Replace` runs on the whole builder after each append, so the
  pair is joined and replaced when its second half arrives; only a trailing `\r` can wait for the next read.
