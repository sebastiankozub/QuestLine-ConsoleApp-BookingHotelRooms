# F17 Desktop attach review leftovers

Status: done
Plan row: | F17 Desktop attach review leftovers | Minor findings from the D4 and S6 reviews (2026-12-14), in the samples' tests. D4's tests build the session with no `SynchronizationContext` and start `dotnet WeatherDesktop.dll` (a console process), so only the manual rows check that remote lines run on the form's UI thread and that a WinExe client attaches to its parent console: add a test that builds the session under a `WindowsFormsSynchronizationContext` on an STA thread and checks that a remote line runs on that thread. `ClientProcess.ReadAsync` (WeatherDesktopTest) and `AppProcess` (ConsoleBookingAppTest) replace `\r\n` chunk by chunk, so a pair split across two reads leaves a stray `\r`, and `ClientProcess` rescans its whole buffer on each read: normalise the line endings once, when the text is read. Nits: `WeatherDesktopTest/Clock.cs` also holds `FakeTimeProvider`: give it its own file; `ForecastForm.BuildSessionAsync`'s "Built on the UI thread" holds because the framework captures the context before its first await: say so; rewrap the long `WeatherDesktopApp.Create` line in samples/Weather/README.md. Decided before the M3 night run (design D34): the open manual checks of S6 and R3 that need no window become `TwoProcessTests` on both CI jobs: the `-r` prompt driven through stdin (`Help()`, a line, a failing line, `Exit()`), `--pid` with two booking consoles running (64 without it), and closing the app while the prompt waits (the next line gives "The running app closed the connection." and 70); the chart and log redrawing, the WinExe prompt reading `CONIN$` and the READMEs' commands stay manual. | S | D4, S6 | test: a remote line runs on the form's UI thread under a WinForms context; captured output keeps `\n` endings when a `\r\n` splits across reads; each nit fixed or dropped with a reason; the `-r` prompt, `--pid` with two instances and 70 after the app closed run as two-process tests on both CI jobs. |

## Goal

The samples' tests check what D4 and S6 left to a person where no window is needed: a remote line runs on the
form's UI thread, the `-r` prompt, `--pid` with two running booking consoles and the 70 after the app closed run as
real processes on both CI jobs, and captured process output never keeps a stray `\r`.

## Out of scope

- The chart and log redrawing in a real window, the WinExe prompt reading `CONIN$` from PowerShell
  (`WeatherDesktop.exe -r | Out-Host`) and the READMEs' commands as written: they stay manual (design D34), as the
  open manual checks of D4 rows 7 to 11 and S6 row 10.
- Any change under `Commandeer.*`: the framework already captures the context, picks by `--pid` and gives 70; this
  slice only adds tests and fixes the samples' test helpers. A test that finds a framework bug is red and the bug
  is fixed in the slice only if it is a sample bug; a framework bug is a new plan row.
- The `-r` reply for `Search` showing its periods as `{}` (S6 Notes): not a review leftover of D4 or S6.
- Starting `WeatherDesktop.exe` (WinExe) in a test: the parent-console attach needs a real console (manual).

## Segment and rules

Samples only: `samples/BookingApp/ConsoleBookingAppTest` (runs on the Linux and Windows CI jobs through
`Commandeer.Ci.slnf` and `Commandeer.sln`) and `samples/Weather/WeatherDesktop`, `samples/Weather/WeatherDesktopTest`
(`net8.0-windows`, Windows job only).

- Framework tests do not reference `samples/` (nothing here is a framework test).
- Two-process tests have no `[Platform]`: the same tests run on both jobs (D33, S6 Notes).
- Every `-r` test passes `--pid` except row 6's first step, which is about its absence (lessons: pipe names are
  machine-wide).
- Helpers stay `internal sealed`, every new member gets `///` docs; disposing a process kills it (lessons: a
  running sample locks the build).
- No test is changed only to pass, none is ignored.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a reader that returns `"a\r"` and then `"\nb\r\n"` in two reads | `AppProcess`'s stream copy reads it to the end | the captured text is `"a\nb\n"`: no stray `\r` | `AppProcessTests.Crlf_split_across_reads_becomes_one_newline` | [x] |
| 2 | a reader that returns `"a\rb"` and then `"c\r"` (the stream ends after a `\r`) | as row 1 | the captured text is `"a\rbc\r"`: a `\r` not followed by `\n` is kept, also the last one | `AppProcessTests.Lone_carriage_return_is_kept` | [x] |
| 3 | as row 1, for the weather client | `ClientProcess`'s stream copy reads it to the end | the captured text is `"a\nb\n"`, normalised once as it is read (`Output` and `Error` return it as is, with no `Replace` per read) | `ClientProcessTests.Crlf_split_across_reads_becomes_one_newline` | [x] |
| 4 | an STA thread running a WinForms message loop, with `WindowsFormsSynchronizationContext` current, on which the weather app is built as `ForecastForm` builds it (`WeatherDesktopApp.Create`, `BuildSessionAsync`, `EnableAttach` with `AppName = "WeatherDesktop"`, fixed clock) | the built `WeatherDesktop.dll` runs `-r "Forecast(Bergen, 2)" --pid <this process>` | the client exits 0 with one reply, and the event output's `Written` for that line ran on the STA thread (its managed thread id), not on a pool thread | `DrivenFromTerminalTests.Remote_line_runs_on_the_forms_ui_thread` | [x] |
| 5 | a booking console running with its prompt `booking> ` (stdin kept open) | a second process `ConsoleBookingApp -r --pid <pid>` with redirected stdin gets `Help()`, `Search(H1, 30, SGL)`, `NoSuchCommand()`, `Exit()`, each sent after the client's prompt shows | the client's stdout shows `ConsoleBookingApp[<pid>]> ` and three JSON replies: `Help()` a result whose commands include `Search` and `Hotels`, `Search` a result, `NoSuchCommand()` a parse error; the client exits 0 after `Exit()`; the console's stdout shows the `Search` outcome in booking text, and the console is still running | `TwoProcessTests.Prompt_drives_the_running_console_through_stdin` | [x] |
| 6 | two booking consoles running, each with its prompt open | `ConsoleBookingApp -r "Hotels()"` with no `--pid`, then `-r "Hotels()" --pid <second>` | the first client exits 64 and its stderr names both pids and `--pid`; the second exits 0 with one reply, the second console shows the hotels table and the first does not | `TwoProcessTests.Pid_chooses_between_two_running_consoles` | [x] |
| 7 | a booking console running and a `-r --pid <pid>` prompt connected to it, its prompt shown | the console gets `Exit()` and ends; then the prompt gets `Hotels()` | stderr of the client holds "The running app closed the connection." and it exits 70 | `TwoProcessTests.Prompt_gives_70_after_the_app_closed` | [x] |
| 8 | `WeatherDesktopTest/Clock.cs` holds `FakeTimeProvider` and `Clock` | the nit is fixed | `FakeTimeProvider` is in its own `FakeTimeProvider.cs`, `Clock.cs` holds `Clock` only; build and tests unchanged | by hand (review) | [x] |
| 9 | `ForecastForm.BuildSessionAsync`'s summary says "Built on the UI thread" | the nit is fixed | the summary says why that holds: it runs synchronously from `OnLoad`, and the framework captures `SynchronizationContext.Current` before its first await (`CommandeerApp.StartAsync`); row 4 is the test | by hand (review) | [x] |
| 10 | the long `WeatherDesktopApp.Create` line in `samples/Weather/README.md` | checked | already rewrapped at D4's close (D4 Notes "Fixed at close"): dropped with that reason, after checking no prose line there is over 120 characters (the long lines left are table rows and code) | by hand | [x] |
| 11 | rows 5 to 7 in `ConsoleBookingAppTest`, no `[Platform]` | the Linux and Windows CI jobs run | both run them (`ConsoleBookingAppTest` is in `Commandeer.Ci.slnf` and `Commandeer.sln`) | by hand (CI after push) | [ ] |

## Approach

1. `samples/BookingApp/ConsoleBookingAppTest/AppProcess.cs`: make the stream copy an `internal static`
   `ReadAsync(TextReader, StringBuilder)` that keeps a `\r` at the end of a chunk pending until the next chunk (or
   the end of the stream, where it is appended as is) and appends each chunk with `\r\n` turned into `\n`; no
   `Replace` on the whole builder. Add `AppProcessTests.cs` (rows 1, 2) with a small chunked `TextReader` fake.
2. `samples/Weather/WeatherDesktopTest/ClientProcess.cs`: the same copy (row 3; the test projects do not reference
   each other, so the few lines are duplicated on purpose); `Output` and `Error` return the builder as is. Add
   `ClientProcessTests.cs` with the same kind of fake.
3. `samples/BookingApp/ConsoleBookingAppTest/TwoProcessTests.cs`: rows 5 to 7, red first where the helpers lack
   something. `AppProcess` may need a wait for stderr text; add it only if a row needs it. The prompt client is an
   `AppProcess` started with `["-r", "--pid", <pid>]` (its stdin kept open); wait for its prompt text before each
   line, so the lines do not overtake the replies.
4. `samples/Weather/WeatherDesktopTest/DrivenFromTerminalTests.cs`: row 4. A dedicated STA `Thread` sets a
   `WindowsFormsSynchronizationContext`, builds the session as `StartAppAsync` does, records its thread id, and
   runs `Application.Run()` until the test ends it (`Application.ExitThread` posted on the context, then join).
   The session is disposed on that thread before the loop ends. Add `<UseWindowsForms>true</UseWindowsForms>` to
   `WeatherDesktopTest.csproj` only if the project reference does not already bring WinForms.
5. `samples/Weather/WeatherDesktopTest/Clock.cs` and a new `FakeTimeProvider.cs` (row 8).
6. `samples/Weather/WeatherDesktop/ForecastForm.cs`: the summary of `BuildSessionAsync` (row 9).
7. Row 10: check only.

Nothing is deleted except `FakeTimeProvider` moving files and the per-read `Replace` in the two helpers.

## Docs

- No change to `Commandeer.Console/README.md`, the design doc, the CQRS doc or `docs/user-guide`: no public
  behaviour changes.
- `samples/BookingApp/README.md`: unchanged (its "From another window" text stays true).
- `slice-close` ticks F17 and, with D34's split, records which manual checks of S6, R3 and D4 these tests close.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate` (build 0 warnings, all tests green).
- The smoke script still runs as before (it is `SmokeScriptTests`).
- Still the owner's (unchanged, design D34): the chart and log redrawing in the window for a line from a terminal,
  the WinExe prompt reading `CONIN$` (`.\WeatherDesktop.exe -r | Out-Host`), and the READMEs' commands as written.

## Notes

- Decided overnight: the line-ending fix keeps a trailing `\r` pending across reads instead of normalising when
  `Output` is read, because the plan row asks to "normalise the line endings once, when the text is read", and
  `AppProcess.Output` is read repeatedly by `WaitForOutputAsync`.
- Decided overnight: row 4 checks the thread of the event output's `Written` handler, because that is what the form
  draws in (`output.Written += Show; // called on the UI thread`) and the plan row asks that "a remote line runs on
  that thread".
- Decided overnight: row 6's first client passes no `--pid` and asserts 64 with both pids named rather than exactly
  "2 instances", because another booking console on the machine (an overlapping gate, lessons) would make it 3 and
  still be the behaviour under test.
- Decided overnight: row 7 closes the app with `Exit()` on its stdin rather than killing it, because that is the
  ordinary way the app closes and it disposes the attach server on both OSes; the prompt's next line then finds no
  endpoint and gives 70 (`AttachPrompt`).
- Decided overnight: the README nit (row 10) is dropped, because D4's close already rewrapped those lines (D4 Notes).
- Examples approved overnight (night run, .claude/autonomous.md): they follow the plan row, design D33 and D34, the
  S6 and D4 Notes and the slice rules. 11 rows, four by hand (8 to 11).
- Red/green record: rows 1 and 2 passed at once (the old per-read `Replace` ran on the whole builder, so a split pair
  was already joined, at the cost of rescanning it); the helper now normalises each chunk once with a pending `\r`, as
  the Approach asks. Row 3 was red (`"a\r\nb\r\n"`: `ClientProcess` normalised only when `Output` was read) and is
  green. Rows 4 to 7 passed on their first run: the framework already captures the context, picks by `--pid` and
  gives 70; they are the new two-process checks D34 asks for. Each was run four times, green every time.
- Decided overnight: row 5's "`Help()` a result" is asserted as the JSON standard's `"kind":"help"` (a success
  whose `value` lists the commands), because that is the documented kind for `Help()` (user guide
  output-and-prompt.md, attach.md); `Search` is `result` and `NoSuchCommand()` is `parseError` as written.
- `AppProcess.WaitForOutputAsync` got an optional `times` (row 5 waits for the prompt's n-th showing before each line);
  no stderr wait was needed. `WeatherDesktopTest.csproj` is unchanged: WinForms comes through the `WeatherDesktop`
  project reference.
- Row 10 checked: in samples/Weather/README.md the only lines over 120 characters are table rows (12, 20, 21) and a
  code line (35); the `WeatherDesktopApp.Create` prose is already wrapped. Dropped.
- Smoke script run by hand: exit 2, output as `smoke.expected.txt` except the date-relative `Search` line; no
  `*.json.saved` left.
- Open manual check (overnight): row 11, both CI jobs (Linux and Windows) run `TwoProcessTests` rows 5 to 7 after the
  push; only Windows was run here.
- Fixed at close (review): `ClientProcessTests` is `public sealed`, like the other test classes in WeatherDesktopTest.
- Review note (possible CI flake, not fixed): in `TwoProcessTests.Prompt_drives_the_running_console_through_stdin`
  the check that the console's stdout shows the `Search` outcome (`Does.Match(@"\(\d{8} - \d{8},\d+\)")` on
  `app.Output`) runs right after the prompt exits, without waiting: the console's stdout is copied by a separate
  async reader, so the text might not be there yet. Green 4 times (the prompt's `Exit()` and shutdown give the reader
  time); polling for the pattern, as the other tests wait with `WaitForOutputAsync`, would remove the risk.
- Review note: `Pid_chooses_between_two_running_consoles` checks the pids with `Does.Contain(pid.ToString())`, a
  substring match; a short pid could match inside a longer number. Acceptable; a whole-word match would be stricter.
- Review note (nit): `DrivenFromTerminalTests.UiThread.DisposeAsync` ignores the bool from
  `_thread.Join(ClientProcess.Timeout)`, so a message loop that never ends goes unreported (it is a background
  thread, so nothing hangs).
- Closed overnight: gate green (build 0 warnings; ConsoleBookingAppTest 87, WeatherDesktopTest 20, all projects
  green). These tests close S6's and R3's two-terminal checks (the `-r` prompt, `--pid` with two instances, 70
  after the app closed) and D4's UI-thread check at the session level; the window, `CONIN$` and README checks stay
  the owner's (design D34).
