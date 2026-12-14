# Commandeer: implementation plan

Plan for building the framework described in [commandeer-framework-design.md](commandeer-framework-design.md).

**Direction** (design, "Positioning" and "Direction"): the CQRS core makes things easier; the value is in
the layers above it: structured console tools, automation and CI with `-p`, and inspecting live apps
with `-r` and `--watch`. Each layer is usable on its own, and all share the same text-into-handlers and
output components. Commandeer does not compete as one more mediator: its own CQRS core is the default,
usable alone, and stays small and standard (separate command and query dispatch, behaviours and events,
nothing more; D1, D18). The booking app is only a sample. It runs as a console app of its own or inside any other app, which a terminal in
another window drives with `-r` (the running instance) or `-p` (a new process). ASP.NET is a first-class
host ([commandeer-aspnet.md](commandeer-aspnet.md)). Output stays the handler's C# object until a
formatter makes text of it: JSON is the built-in standard, and apps inject their own.

The work is split into a track of fixes from the December 2026 review (closed), one track per segment
(**cqrs**, **params**, split into startup arguments and command parameters, **app**), a **hosts** track
that puts the session inside any app, an **attach** track that drives a running app from another window
and covers ASP.NET, a cross-cutting track, and a packages track that ships the framework as layered NuGet packages, and a sample track with five sample apps, which show the framework in use
but are not part of it: three MVP demo apps (the booking console, a weather WinForms app with a chart, and a
weather ASP.NET app), the smallest starting point Hello Commandeer (X2), and Hotel California, a playful test app. Tracks say *what* a slice belongs to; the milestones in section 4
say *when*, each ending in something a user can do that they could not do before.

## 1. How the work is organised

* **Tracks** follow the segments, so each slice touches one segment where possible.
* **Slices** are small vertical pieces. Each slice:
  * is deliverable on its own branch or commit,
  * leaves `dotnet build` and `dotnet test` green,
  * keeps the booking sample (`samples/BookingApp`) runnable (checked with the smoke script in section 8),
    and the other samples building,
  * names what it deletes, so no old and new approaches live side by side for long.
* **Sizes** are relative effort for one developer: **S** ≈ half a day, **M** ≈ 1–2 days,
  **L** ≈ 3–5 days. They are for ordering and spotting oversized slices, not commitments.

### Definition of done (every slice)

1. Tests for new behaviour, including failure paths, and every new test seen failing against the old
   behaviour where that makes sense.
2. `dotnet build` has 0 warnings in the touched projects. `dotnet test` is green.
3. The sample app smoke script (section 8) gives the expected output.
4. `Commandeer.Console/README.md`, the design doc and the user guide (`docs/user-guide`) are updated if
   behaviour or public API changed; new public members have XML docs.
5. One commit (or a small series) with a message that says what and why.

---

## 2. Done so far

| Area | What |
|---|---|
| shared | `Commandeer.Cqrs.Abstractions`: `Result`, `Result<T>`, `Error`, `Unit`, request and handler contracts, `IValidator<T>` (to be replaced by FluentValidation in C4), `IDispatcher`, `DateRange` |
| cqrs | `Commandeer.Cqrs`: `ICommandDispatcher` and `IQueryDispatcher` next to the general `IDispatcher`, one instance (C0); dispatcher with a DI scope per request, cached invokers, validators, `SendAsync(object)`, handler scanning |
| params | line parser, command registry with names and aliases, positional binder with `IParsable<T>`, enums, nullable and optional parameters, `RequiredArgument` |
| app | `CommandeerApp`, `IConsoleShell`, `Help`, `Exit`, `OnStart`; the booking sample's `BookingShell` writes all output |
| app (H1) | host-neutral `ICommandSession`: `ExecuteAsync(line, ct)` returns a `SessionOutcome` (line, kind, request, `Result`); `Commands` (read-only, built-ins last); `IsClosed` after `Exit()`. The prompt loop is the console host on top of it; the session sends the requests and the shell's `ShowResult` only shows them. Only the caller's own cancellation passes through the session and the dispatcher; a handler's own timeout is `Unexpected` |
| errors (C1) | `Error.Conflict`, `Forbidden`, `Cancelled`; every factory takes optional `ErrorDetail(Field, Message)`s (empty field = the whole request), `Details` never null; `ToString` lists each detail on its own indented line; `Error`, `Result`, `Result<T>` and so `SessionOutcome` compare by value (a result's value by its own `Equals`) |
| names (N1) | the framework is **Commandeer**: projects, assemblies and root namespaces carry the package names (`Commandeer.Cqrs.Abstractions`, `Commandeer.Cqrs`, `Commandeer.Console`), `CommandeerApp` and `AddCommandeerCqrs`; `Commandeer.Architecture.Tests` fails when an assembly references one above it in design 2.2, or when a framework assembly has no row in the rule |
| app (H2a) | outputs: the session passes every `SessionOutcome` but blank ones to each attached `IOutputSink`, in order (`app.AddOutput(sink)`); `TextSink` with the app's own `IOutputFormatter` (`app.AddTextOutput(writer, formatter)`), several at once. `Help()`'s value is the command list; `CloseAsync()` sends one exit outcome at the end of input. An output that throws gets the outcome again as `Unexpected`; once a line has run its outcome reaches every output, even if the caller cancels. `IConsoleShell` and `RunAsync<TShell>` are gone: `RunAsync(assemblies)` (the entry assembly by default), the prompt is `app.Console.Prompt` written to `app.Console.Output`, and the console host no longer catches (a session fault ends `RunAsync`). No output attached fails at startup until H2b. The booking shell is `BookingTextFormatter`, its output byte for byte unchanged |
| app (H2b) | the JSON standard: `JsonFormatter` writes each outcome as one JSON object per line (`line`, `kind`, `request`, then `value` or `error` with code, message and `details`, always present); camelCase, enums as names, `DateOnly` ISO, `Unit` null wherever it appears, text escaped only where JSON needs. `app.AddJsonOutput(writer)` attaches it anywhere; with no output attached the console host writes it to `app.Console.Output`, replacing H2a's startup failure. A value it can't write (a cycle) gives that output `Unexpected` by H2a's rule |
| output fixes (F8) | an output that throws gets its `Unexpected` retry without the request, so a JSON output that can't write the request still writes the line (`"request":null`); a lone surrogate in JSON text is `\uFFFD` (it already was); `app.Console.Output` reads `Console.Out` when used, so a `Console.SetOut` before `RunAsync` counts; the booking and doc formatters check failure before `Exit`; the doc examples handle `Help` and `Exit` by kind, `AuditSink` covers `ICommand<T>`; a test that a session fault ends `RunAsync`. Dropped: failing `RunAsync` when no command is found (an app with only `Help`/`Exit` stays legal) |
| app (H3) | embedding: `services.AddCommandeer(assemblies)` registers the commands, the CQRS pipeline and an `ICommandSessionFactory` in any container and checks there that every command has a handler (once per container); `CommandeerApp` uses the same registration for `RunAsync` and the new `app.BuildSessionAsync()` (services and `OnStart`, no console, no JSON default; one session per builder); `app.AddEventOutput()` attaches an `EventSink` whose `Written` subscribers are each called on their own; one line at a time per session (a waiting line is refused once the line before it closed the session, or cancelled by its token; a blank line never waits), outputs on the caller's context; `ICommandSession` is `IAsyncDisposable`: closing without an exit outcome, disposing the services only when it owns them. User guide page `embedding.md` |
| sample | `Hotels()`, `RoomTypes(hotelId)`, `Bookings(hotelId, roomType?)` and `AddRoom(hotelId, roomId, roomType)`, all record structs, on the in-memory data |
| sample output (S4) | the booking console's one layout: the banner once at startup (written in `OnStart`), the prompt `booking> ` from `config.json`, `✓` with the value (short values on the same line, lists and tables below, `✓ none` for an empty list), `✗ [Code] message` with indented details, nothing on exit; aligned columns (the sample's `TextTable`) for `Hotels`, `RoomTypes`, `Bookings` and help, help with usage and alias; `BookingConsole.Configure` wires `Main` and the tests the same way; `Search` starts on the local tomorrow through `TimeProvider`; misspelled type names fixed. Every M1 slice is done; MVP 1.4's `Book` lines wait for S4b and S1 |
| weather sample (D1) | `samples/Weather/WeatherSample`, the library both weather apps share: `Forecast(city, days)` → `WeatherForecast(City, Hours)` for 1–14 whole days from today's local midnight (a `TimeProvider`), `Cities()`, `AddReading(...)` replacing the hour it falls in; `NotFound` for an unknown city (names ignore case), validators for `days` and for rain and cloud cover; a generated in-memory `IWeatherStore` seeded per city and date, so the same city and day always give the same hours; `AddWeatherSample()` registers the store and the system clock, each unless the host registered its own; `WeatherSampleTest` includes a session wired with `AddCommandeer` |
| weather desktop (D2) | `samples/Weather/WeatherDesktop` (net8.0-windows, WinForms): the session from `app.BuildSessionAsync()` with an `EventSink`, a text box (Enter, Run, auto-complete from `Commands`; Enter after a completed name does not run it), a log of every outcome with errors and validation details inline, and a ScottPlot.WinForms 5 chart of temperature (line, °C), rain (bars inside their hour, mm) and cloud cover (shaded area, 0–100 %) drawn when a value is a `WeatherForecast`; `Exit()` or closing the window disposes the session once, also while it is still being built. `ForecastChartModel`, `OutcomeLog` and `Completions` are tested in `WeatherDesktopTest`. `AddReading` rejects `NaN` and infinities. CI on Ubuntu builds and tests `Commandeer.Ci.slnf`, without the two desktop projects. M2's check is met |
| packages (N3) | `Commandeer.Cmd` on Console (net8.0, XML docs, no types yet) with `Commandeer.Cmd.Tests`, both in `Commandeer.sln` and `Commandeer.Ci.slnf`; Console shows its internals to Cmd for the seam of D26; `Commandeer.Architecture.Tests` gives Cmd its row (Console and below), rejects Console referencing Cmd and checks that Console references neither `System.IO.Pipes` nor `System.Net.Sockets`. A3, A9 and R1–R3 build into Cmd |
| app (A3) | `-p` runs and scripts in `Commandeer.Cmd`: an app ends `Main` with `return await app.RunOrProcessAsync(assemblies);`; `app -p "line"` (repeatable, `--process` the long form) and `-p --script <file>` run in the order given, stop at the first failure unless `--continue` (then the first failure's code), and exit 0, 1 (failed result), 2 (parse error) or 70 (unexpected); `Exit()` ends the run and adds no failure; blank and `#` lines in a script are skipped; misused switches (and `-r`, until R2) exit 64 with a message on stderr before anything is built. One internal runner (`ProcessRunner`: lines in, outcomes to the sinks, exit code out) is ready for R2. `CloseAsync` runs at the end, but the JSON default leaves the exit outcome out (`ExitOutcomeFilter`, D29). Console gained the public `RunMode` (`Prompt`, `Process`, `Embedded`, registered in DI) and leaves Commandeer's switches out of `RequiredArgument`. The booking console returns its exit code and writes the banner only at the prompt. User guide page `runs-and-scripts.md` |
| app (A9) | `--output json` for `-p` runs (Cmd): the text outputs writing to the console (a `TextSink` whose writer is, by reference, `app.Console.Output` or `Console.Out` when the run starts; an app `AddJsonOutput` there too) are replaced by one JSON output on `app.Console.Output` without the exit outcome, in the place of the first one replaced; other outputs (files, `Console.Error`, custom and event sinks) keep running and get the exit outcome; exit codes unchanged. `json` is the only value, matched exactly; another value, a switch or nothing after `--output`, or `--output` without `-p`, exits 64 before anything is built. Console's `TextSink` shows Cmd its writer (internal). User guide section in `runs-and-scripts.md` |
| attach (R1) | the attach pipe in Cmd: `app.EnableAttach(o => ...)` with `AttachOptions.AppName` (the entry assembly's name by default), `MapAttach<T>()`, `MapAttachQueries()`, `MapAttachAll()` (returning nothing until R8); `Commandeer:Attach:Enabled = false` switches it off, `true` never on. Console calls an internal session hook (`HostedSession`) for prompt and embedded sessions, never `-p`, and the server stops with the session. Windows pipe `commandeer.<app>.<pid>` (first instance only, ACL: the user, deny NETWORK); Linux socket `$XDG_RUNTIME_DIR/commandeer/<app>.<pid>.sock` (fallback `/tmp/commandeer-<uid>/`), folder 0700, socket 0600, a live socket never taken over. Each `{"line":"..."}` request runs through the host's session on its captured `SynchronizationContext` and gets one JSON line back, the app's outputs see it too; unmapped lines get the unknown-command error with suggestions among mapped commands only; `Help()` lists the mapped ones; remote `Exit()` ends that client; a malformed request gets a `Validation` parse error and the connection closes. Every remote line is a `Commandeer.Attach` audit event (`Line`, `RequestType`, `Outcome`, `DurationMs`) through the app's `ILoggerFactory`. The console prompt is written again after a remote outcome. An internal client connection (`AttachConnection`) is ready for R2. User guide page `attach.md` |
| attach fixes (F11) | the attach pipe fails early and cleanly: any listener fault other than an `IOException` ends the accept loop, and disposing the session no longer throws and always disposes the listener; a bad `AttachOptions.AppName` (empty, white space, `/` or `\`) fails in the declaration check before `OnStart`, also for `-p` and when configuration switches attach off; a Linux socket path over 107 UTF-8 bytes fails with an `IOException` naming it, before the folder is created or the socket bound; an empty or white-space remote line gets a `Validation` parse error, is audited `Refused` and keeps the connection; a UTF-8 BOM before a connection's first request is skipped; the console host holds its write lock from a typed line through its next prompt, and a remote line runs under it (`HostedSession.RunElsewhere` replaces `OutcomeWrittenElsewhere`), so a remote outcome never lands between a typed outcome and its prompt |
| attach (R2) | the `-r` client in Cmd: `if (await CommandeerAttach.TryRunClientAsync(args)) return;` first in `Main` (`return Environment.ExitCode;` in an `int` `Main`), with an optional `Action<AttachOptions>` for the app name; `app -r "line"` (repeatable, `--running` the long form) and `app -r --script <file> [--continue]` run in order on one connection to the running instance, with nothing built (no services, no `OnStart`, no required arguments); each reply is printed on stdout as it came, the exit code read from it as for `-p` (`ExitCodes.FromReply`: 0, 1, 2, 70), a line named `Exit` ends the run; the instance is found by app name (Windows: pipes listed in `\\.\pipe\` and probed, so another user's pipe is not counted; Linux: socket files that accept a connection), `--pid` chooses among several; none listening, several without `--pid`, a `--pid` not listening and a connection closed before a reply each have their message (70, 64, 70, 70); misused switches give 64 left to right (`--output json` accepted), and `--pid` without `-r` is 64 in `RunOrProcessAsync`; a WinExe app attaches to the parent console. User guide section in `attach.md` |
| client fixes (F12) | the `-r` client and the `-p` runner give a code and a message for every failure named in the R2 review: a script file (`-p` and `-r`) is read whole while the switches are checked, so deleting it later changes nothing and an unreadable one gives "Cannot read script file <path>: <reason>." and 64; `--timeout <seconds>` bounds the wait for each reply (lines and the `-r` prompt, 60 s by default, `0` or a value above 4294967 for none) and its expiry gives "The running app did not reply within <n> s." and 70; on Windows a listed instance still busy after the 5 s connect gets "<app> (pid <pid>) is running but did not accept the connection within 5 s. Try again." and 70; with `--continue` a connection that closes after a failed line keeps that line's code; `--timeout` without `-r`, without a value or with one that is not a whole number of 0 or more gives 64, and it is left out of the app's arguments like `--pid`; `-r ""` giving 2 is pinned; `AttachEndpoint.PipePrefix` names the Windows pipe prefix; design D26 shows the `int Main` form |
| attach (R3) | the `-r` prompt in Cmd: `app -r` alone (a bare `-r` that is the only one; `--pid` and `--output json` accepted) picks the instance as lines do and writes `<app>[<pid>]> ` on stdout; each typed line goes to the running instance and its JSON reply is printed; blank lines are not sent; a failed line does not end the prompt; `Exit()` (or `exit` in any case, sent as `Exit()`) and the end of input end this client with 0 while the app keeps running; when the app closed an idle connection the next line reconnects to the same pid without a message, and when that fails, or the connection closes after a line was sent, "The running app closed the connection." and 70; a bare `-r` next to other `-r` items and `--continue` with the prompt give 64. Internally `AttachConnection` splits `WriteAsync` from `ReadReplyAsync`, `AttachClient.OpenAsync` picks the instance for both modes, the new `AttachPrompt` runs the loop, and a WinExe client reads its lines from the parent console (`CONIN$`) when it has no stdin. Rows 11 (a WinExe client with `\| Out-Host`, D4) and 12 (two terminals, S6) stay open as manual checks. User guide section in `attach.md` |
| prompt fixes (F13) | the `-r` prompt's leftovers from the R3 review: an exit line (`Exit()`, `exit` in any case) after the app closed an idle connection, or while that close is still in flight, ends the prompt with 0 at once, with no message and no new connection; a WinExe client attaches to the parent console for input (`CONIN$`) only for the prompt, so `-r "line"` and `-r --script` with stdout and stderr redirected touch no console, as in R2 (the decision is the pure `ParentConsole.Choose`, tested on every OS); `TryRunClientAsync` parses the arguments once and picks the streams from `IsPrompt`; `ClientArguments.Parse` reports the bare `-r` and `--continue` misuses at the argument where they become certain, so `-r -r "A()" --output xml` names the bare `-r`; `attach.md` gives `start /wait` for the WinExe prompt from cmd.exe; the flaky default-name test passes `--pid` (several `testhost` instances on one machine are a designed 64); `Link` and the client's doc comments have `///` docs wrapped at about 120 columns |
| attach (R8) | caller identity and audit in Cmd: each remote caller is read from the pipe (Windows: the client's `WindowsIdentity` as a `WindowsPrincipal`, read after the first bytes; Linux: `SO_PEERCRED` uid with user and group names from libc as `Name`, `NameIdentifier` and `Role` claims); an anonymous caller gets `Forbidden` "The caller could not be identified." before its line is parsed. `MapAttach<T>()`, `MapAttachQueries()` and `MapAttachAll()` return the public sealed `AttachRequestBuilder` with `Require(Func<ClaimsPrincipal, bool>)` (every check that applies must pass, a throwing check refuses); `AttachChecks.SameUser`; handlers take `ICaller { Principal, IsRemote }` (local lines: the process's own user). `Help()` and "did you mean" offer only what the caller may run. `AttachOptions.OperatorsGroup` (pipe ACL read/write without `CreateNewInstance`; Linux folder 0750, socket 0660, group by `chown`; unknown group fails at startup), `MaxLineLength` (64 KiB), `LineTimeout` (10 s from a line's first byte until it starts running) and `IdleTimeout` (10 min), never widened by configuration. Oversized lines, timeouts and a `token` field close the connection. Every attempt is a `Commandeer.Attach` event with `Caller` and the outcomes `Succeeded`, `Failed`, `Unmapped`, `Anonymous`, `Refused`, `TooLong`, `TimedOut`, also for lines ended by a closing session. The accept loop backs off and stops after 10 failures in a row. The `-r` client sends nothing to a pipe whose server process is not the pid or whose owner is not the user (70); the Windows pipe is created with the user as owner. The booking console turns attach on with `MapAttachAll().Require(AttachChecks.SameUser)`. User guide page `security.md`. Open manual checks (two terminals, `Get-Acl`, the Linux-only tests) and the review findings are in F14 and the archived slice's Notes |
| security fixes (F14) | the R8 review's leftovers in Cmd's attach server: `AttachOptions.MaxLineLength` outside 1 byte .. 16 MiB throws `ArgumentOutOfRangeException` naming it at startup, before `OnStart`, and the reader starts with a 4 KiB buffer that doubles only as bytes arrive; `Require(...)` checks run for each remote line, only those of that line's type (`Help()` and "did you mean" evaluate what they would list, at that line), so the per-connection cache is gone and a mapped command with bad arguments is refused by its mapped name; in an embedded session `LineTimeout` also bounds a remote line's wait for the session's gate (an internal `CommandSession.ExecuteAsync` overload with a start check, carried by `HostedSession.ExecuteInTurn`), audited `TimedOut` with 70 at the client; the caller's identities (the `WindowsIdentity` behind a `WindowsPrincipal`) are disposed when the connection ends; the Linux socket folder is created 0700 (0750 with an operators group) and an existing one is never tightened; the Linux group test uses a secondary group and the untrusted-socket `-r` message is tested through an internal `AttachEndpoint.TrustedUserId` seam; `ICaller` says a task a handler starts keeps the remote caller, attach.md and security.md say only Windows and Linux are targets; the pipelining finding was dropped with a reason (a pipelined request is timed from when the server reads on for it). The Linux-only tests (rows 10-13) and the two-terminal check stay open; the shutdown finding of its review is F18 |
| runs fixes (F16) | the A3 and A9 reviews' leftovers in Cmd's `-p` runner and its docs: one of Commandeer's switches written with `=` (`--script=f.cmdr`, `--output=json`, `-p=`, `--process=`, `-r=`, `--running=`, `--pid=`, `--timeout=`) gives 64 with "<switch> takes its value after a space: write '<switch> <value>', not '<switch>=<value>'." and `--continue=...` gives "--continue takes no value.", nothing built, in `-p` runs (`ProcessArguments`) and the `-r` client (`ClientArguments`, left to right), through an internal `CommandeerSwitches.EqualsMisuse`; `CommandeerSwitches.RemoveFrom` also leaves such an argument out of the app's arguments, so it never reaches the configuration (`-p=A()` no longer makes it throw), also in an app that calls only `RunAsync`; the app's own `--name=value` arguments stay the app's; `Exit()` first, `Exit()` in a script before a later `-p` line, the file before the line and a `-p` line starting with `-` are pinned by tests; runs-and-scripts.md says `Exit()` ends the whole run and a `-p` line starting with `-` is a missing line, attach.md lists the `=` form under 64, getting-started.md says a `-p` run runs its lines and exits; `ProcessItem` is in its own file and the long doc lines of the row are rewrapped (table rows stay one line) |
| sample (S6) | the booking sample's smoke check is one command and a test: `samples/BookingApp/scripts/smoke.cmdr` holds the ten lines of section 8 under a `#` header, and `SmokeScriptTests` runs it in process with `-p --script` and a fixed clock and compares stdout with `scripts/smoke.expected.txt` (exit 2 with `--continue`; without it the output stops after the `Availability(H1, 2027, SGL)` parse error); the booking `Main` starts with `if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;`, so `ConsoleBookingApp -r "line"` and `-r` drive a running booking console without `--hotels`/`--bookings` or a config file; an internal `ConsoleBookingAppEntry.CreateApp(args, environment, output)` seam builds the app as `Main` does; `TwoProcessTests` start the built console as real processes on both CI jobs (a misused `-r` gives 64 before anything is built, a second process drives the open prompt with `-r --pid` and gets 0 and 1, the console keeps running, `-p --script --output json` gives nine JSON lines and 2); the sample README has "From a script" and "From another window". The two-terminal checks (the `-r` prompt, `--pid` with two instances, 70 after the app closed) are still open by hand |
| weather desktop (D4) | the weather desktop app driven from a terminal: its `Main` (still synchronous, `[STAThread]`) starts with `if (CommandeerAttach.TryRunClientAsync(args).GetAwaiter().GetResult()) return Environment.ExitCode;` before `ApplicationConfiguration.Initialize()`, so `-r` builds nothing and opens no window; the internal `WeatherDesktopApp.Create(args)` builds the app the form runs (`AddWeatherSample()`, `EnableAttach()`, `MapAttachAll()` with no extra check, `AddEventOutput()`), so `WeatherDesktop.exe -r "Forecast(Bergen, 5)"` redraws the open window's chart, `-r "AddReading(...)"` changes the next forecast, `-r` alone opens the prompt and a remote `Exit()` leaves the window open; `DrivenFromTerminalTests` run the built `WeatherDesktop.dll` as a real `-r` client against a session built in the test from the same `Create` (rows 1 to 6, Windows CI job); the sample README has "Driven from a terminal" with `\| Out-Host`. The two-window checks (the chart and log redrawing on the UI thread, the `-r` prompt reading `CONIN$` from PowerShell, 70 once the window is closed, the README's commands as written) are still open by hand |
| sample tests (F17) | the D4 and S6 reviews' leftovers in the samples' tests: `DrivenFromTerminalTests.Remote_line_runs_on_the_forms_ui_thread` builds the weather session as `ForecastForm` does on an STA thread running a WinForms message loop under a `WindowsFormsSynchronizationContext`, and the built `WeatherDesktop.dll -r ... --pid` line's `Written` runs on that thread; `TwoProcessTests` (both CI jobs, no `[Platform]`) drive the booking console's `-r --pid` prompt through stdin (`Help()`, `Search`, a failing line, `Exit()`; 0, the console keeps running), pick between two running consoles with `--pid` (64 naming both pids without it) and give "The running app closed the connection." and 70 after the console exited; `AppProcess` and `ClientProcess` turn `\r\n` into `\n` once as each chunk is read, also when the pair is split across reads (a lone `\r` is kept); `FakeTimeProvider` has its own file and `ForecastForm.BuildSessionAsync` says why it is built on the UI thread. These close S6's and R3's two-terminal checks (the prompt, `--pid` with two instances, 70 after the app closed) and D4's UI-thread check at the session level; still by hand (D34): the chart and log redrawing in a real window, the WinExe prompt reading `CONIN$` and the READMEs' commands as written. The README nit was dropped (already rewrapped at D4's close) |
| attach shutdown (F18) | the F14 review's shutdown finding in Cmd's attach server: when the server stops while a remote line runs, the connection closes at once without a reply, but `AttachServer.RunAsync` awaits a line that has started before returning, so `ServeAsync` releases the caller (`ICaller.Principal`, on Windows a `WindowsIdentity`) only after the line ends, whether with an outcome, cancelled by the stop's token or faulted, and audits it `Failed` with its request type; a line still waiting for its turn is dropped, audited `Refused` and its caller released at once; `DisposeAsync` still returns after the stop wait at the latest. Two internal test seams on `AttachSetup` (`StopWait`, 5 s by default, and `Server`); `AttachSecurityTests` rows 1-4; attach.md, security.md and D34 updated |

Plus the review fixes F1, F3–F8, F11–F14 and F16–F18 (3.0).

---

## 3. Tracks

### 3.0 Fixes track (review, December 2026)

**Goal:** close gaps in what already exists before building on it. Each slice is small and independent.

**Closed on 2026-12-13.** F1 and F3–F7 are done. F2 (configuration in DI) moved to the params track as
P8, next to the other startup-argument work. F8 was added on 2026-12-14 from the H2a and H2b reviews (the H2b findings were planned as F9 and merged into F8 the same day); F8 closed on 2026-12-14. F11 was added on 2026-12-14 from the R1 review and closed the same day. F12 was added on 2026-12-14 from the R2 review and closed the same day. F13 was added on 2026-12-14 from the R3 review and closed the same day. F14 was added on 2026-12-14 from the R8 review and closed the same day. F18 was added on 2026-12-14 from the F14 review. F15 was added on 2026-12-14 from the S6 review. F16 and F17 were added on 2026-12-14 from the A3, A9, D4 and S6 reviews of the M3 night runs, and the R2 review's leftovers not yet filed were added to F12 the same day. F16 closed on 2026-12-14. F17 closed on 2026-12-14. F18 closed on 2026-12-14.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| F1 Handler check at startup | `RunAsync` fails when a command type (other than `Help`/`Exit`) has no handler, like duplicate names do today. | S | – | test: a request without a handler stops `RunAsync` with a clear message. |
| F3 Case-insensitive names | Command names and aliases match ignoring case; clash checks too. | S | – | tests: `exit()`, `SEARCH(...)`; names differing only by case clash at startup. |
| F4 Blank line does not exit | A blank or whitespace line shows the prompt again; only `Exit()` and end of input leave. | S | – | loop tests; smoke script unchanged. |
| F5 Struct requests | A public `record struct` request becomes a command, like a class. | S | – | registry test. |
| F6 Constructor rejection is validation | An `ArgumentException` thrown by a request's constructor becomes `Error.Validation`; anything else stays `Unexpected`. | S | – | tests for both. |
| F7 "Did you mean" | Unknown command reports the name, not the whole line, and suggests the closest name or alias by edit distance, with its usage. | S | – | tests: typo, no close match. |
| F10 Booking console review leftovers | Minor findings from the S4 review (2026-12-14), sample only. Help shows an alias only when its key in `config.json` has the command's exact case (names match ignoring case, F3): compare aliases ignoring case. `Main` sets `Console.OutputEncoding` to UTF-8 and leaves the parent console on code page 65001: restore it on exit. `BookingConsole.Configure` takes the writer when it runs, while the prompt reads `Console.Out` each time: document it or resolve the writer late. At end of input the output ends after `booking> ` with no newline. The test fakes `FakeTimeProvider` and `TestData.Ritz` lack XML docs. | S | S4 | tests: an alias with a different case shows in help; manual: `chcp` unchanged after the app exits. |
| F8 Output review leftovers | Minor findings from the H2a and H2b reviews (2026-12-14). H2a: design 3.3's and MVP 1.3's example formatters print a type name for `Help()` and `Unit` for `Exit()`; the user guide's `AuditSink` misses `ICommand<T>`; `IOutputSink.WriteAsync`'s doc says "once per line" (not for blank lines, twice when it throws, nothing at close after `Exit()`); formatters that match `Exit` before `IsFailure` hide a failed exit write (booking and doc formatters); `ConsoleHostOptions.Output` takes `Console.Out` when the builder is created, so a later `Console.SetOut` misses the prompt; `RunAsync()` in a test scans the test host (fail when no command is found?); no test that a session fault ends `RunAsync`; `BookingTextFormatter.Format` has no XML doc; the README's "Changed" list still describes `ShowError`. H2b: with a prompt set and no output attached, the prompt prefixes every default JSON line, so stdout is not clean JSON lines (document it, or leave the prompt out under the JSON default); when the line (an unpaired surrogate) or the request can't be written, the `Unexpected` retry throws too and the JSON output writes nothing for that line (write `request` as null and replace invalid text on the retry). | S | H2a, H2b | each item fixed or dropped with a reason; build and tests green. |
| F11 Attach review leftovers | Minor findings from the R1 review (2026-12-14), all in Cmd's attach server. The accept loop catches only cancellation, `ObjectDisposedException` and `IOException`: any other exception from the listener (for example `NamedPipeServerStreamAcl.Create` failing with `UnauthorizedAccessException`) quietly stops accepting, and `await _accepting` in `DisposeAsync` then rethrows, skips disposing the listener and makes `CommandSession.DisposeAsync` throw before it disposes the provider: end the loop on any exception and do not rethrow on stop. `AppName` (empty, or holding `/` or `\`) is checked only when the session starts, after the `OnStart` actions ran: check it with the other declarations. A Linux socket path over about 108 bytes (long `AppName` or `XDG_RUNTIME_DIR`) fails at `Bind` with a bare `SocketException`: give a clear message. A request `{"line":""}` or whitespace gets kind `blank` and is audited `Succeeded` with no request type: refuse it or audit it as such. Requests are read without BOM detection, so a client whose first write is a UTF-8 BOM (Windows PowerShell 5's `StreamWriter`) is refused on its first line: skip a leading BOM. At the prompt, a remote outcome's text can land between a typed line's output and its prompt (cosmetic): serialise the two writes. | S | R1 | tests: a listener that throws stops the server cleanly and the session disposes; a bad `AppName` fails before `OnStart`; a too-long socket path names the path; a BOM-prefixed request runs; each other item fixed or dropped with a reason. |
| F12 Client review leftovers | Minor findings from the R2 review (2026-12-14), in Cmd's runners. `ProcessItem.Lines` reads a script file lazily, after the arguments checked that it exists: a file deleted or unreadable in between throws `FileNotFoundException` or `IOException` out of `TryRunClientAsync` (and the same race in `-p`) instead of giving an exit code; read it up front or map the failure to 64 (or 70). `-r ""` is sent and the server refuses the empty line (2), as the user guide now says, but no test pins it. Also from the R2 review: a listed pipe still busy after the 5 s connect (`TimeoutException`) is reported as "No <app> accepts -r.", which is wrong for an instance that is running but busy: give it a message of its own. With `--continue`, a connection that closes after a failed line gives 70 in place of the first failure's code: keep the first code or say so in attach.md. The client has no reply timeout of its own (attach.md, "Not yet"): decide whether it gets one. Nits: `AttachEndpoint.Instances` builds the Windows prefix from `PipeName(appName, 0)[..^1]`, which depends on the pid's last digit: name the prefix; design D26 shows only the `return;` form of the first line: add the `int Main` form (`return Environment.ExitCode;`) that attach.md already shows. Decided before the M3 night run (design D34): the script file is read whole during the argument check, and a read failure gives "Cannot read script file <path>: <reason>." and 64; a busy instance gives "<app> (pid <pid>) is running but did not accept the connection within 5 s. Try again." and 70; with `--continue` a closed connection keeps the first failure's code; the client gets `--timeout <seconds>` per reply (the prompt too), default 60 s, `0` for none, expiry "The running app did not reply within <n> s." and 70, misuse (no value, not a whole number of 0 or more, without `-r`) 64; attach.md and runs-and-scripts.md say so and drop the reply timeout from "Not yet". | S | R2 | tests: a script file removed after the check gives a code and a message, for `-p` and `-r`; `-r ""` gives 2.; a busy instance gets its own message; each other item fixed or dropped with a reason; `--timeout` pinned: expiry gives the message and 70, the 60 s default applies, `0` waits, each misuse gives 64. |
| F13 Prompt review leftovers | Minor findings from the R3 review (2026-12-14), in Cmd's client. An exit line typed after the app closed an idle connection goes through the reconnect like any other line: with the app gone it prints "The running app closed the connection." and exits 70 although the user only asked to leave, and with the app there it opens a new connection just to send `Exit()`; end at once with 0 when the line is an exit and the connection closed while idle. `ParentConsole` now attaches to the parent console when only stdin is missing, so `-r "line"` and `-r --script` in a WinExe app with stdout and stderr redirected call `AttachConsole` and open an unused `CONIN$` reader (never disposed) where R2 attached nothing; attach for input only for the prompt (`ClientArguments.IsPrompt`). `Link.ClosedWhileIdle` sees an idle close only once the pending read completed with null; a close still in flight is caught by the failed write, which pipes and Unix sockets give at once, but say so in a comment. `ClientArguments` checks the bare `-r` and `--continue` misuses after the loop, so `-r -r A() --output xml` names `--output` before the bare `-r`. `attach.md`: a WinExe client started from cmd.exe (which does not wait for a GUI app) and cmd would both read `CONIN$`; say so. `AttachClientTests.Client_name_defaults_to_the_entry_assembly` failed once (70, no reply) when the whole solution's tests ran in parallel and passed on reruns: find the cause (default name `testhost`, the 200 ms probe or the 5 s connect under load). Nits: the private `Link` class in `AttachPrompt.cs` has `//` comments instead of `///` docs; doc-comment lines far past ~120 columns in `AttachPrompt.cs`, `ClientArguments.cs` and `CommandeerAttach.TryRunClientAsync` need rewrapping. | S | R3 | tests: an exit line after an idle close with the app gone exits 0 without a message; `-r "line"` in a WinExe with redirected output reads no console input; the misuse order is left to right; the flaky test explained and fixed; each nit fixed or dropped with a reason. |
| F14 Security review leftovers | Findings from the R8 review (2026-12-14), in Cmd's attach server and endpoint. `AttachOptions.MaxLineLength` has no upper bound: `AttachLineReader` allocates `maxLength + 1` bytes per connection up front, so `int.MaxValue` overflows to an `OverflowException` that `ServeAsync` does not catch (every connection dies with no audit event) and a large value pre-allocates that much per connection: bound it in `AttachSetup.Check` (or grow the buffer). In an embedded session the line timeout stops at `turn.TryStart()`, but `CommandSession.ExecuteAsync` then waits on its own gate, so a remote line behind a line already running in the app (no host, or a form whose async handler gave the UI thread back) waits without limit: bound that wait too, or narrow the docs. `Require` checks are evaluated once per connection (`AttachMap.For` when the client is read) and cached for its life, while the docs say a check runs before each line; a `MapAttachAll().Require(...)` check also runs once per covered request type at connect: evaluate per line, or say so in the docs. The `WindowsIdentity` behind each remote `WindowsPrincipal` (`AttachCaller.ReadWindows`) is never disposed. With `OperatorsGroup`, the Linux socket folder is shared by all of the user's apps, and a later app started without the option resets it to 0700, locking operators out of the first app's socket. `AttachLineReader` times a pipelined request's leftover bytes from when the reader resumed, not from its first byte (lenient). `Caller.Current` is an `AsyncLocal`, so a task or timer a handler starts during a remote line keeps seeing the remote caller: one sentence in `ICaller`'s docs. Docs: say that only Windows and Linux are targets (on macOS every caller is anonymous and `-r` refuses every socket). Tests: `Operators_group_is_admitted_on_Linux` uses the user's primary group, so `chown` is barely exercised; row 16 on Linux is covered only through the `IsTrusted` seam, not through the `-r` message and exit 70. Nits: members of the private `PipeListener`, `SocketListener` and `Turn` classes have no `///` docs. Decided before the M3 night run (design D34): `MaxLineLength` is 1 byte to 16 MiB, checked in `AttachSetup.Check` before `OnStart`, and the reader grows its buffer; `Require` checks run per line for that line's type only; an embedded line's wait for the session gate counts against `LineTimeout` (audited `TimedOut`, client 70); the Linux socket folder is created 0700 or 0750 but an existing folder of the user's own is never tightened; the Linux group test uses a secondary group from `getgrouplist` (a clear failure when there is none), and row 16 stays on the `IsTrusted` seam plus a test of its message and 70 (no `sudo`, no workflow change). | S | R8 | tests: a huge `MaxLineLength` fails at startup; an embedded remote line behind a running line times out; a check sees each line (or the docs say per connection); each other item fixed or dropped with a reason; a `MaxLineLength` over 16 MiB fails at startup and a long line within it is read; a later app without `OperatorsGroup` leaves the folder's mode alone. |
| F15 Scripts review leftovers | Minor findings from the S6 review (2026-12-14), mostly in the booking sample and its tests. The JSON reply for `Search` shows each period as `{}`, because `RoomAvailabilityServiceResult` is a struct with public fields, which the JSON standard does not write: give the sample's result properties (or decide that the JSON standard writes public fields, a framework change for H2b's formatter). The prompt does not skip `#` lines as `-p --script` does, so piping `smoke.cmdr` into the booking console gives one `✗ Invalid command format` per comment line: decide whether the console host skips `#` lines too (D27 skips them only in scripts) or the README keeps the `Where-Object` filter. `SmokeScriptTests.SetUp` calls `Directory.SetCurrentDirectory` for the whole test process and never restores it: restore it in TearDown, or give `ConsoleBookingAppEntry.CreateApp` a base path. `TwoProcessTests.Second_process_drives_the_running_console` takes `HotelCalifornia` anywhere in the console's stdout as the hotels table: wait for the table's header line. Nit, pre-existing: `ConsoleBookingAppEntry` is a non-sealed `internal class` with only static members: make it `static`. | S | S6 | tests: a `Search` reply over `-r` shows its periods; the prompt's handling of `#` lines pinned by a test either way; the smoke tests leave the working folder as they found it; each other item fixed or dropped with a reason. |
| F16 Runs review leftovers | Minor findings from the A3 and A9 reviews (2026-12-14), in Cmd's `-p` runner and its docs. Commandeer's switches in the `=` form (`--script=f.cmdr`, `--output=json`) are not recognised, as runs-and-scripts.md says, but `app --script=f.cmdr` alone then quietly opens the prompt and `--output=json` reaches the app's configuration: report an argument that is one of Commandeer's switches followed by `=` as misuse (64). A `-p` line that starts with `-` is taken as a missing line (64): say so in runs-and-scripts.md. `Exit()` in a `-p` line or a script ends the whole run, later `-p` items included, while the guide says only that it ends the script: say so. The mixed order `-p "A()" -p --script f.cmdr` (the line, then the file) and `-p "Exit()" -p "B()"` have no test of their own. `--output json` finds the console's text outputs by writer reference (`app.Console.Output`, and `System.Console.Out` when the run starts), so an output that writes to stdout through a writer of its own keeps writing text next to the JSON: say so in the guide. getting-started.md says both `RunOrProcessAsync` and `RunAsync` "then run the prompt loop", which a `-p` run does not; testing.md shows only `RunAsync`: add testing a `-p` run with `RunOrProcessAsync` and its code. Nits: rewrap the long doc lines in `BookingConsole.cs` (class summary), the `CommandeerApp.RunAsync` and `BuildSessionAsync` summaries, `TextSink.cs` (the `Writer` doc), Commandeer.Console/README.md around the `--output json` sentence and docs/user-guide/README.md (the page list); move `ProcessItem` out of `ProcessArguments.cs` into its own file. Decided before the M3 night run (design D34): one of Commandeer's switches written with `=` gives "<switch> takes its value after a space: write '<switch> <value>', not '<switch>=<value>'." (`--script`, `--output`, `--pid`, `--timeout`, `-p`, `-r`) or "--continue takes no value." and 64, nothing built. | S | A3, A9 | tests: `--script=f.cmdr` and `--output=json` give 64 naming the switch; the mixed order and `-p "Exit()" -p "B()"` each pinned; each doc item and nit fixed or dropped with a reason. |
| F17 Desktop attach review leftovers | Minor findings from the D4 and S6 reviews (2026-12-14), in the samples' tests. D4's tests build the session with no `SynchronizationContext` and start `dotnet WeatherDesktop.dll` (a console process), so only the manual rows check that remote lines run on the form's UI thread and that a WinExe client attaches to its parent console: add a test that builds the session under a `WindowsFormsSynchronizationContext` on an STA thread and checks that a remote line runs on that thread. `ClientProcess.ReadAsync` (WeatherDesktopTest) and `AppProcess` (ConsoleBookingAppTest) replace `\r\n` chunk by chunk, so a pair split across two reads leaves a stray `\r`, and `ClientProcess` rescans its whole buffer on each read: normalise the line endings once, when the text is read. Nits: `WeatherDesktopTest/Clock.cs` also holds `FakeTimeProvider`: give it its own file; `ForecastForm.BuildSessionAsync`'s "Built on the UI thread" holds because the framework captures the context before its first await: say so; rewrap the long `WeatherDesktopApp.Create` line in samples/Weather/README.md. Decided before the M3 night run (design D34): the open manual checks of S6 and R3 that need no window become `TwoProcessTests` on both CI jobs: the `-r` prompt driven through stdin (`Help()`, a line, a failing line, `Exit()`), `--pid` with two booking consoles running (64 without it), and closing the app while the prompt waits (the next line gives "The running app closed the connection." and 70); the chart and log redrawing, the WinExe prompt reading `CONIN$` and the READMEs' commands stay manual. | S | D4, S6 | test: a remote line runs on the form's UI thread under a WinForms context; captured output keeps `\n` endings when a `\r\n` splits across reads; each nit fixed or dropped with a reason; the `-r` prompt, `--pid` with two instances and 70 after the app closed run as two-process tests on both CI jobs. |
| F18 Attach shutdown leftovers | Finding from the F14 review (2026-12-14), in Cmd's attach server. In `AttachServer.RunAsync`, when the server stops while a remote line that has started is still running, `running.WaitAsync(waiting.Token)` throws, the `when (!stopping...)` filter skips the timeout handler, and the outer catch returns at once; `ServeAsync`'s `finally` then calls `Release(known?.Caller)` and disposes the caller's `WindowsIdentity` while the handler may still be running as that caller (`ICaller.Principal`), although the catch's comment says the session lets a running line finish first. Only at shutdown. Fix: in the stopping path, await `running` when `turn.Started` before returning (bounded by `DisposeAsync`'s stop wait), or release the caller only after the line has ended. | S | F14 | test: a remote line whose handler is still running when the server is disposed sees its caller's identity undisposed until it ends, and the identity is disposed after it ends; the audit still records the line. |

Two review findings are covered by existing slices: lost exception details go into C3 and C5, and
cancellation is A2. Arguments containing `,` or `)` are P3; skipping an optional middle argument is P4.

### 3.1 cqrs track

**Goal:** a small, standard CQRS core that is the default under the text layer and usable on its own:
separate command and query dispatch, cross-cutting behaviour written once around every request, and
events. It stops there: no streaming, no out-of-process messaging (design D18). Persistence stays the
app's business: no unit of work or repositories in the framework.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| C0 Command and query dispatch (done) | `ICommandDispatcher` (`SendAsync` for `ICommand` and `ICommand<T>`) and `IQueryDispatcher` (`QueryAsync`) in Abstractions, next to `IDispatcher`, which stays for generic callers such as the text layer. `AddCommandeerCqrs` registers one singleton behind all three, so the pipeline is the same. | S | – | tests: one instance behind three contracts; queries, commands with and without a value, validation, faults and cancellation through the new contracts. |
| C1 Error codes and details (done) | `Error.Conflict`, `Forbidden`, `Cancelled`; optional `Details` on `Error`, a list of `ErrorDetail(Field, Message)`; equality stays by value, details included; `ToString` lists them. `Result` and `Result<T>` compare by value too, so `SessionOutcome` records do (today `Result` compares by reference: found in H1). | S | – | tests for the factories, details and equality. |
| C2 Behaviour infrastructure | `IPipelineBehavior<TRequest, TResponse>`, ordering, composition in the dispatcher. Behaviours are the way to wrap dispatch: since H1 the shell no longer sends, and `AddCommandeerCqrs` replaces an `IDispatcher` the app registered (`AddSingleton`, not `TryAdd`); the README says so. | S | – | tests: order, short-circuit, behaviour sees request and result. |
| C3 Exception behaviour | Move the dispatcher's `try/catch` into a behaviour; `OperationCanceledException` becomes `Error.Cancelled` when the caller's token was cancelled; a handler's own timeout stays `Unexpected` (H1). The full exception is logged (C5); the user sees a generic message with a short id that matches the log entry, not `ex.Message`. | S | C1, C2 | tests, including cancellation; dispatcher has no `try/catch`. |
| C4 Validation behaviour (FluentValidation) | `Commandeer.Cqrs` takes FluentValidation. `ValidationBehavior` runs every validator for the request found by scanning (usually `AbstractValidator<T>`, may take DI services, sync or async rules) and returns all failures in one `Error.Validation` with a detail per failure. Commandeer's own `IValidator<T>` and the dispatcher's validator loop are deleted. The booking validators and `BookingRules` become `AbstractValidator<T>` classes; F6's constructor failures get the parameter as detail field. | M | C1, C2 | tests: all failures at once with field names, async rule, validator using a DI service, no validator; booking rules ported with their tests. |
| C5 Logging behaviour | `ILogger` scope with request name, outcome code and duration. | S | C2 | tests with a fake logger. |
| C6 Events | `IEvent`, `IEventHandler<T>`, `IEventCollector`, published after the command succeeds; a failing event handler does not undo the command. Events of a nested command (C8) wait for the outermost command. | M | C2 | tests for order, failure isolation, events dropped on a failed command. |
| C7 Timing (optional) | Slow-request warning threshold from configuration. | S | C5 | – |
| C8 Chaining in code | Two ways to chain requests in C# (design 4.4). **Composition at the call site:** `BindAsync`, `MapAsync` and `Ensure` on `Task<Result<T>>` in Cqrs.Abstractions, so `await commands.SendAsync(a).BindAsync(id => queries.QueryAsync(new B(id)))` stops at the first failure. **Nested dispatch:** a request sent from inside a handler runs in the caller's DI scope (tracked with an `AsyncLocal`), so scoped services such as a `DbContext` are shared, and behaviours and validators still run for the nested request. Its events are published with the outer command's, after the outer command succeeds. A nesting depth limit (default 16) turns runaway recursion into an `Unexpected` failure. The user guide gets a "Chaining requests" section: compose at the call site first, shared domain services for shared logic, events for reactions, nested dispatch when a handler really needs another request. | M | C2 | tests: async composition short-circuits on failure; a nested request sees the outer scope's scoped service; a top-level request still gets its own scope; validators and behaviours run for the nested request; the nested command's events wait for the outer success and are dropped on its failure (with C6); the depth limit. |

### 3.2 params track

**Goal:** any typed input from text. Startup arguments and command parameters share one binder (D10) but
are planned as two groups: what the app reads when it starts, and what each command takes.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| P1 Own project | Replaced by N2: the binder and startup arguments go into the App package; command lines, the registry and `ConsoleCommands` stay in Console (design 2.2). | – | – | – |

#### 3.2.1 Startup arguments: parsing and validation

What the app reads before it starts: `--name value` arguments, settings files and their overrides. A bad
startup argument stops the app with every problem and the usage line, before any startup work runs.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| P2 Startup-argument records | `app.Arguments<T>()` binds `--name value` to a record with the same binder; usage line built from the record. Missing, unknown and badly typed arguments fail before startup. The booking app uses `BookingArgs`. | M | N2 | tests: missing, invalid, optional, case-insensitive; booking app starts as before. |
| P8 Configuration in DI (was F2) | Command-line arguments become part of `app.Configuration`, which is registered as `IConfiguration`; `AddOptions()`, and `app.Options<T>(section)` binds a section. `--Section:Key value` overrides a file setting: settings files are added with `app.AddSettingsFile(path, optional)`, which keeps them before the command line, so overrides apply to values read at any time (decided 2026-12-13). The booking app drops its manual `IConfigurationRoot` registration. | S | – | tests: a handler gets `IOptions<T>`; a command-line value wins over a file. |
| P9 Startup-argument validation | Rules beyond types: an `AbstractValidator<T>` for the startup-argument record, or for an options class bound with `app.Options<T>`, runs before startup (in app, where params and cqrs meet). Every failure is reported with the usage line, and the app does not start. | S | P2, P8, C4 | tests: invalid arguments and options stop startup with all messages; valid ones start; no validator means no check. |

#### 3.2.2 Command parameters

What each command takes at the prompt. Type errors are the binder's (done), constructor rejections are
validation errors (F6, done), and rules on the values are FluentValidation validators in cqrs (C4).

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| P3 Quoted values | `"Doe, John"` stays one argument; `\"` inside quotes. | S | – | parser tests, including the existing cases. |
| P4 Named arguments | `key=value`, mixed after positional ones; unknown or duplicate names fail. An optional middle parameter can be skipped by naming the later ones. | M | P3 | table-driven tests. |
| P5 Rest parameters | a last `T[]` parameter takes the remaining values. | S | P3 | tests. |
| P6 Converters | `ICommandArgumentConverter<T>` for types that are not `IParsable<T>`, registered in the app. | S | N2 | tests; registry accepts such parameters. |
| P7 Descriptions | `[Description]` on records and parameters, or XML doc comments (`<summary>`, `<param>`) when the documentation file is generated; `CommandInfo` lists parameters with type, default, allowed enum values and description. | S | – | tests for both sources. |

### 3.3 app track

**Goal:** everything around the prompt that every console app needs, without taking output away from
the app.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| A1 `Help(Name)` | Built-in `Help(name)`: the outcome's value is the `CommandInfo` of one command with its parameters. JSON shows it as data; the booking sample's formatter prints it. | S | P7, H2b | tests; unknown name gives `UnknownCommand`. |
| A2 Cancellation | The session's `ExecuteAsync` takes a `CancellationToken`. The console host cancels it on Ctrl+C and returns to the prompt; a second Ctrl+C at the prompt exits. A cancelled command is shown as cancelled, not as `Unexpected` (since H1 the session lets the caller's own cancellation through; the console host shows it as `Unexpected` until then). Other hosts pass their own token. | S | C3, H1 | test with a cancelled token; manual check. |
| A3 `-p` runs and scripts | `app -p "line"` (repeatable, in order) and `app -p --script <file> [--continue]` run lines in this new process and exit; exit codes 0, 1, 2, 70 from each `SessionOutcome`. One runner (lines in, outcomes to the sinks, exit code out) serves `-p` here and `-r` in R2. The earlier `run`/`script` keywords and the short form `app Search H1 30 SGL` are not used (design D16). Ctrl+C in these runs comes with A2. Decided before the M3 night run (design D26–D29): the app ends `Main` with `return await app.RunOrProcessAsync(assemblies);` (Cmd; `RunAsync` stays the prompt only); misused switches exit 64 with a message on stderr before anything is built; lines stop at the first failure unless `--continue`, which exits with the first failure's code; `#` lines and blank lines in a script are skipped; `RunMode` (`Prompt`, `Process`, `Embedded`) is registered in DI, and the booking banner is written only for `Prompt`; `CloseAsync` runs at the end of a `-p` run, but JSON on stdout leaves the exit outcome out. | M | H2b | tests per form and exit code; shell examples in the README. |
| A4 Coloured console output | For apps that chose plain text (A7): coloured success and error lines (off when redirected), a progress indicator for long commands. | M | A7 | snapshot tests per outcome kind. |
| A5 Logging setup | `app.Logging` to configure `ILogger` providers; defaults to none. | S | C5 | logging behaviour writes through it in the sample. |
| A6 Line editing | Console host only: history with arrow keys, Tab completion of names, aliases and enum values, basic editing; only when the console is interactive. | L | H1 | tests for the editing logic against a fake key source; manual check on Windows Terminal. |
| A7 Plain-text formatter (opt-in) | A built-in human-readable alternative to the JSON default, chosen with `app.AddTextOutput(Console.Out, new PlainTextFormatter())`: a collection of records as aligned columns (from public properties), one object as key/value lines, `Unit` as "OK", a scalar as itself, an error with code, message and field details. An app changes one type with `IValueFormatter<T>` in DI, without writing a whole formatter. The booking formatter stays the example of a fully custom one. | M | H2b | tests per value shape. |
| A8 Inline handlers | `app.Command("Ping", (int n) => ...)` and `app.Query("Hotels", (IHotelStore s) => ...)`: lambda parameters that are `IParsable<T>` become command arguments, the rest come from DI. Each becomes a generated request and handler, so pipeline, help and the startup handler check (F1) work the same. | M | H2a | tests: binding, DI parameters, help, duplicate names. |
| A9 `--output json` | For `-p`: `--output json` replaces the app's own console text (such as the booking sample's formatter) with the JSON standard, so any app can be scripted. `-r` always answers in JSON. Decided before the M3 night run (design D29): only the text outputs writing to the console (`app.Console.Output`, `Console.Out`) are replaced, the app's other outputs keep running; `json` is the only value, anything else exits 64. Since A3, `--output` and its value are passed over by Cmd's `ProcessArguments` and left out of `RequiredArgument`; A9 parses them there, and `--output` followed by another switch (`app --output -p "X()"`, which A3 runs as the prompt) or by nothing exits 64 too. | S | A3 | tests: the switch, exit codes unchanged. |
| A11 Session variables | Values passed between lines (design 6.12): `$name = Line` keeps the line's value; `$name`, `$name.Property` and `$_` (the previous line's value) can stand for an argument. A value is passed by turning it back into text (`IFormattable`, invariant culture) and binding it like a typed argument, so types, validation and errors stay the same. Assigning a failed result is a failure, and it stops a script. Variables live in one session, which can be the prompt, a `-p` script or an `-r` client (each client has its own); `Vars()` lists them. No pipes, loops or conditions: those belong to the shell around `-p` and `-r`. | M | H2b, A3 | tests: assign and reuse; a property; `$_`; an unknown variable or property is a parse error naming it; a failed assignment stops a script; two `-r` clients don't share variables; JSON output carries the variable name. |
| A10 Prompt for missing arguments | When required arguments are missing in interactive use, the session asks for each one (name, type, enum choices) through an `IArgumentPrompter` the host provides; the console host reads the next lines. Off in run and script modes and in hosts without a prompter. | M | P7, H1 | tests against a fake prompter; console host test with fake input. |
| A12 Live views (optional) | Console host only: built-in views that redraw a part of the console until a key or Ctrl+C ends them and the prompt returns. `Watch(line, seconds)` re-runs a query line on an interval and redraws what the app's own outputs make of it (commands are refused, so a view never changes state); `Tail(EventType)` shows events as they are published in the process (C6); `Status()` keeps a one-line summary of the session at the bottom. An app adds its own view by implementing `IConsoleView` and registering it like a command. In place with cursor moves only when interactive; when output is redirected, each refresh is appended after a separator. In the Console layer, on the existing session and sinks: no third-party UI library (unlike H5), and the CQRS core is unchanged. Added 2026-12-14 at the user's request. | M | A2, C6 | tests with a fake clock and console: `Watch` re-runs on each tick, a command is refused, cancellation ends the view and the prompt returns, redirected output appends; an app's own view is found and run; manual check in Windows Terminal. |

### 3.3a Hosts track

**Goal:** the same app runs in any front end. A host-neutral session turns a line into a typed outcome;
hosts own input, and output goes to every attached sink, which decides the format. The console loop
becomes one host. See design 6.1 and 6.9.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| H1 Session API | Extract `ICommandSession` from `ConsoleLoop`: `ExecuteAsync(line, ct)` returns a `SessionOutcome` (line, request, `Result`, kind: result, help, exit, blank, parse error); `Commands`; `IsClosed`. The loop becomes the console host on top of it; `IConsoleShell` still works through it. | M | – | tests drive the session without any console; the loop tests pass through the console host; smoke script unchanged. |
| H2a Output sinks and text output | The end of the flow stays the C# object: the session passes each `SessionOutcome` (line, kind, request, `Result<object>` with the handler's value) to every attached `IOutputSink`, in the order attached. Text is one choice: `TextSink(TextWriter, IOutputFormatter)` writes what a formatter makes of the outcome. `app.AddOutput(sink)`, `app.AddTextOutput(writer, formatter)`; several at once. Human-readable text is the app's choice: it injects its own formatter (or, from A7, the built-in plain-text one). Help's value is the command list; `CloseAsync()` sends the exit outcome at end of input. A throwing sink gets an `Unexpected` outcome for that line; the other sinks and the session go on. `IConsoleShell` is deleted: the booking shell becomes the sample's own `BookingTextFormatter`, injected with `app.AddTextOutput`, its header and prompt a console-host option (`app.Console.Prompt`). Until H2b, a console app with no output attached fails at startup with a message naming `AddTextOutput`. Split from H2 (2026-12-14), so S4, H3 and X1 can start before the JSON standard. | M | H1 | tests: two sinks see the same outcomes in order; a throwing sink; help and exit outcomes; no output attached fails at startup; booking output unchanged in the smoke script. |
| H2b JSON standard | Built in is `JsonFormatter` (`System.Text.Json`, one JSON object per line: line, kind, request, value or error with code, message and details from C1); `app.AddJsonOutput(writer)` for any writer, next to other outputs. **JSON is the default:** with no output attached the console host writes JSON to the console, replacing H2a's startup failure. Split from H2 (2026-12-14). | S | H2a, C1 | tests: an app with no output attached writes JSON per kind to the console; an error with details; a value that is a record, a list and `Unit`; JSON next to a text output. |
| H3 Embedding | `services.AddCommandeer(assemblies)` registers the command registry, dispatcher and session factory in any container, and `CommandeerApp` uses the same registration, so every host has one setup; a session can be built from any `IServiceProvider`. On top of it `app.BuildSessionAsync()` (services and `OnStart`, no console) and `app.AddEventOutput()` raising `Written`; sinks are called on the caller's context; one command at a time per session. The design's embedding example keeps the session in a field and checks `IsClosed` before each line (`ExecuteAsync` throws once the session is closed). | M | H2a | tests: a session from a plain `ServiceCollection`; a test `SynchronizationContext` sees every sink call; two overlapping `ExecuteAsync` calls run in order; the console app's tests pass unchanged. |
| H4 WinForms sample | Moved to the sample track as the weather desktop app, D1 and D2 (3.5.2): a query typed in a text box draws a chart in another control. | – | – | – |
| H5 Terminal window host (optional) | `Commandeer.Console.Terminal` add-on: the session in a full-screen terminal UI with an output pane, an input line with history and completion from `Commands`, and a status line. | L | H2a, design open question 7 | manual check; the booking app can start in it with a switch. |

### 3.3b Attach track (from another window, and ASP.NET)

**Goal:** any running app that hosts a session (a console app with its prompt open, a WinForms app, a
worker, an ASP.NET app) is driven from a terminal in another window: `-r` runs lines in the running
instance and sees its memory; `-p` runs them in a new process when the app is down. ASP.NET apps add
Commandeer next to their own pipeline without starting a second web server. See design 6.3, 6.10,
6.11, 6.13 (who may attach) and [commandeer-aspnet.md](commandeer-aspnet.md). Attach is secured like a
REST API: requests are mapped, each with its own authorization, and anything not mapped is unreachable.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| R1 Attach pipe in any host | The session behind a local named pipe (a Unix domain socket on Linux), named after the app and its process id, created `CurrentUserOnly`, only when the app's code turns it on (`app.EnableAttach()`; `Commandeer:Attach:Enabled` can switch it off, never on). Nothing is reachable until the app maps it (`app.MapAttach<T>()`, or explicitly `MapAttachQueries()` / `MapAttachAll()`); an unmapped request is refused like an unknown command. Each line runs like a typed one (one command at a time per session, H3); one JSON line goes back, and the app's own sinks see the outcome too. Every line received is logged through `ILogger`. Works in the console host while its prompt is open and in an embedded session. Decided before the M3 night run (design D30–D32): Windows pipe `commandeer.<app>.<pid>` with an explicit ACL that denies NETWORK; Linux `Socket` + `UnixDomainSocketEndPoint` at `$XDG_RUNTIME_DIR/commandeer/<app>.<pid>.sock` (fallback `/tmp/commandeer-<uid>/`), folder 0700, socket 0600; `app.EnableAttach(o => ...)` with `AttachOptions` (`AppName`, by default the entry assembly's name; the limits); one connection per client, each request a JSON line `{"line":"..."}`; remote lines run in the host's session on the `SynchronizationContext` captured when it was built; the server starts with the session (never for `-p`) and stops with it; remote `Exit()` ends that client only; the "line logged" is D32's audit event. | M | H3 | tests: client and server over a real pipe in one test process; off means no pipe; an unmapped request refused; the outcome reaches both the client and the app's sink. |
| R2 `-r` client | `app -r "line"` (repeatable), `app -r --script <file> [--continue]`: the arguments are checked before anything is built (`CommandeerApp.CreateBuilder`, or `CommandeerAttach.TryRunClientAsync(args)` in other apps), so the client connects, prints the JSON reply and exits with A3's codes without starting a second copy of the app. Finds the instance by app name, or `--pid` when several run; a clear error when none listens. Decided before the M3 night run (design D26, D27, D33): every host starts `Main` with `if (await CommandeerAttach.TryRunClientAsync(args)) return;` (sets `Environment.ExitCode`; `CreateBuilder` does not run the client); messages: none listening "No running <app> accepts -r. Start it with attach enabled, or use -p to run the line in a new process." (70), several "<n> instances of <app> are running (pids: …). Choose one with --pid." (64), `--pid` not listening "No <app> with pid <pid> accepts -r." (70); on Windows the client attaches to the parent console when the process has none (WinExe apps). Since A9, Cmd's `ProcessArguments` parses `--output json` (only with `-p`) and reports a misused `--output` as soon as it sees it, so `-p X() -r Y() --output xml` names `--output` rather than the `-p`/`-r` conflict (64 either way); R2 settles `--output` with `-r` and may reorder those messages. | M | R1, A3 | tests: the client never builds the app; `--pid` needed with two instances; no instance gives a clear error and exit code 70. |
| R3 Interactive attach | `app -r` without a line opens a prompt in this window that drives the running app; Help lists the commands reachable over the pipe. Decided before the M3 night run (design D31): the prompt is `<app>[<pid>]> `, replies are printed as JSON lines, `Exit()` ends this client only, and after `IdleTimeout` the client reconnects quietly. | S | R2 | tests with fake input over a pipe; manual: the booking console in one window driven from another (S6), and the weather desktop app driven from a terminal (D4). |
| R0 ASP.NET spike | Answers the open points in [commandeer-aspnet.md](commandeer-aspnet.md) section 4 (argument parsing, IIS identity, containers, App Service, shutdown, startup order) with small tests or manual runs, and records them there. | S | R1 | each open point has an answer in the doc; R4 and R5 adjusted to them. |
| R4 Generic host package | Built in the Asp package (N4; adds only `Microsoft.Extensions.Hosting`): `services.AddCommandeer(assemblies).AddAttach()` in a host app, scanning only the named assemblies with Commandeer's own dispatcher; the pipe server as a hosted service that listens after `ApplicationStarted` and stops with the host; `CommandeerAttach.WithoutOwnArguments(args)`; H3 left two things for here: an options overload of `AddCommandeer` for aliases (`CommandeerApp.Aliases` uses an internal one) and sinks taken from the container (`IOutputSink` services) for a hosted session; `app.RunOrProcessAsync(args)`: `-p` runs with the app's DI and configuration without starting the host (no Kestrel, no hosted services), otherwise `app.RunAsync()`. | M | R0, R2 | tests on a generic host: `-p` runs a query and no hosted service starts; exit codes; the app's own arguments still bind; `-r` reaches the hosted pipe. |
| R5 ASP.NET sample | Moved to the sample track as the weather web app, W1–W3 (3.5.3): Commandeer added to an existing DI stack, `-r` and `-p` tested, and a chart page. | – | – | – |
| R6 Connect tool (optional) | `dotnet commandeer connect <app> "line"` (the X6 dotnet tool) does what `-r` does without the app's binaries. | S | R2, X6 | tests against a test pipe server. |
| R7 Watch events | `app -r --watch [EventType ...]` keeps the pipe open and prints each domain event the running app publishes (C6) as one JSON line (event type, time, the event as data) until Ctrl+C or the app stops. Optional filtering by event type name. Events also reach the app's own sinks, so a form or a log sees them like results. Each event type is mapped for watching separately from attach (`app.MapWatch<TEvent>()`, or explicitly `MapWatchAll()`), with the same checks as R8; every watch is audited with its caller and filter. Several watchers at once; a slow watcher drops events with a notice rather than slowing the app. The CQRS core is unchanged: watching subscribes to events after publication like any event handler. | M | C6, R8 | tests over a real pipe: a watcher sees events raised by a command sent from another client, in order; the filter; an unmapped event type is not delivered; a stopped watcher leaves the app running; a slow watcher gets a drop notice. Manual: in the weather samples, `AddReading(...)` raises `ReadingAdded` and a watching terminal shows it. |
| R8 Caller identity and audit | In Cmd, for every host: the caller is read from the pipe (Windows: the client's `WindowsIdentity`; Linux: the peer's uid and groups via `SO_PEERCRED`) and becomes a `ClaimsPrincipal`; an anonymous caller is refused. The app can admit an operators group besides its own account (pipe ACL, socket file group), which also covers IIS. `MapAttach<T>().Require(principal => ...)` and the same on `MapAttachQueries()` and `MapAttachAll()`; `ICaller` gives handlers the caller. Every attempt, refused ones included, is a structured audit event (caller, line, request type, outcome, duration) through `ILogger`. The pipe takes one line with a size limit and a read timeout. The user guide gets a security page: threat model, trust boundary, defaults, production checklist (design 6.13). Decided before the M3 night run (design D30–D33): `ICaller { Principal, IsRemote }` lives in Cmd and gives local lines the process's own user; Windows groups and Linux group names (`SO_PEERCRED` plus `getgrouplist`) become roles; anonymous callers and failed checks get `Forbidden` (exit 1), unmapped requests are refused like unknown commands; `AttachOptions.OperatorsGroup` admits the group (pipe ACL, socket file group 0660); the `MapAttach*` calls return `AttachRequestBuilder` (named by the owner when the night run blocked here); `AttachChecks.SameUser`; limits 64 KiB, 10 s per line, 10 min idle; audit category `Commandeer.Attach` with D32's fields; a `token` field in a request is refused until R10; Windows-only tests (ACL denies NETWORK, `WindowsIdentity`) run in the new Windows CI job. From the R1 review: a remote line that ends because the session closed or was cancelled gets no reply and no audit event yet; audit it (`Failed` or `Refused`, next to `TimedOut`), since every line received is logged. From the F11 review: the accept loop treats every `IOException` from the listener as "next client", so a persistent one (a pipe name taken, a broken socket) loops without end: add a short back-off or a limit on failures in a row; a remote line waiting behind a slow typed command waits without limit until the line timeout covers it (`ConsoleHost` holds its write lock while a typed line runs). From the R2 review: the `-r` client never checks who owns the pipe it connects to, and Windows pipe names are visible machine-wide, so another local user can create `commandeer.<app>.<pid>` with an ACL open to everyone: with the real app running `-r` sees two instances and exits 64 (blocked), with it not running the user's lines go to the other user's pipe; after connecting, check that `GetNamedPipeServerProcessId` is the pid and/or that the pipe's owner is the current user (Linux: the peer's uid). The client has no reply timeout either: a session blocked by a modal dialog or a long handler leaves `-r` waiting for ever. | M | R2 | tests named after the guarantees: `Attach_is_off_by_default`, `Unmapped_request_is_refused`, `Anonymous_caller_is_refused`, `Caller_failing_the_check_is_refused`, `Refused_attempt_is_audited`, `Oversized_line_is_refused`, `Configuration_cannot_widen_attach`; the booking console maps its commands with a check. |
| R9 ASP.NET authorization for attach | In Asp: `MapAttach<T>().RequireAuthorization("Policy")` and `MapWatch<TEvent>().RequireAuthorization(...)` run the app's named policies through `IAuthorizationService` (the `Microsoft.AspNetCore.Authorization` package, no ASP.NET Core framework reference), with the caller's `ClaimsPrincipal` from R8; `MapAttach` is an extension on `IHost`, so it reads the same on a `WebApplication`. | S | R8, R4 | tests on a generic host: a policy allows and refuses; the same named policy guards an endpoint and an attach request; the weather web sample (W1) maps `Forecast` openly and `AddReading` behind an `Ops` policy. |
| R10 Token sign-in for attach (optional) | For containers and cloud, where every caller has the same OS user: `app -r --login` signs in once with a device code and caches the token, or the token comes from `COMMANDEER_TOKEN`; never from a command-line argument. The client reads only the authority and client id, so it still builds nothing (R2). The server checks the token with `Microsoft.IdentityModel` against the authority and audience of the app's own JWT bearer setup and gets the same `ClaimsPrincipal` the web endpoints see. Design open question 11. | M | R9 | tests: a valid token gives the caller's claims and passes a policy; expired, wrong audience and missing tokens are refused and audited; a token given as an argument is rejected with a hint. |
| R11 `-r` against an app under another account | Design D30 admits the operators group in the server only: the `-r` client trusts only a pipe owned by its own account (Linux: a peer running as it), so an operator in the group cannot use `-r` against an app that runs under another account (IIS, a Windows service, a systemd user). Add a client option that names the app account the client also trusts, and keep the squatting check (the pipe's server process is the chosen pid, and its owner is that named account). The owner decides the option's name and form (an `AttachOptions` property, a switch, or both) before the slice starts; R8's night run left it open (2026-12-14). | S | R8 | tests: with the option, a pipe owned by the named account is used; without it, refused as today; a pipe owned by a third account is refused either way. |

### 3.4 Cross-cutting track

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| X1 Testing package | `Commandeer.Testing`: run lines through the real session with test services and a recording sink; returns the outcomes and the text transcript, which can be compared with a stored snapshot file. Port the booking formatter tests (`BookingTextFormatterTests`). | M | H2a | a command test is 5 lines or fewer. |
| X2 Sample | `samples/HelloCommandeer`: one query, one command, one test, about 30 lines. | S | X1 | runs in CI. |
| X3 Template | `dotnet new commandeer` from the sample. | S | X2 | creates a building, passing solution. |
| X4 Packaging | Replaced by N5 and N6 in the packages track (3.6). | – | – | – |
| X5 Analyzers, generator (optional) | Build-time checks; generated registry and invokers. | L | N5 | metadata equality tests against the reflection version. |
| X6 Scaffolding | `dotnet commandeer add query ListOrders` (a dotnet tool) writes the request, handler and test files in the project's style. | M | X3 | creates files that build and pass. |
| X7 Spectre add-on (optional) | Outside the core: `Commandeer.Console.Spectre`, a console sink and formatter on Spectre.Console (tables, colours). Apps take it only if they want it. The terminal window host is H5; saving stays the app's business (D11, sample S3). | M | N5, A7 | each has its own sample and tests. |

### 3.6 Packages track

**Goal:** the framework installs from NuGet as packages layered the way a user adopts it (design 2.2,
D19). Each package adds one capability and depends only on those below it:

```
 Commandeer.Asp                 ASP.NET and generic-host apps: -p without the host, attach as a hosted service
    │
 Commandeer.Cmd                 -p runs and scripts, the attach pipe, the -r client
    │
 Commandeer.Console             text commands into handlers: registry, session, sinks, console host, embedding
    │        │
    │     Commandeer.Cqrs       dispatcher, behaviours, events
    │        │
 Commandeer.App                 startup arguments and the shared binder (text → typed value)
    │        │
 Commandeer.Cqrs.Abstractions   contracts, Result, Error (domain projects need only this)

 Commandeer.Testing → Commandeer.Console     add-ons (Commandeer.Console.Terminal, .Spectre) → Commandeer.Console
```

App and Cqrs never reference each other; Console is where they meet. The name Commandeer and the `Commandeer.*` prefix
were decided on 2026-12-14 (design open question 10); no package on nuget.org uses the prefix, so it is
reserved before the first release (N6).

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| N1 Names and the dependency rule | Rename projects, assemblies and root namespaces to the package IDs: `QuickConsole.Abstractions` → `Commandeer.Cqrs.Abstractions`, `QuickConsole.Cqrs` → `Commandeer.Cqrs`, `QuickConsole` → `Commandeer.Console` (framework code inside `Commandeer.*` writes `System.Console`, which the namespace would otherwise hide). The product is renamed from QuickConsole to Commandeer (design open question 10), with `QuickConsoleApp` → `CommandeerApp` and `AddQuickCqrs` → `AddCommandeerCqrs`. Add an architecture test that every framework assembly references only the assemblies below it in design 2.2. Docs, samples and the user guide follow the new names. Best done early, while renaming is cheap. | S | – | the rename builds and tests green; the dependency test fails when a forbidden reference is added. |
| N2 App package | New App project (replaces P1). The binder becomes a small public API (`text → typed value`, also used by P6 converters), next to `RequiredArgument` and a base builder (`Services`, `Configuration`, `OnStart`) that Console's app builder extends. App references Cqrs.Abstractions and the configuration packages, not Cqrs. P2, P8 and P9 are then built here. | M | N1 | Console binds command arguments through App's binder; App has no reference to Cqrs; a console tool can read typed startup arguments with App alone. |
| N3 Cmd package | New Cmd project on Console. A3, A9 and R1–R3 are built here, not in Console. The `-r` client path checks arguments and connects without building the app (R2). Decided before the M3 night run (design D26, D33): project `Commandeer.Cmd` with tests in `Commandeer.Cmd.Tests`, both in `Commandeer.sln` and `Commandeer.Ci.slnf`; its row in `Commandeer.Architecture.Tests` allows Console and the packages below it; Console gets `InternalsVisibleTo("Commandeer.Cmd")` for its one internal seam (raw arguments, starting the pipe with the session, registering `RunMode`); no new NuGet package (a Microsoft `System.*` or `Microsoft.Extensions.*` one is approved if needed, anything else blocks). | S | N1 | Console has no pipe or runner code; the dependency test covers Cmd. |
| N4 Asp package | New Asp project on Cmd and `Microsoft.Extensions.Hosting`, with no ASP.NET Core framework reference, so workers can use it too (attach authorization later adds the standalone `Microsoft.AspNetCore.Authorization` and `Microsoft.IdentityModel` packages, R9 and R10). R4 is built here. | S | N1, N3 | the dependency test covers Asp; the weather web sample (W1) references only Asp. |
| N5 Package build (replaces X4) | NuGet metadata for every package (ID, description, README from the user guide, licence, icon, repository), XML docs, SourceLink and symbols. One version for all packages, set in one place. CI packs to a local feed, and a test installs each package into a fresh project from that feed and builds the matching user-guide example. If packages are signed, the `InternalsVisibleTo` entries (Console to Cmd and the test projects) get the public key. | S | N2, N3, N4 | the four user stories build from the local feed: App alone for startup arguments; Console for text commands; Cmd for `-p` and `-r`; Asp in a minimal API. |
| N6 Publish | Publishing to nuget.org from a tagged release, with the API key as a CI secret. The `Commandeer.` ID prefix is reserved on nuget.org first, so every package shows as ours; trademarks, the GitHub organisation and domains are checked before that. Semantic versioning from the first release (section 5). A `SECURITY.md` says how to report a vulnerability, and the attach security page (R8) is linked from each package README. | S | N5 | a prerelease is on nuget.org and installs into a fresh project. |

### 3.5 Sample track

**Goal:** five sample apps. Three are the MVP demo apps, one per kind of host, each showing what the
framework gives at that point in the plan. Two are outside the MVP: Hello Commandeer, the smallest app to start
from (X2, the source of the `dotnet new` template, X3), and Hotel California, a playful test app. Samples are not part of the framework: nothing here goes into it, and no framework slice may
depend on sample types. Chart and UI libraries are allowed in samples only.

| Sample | Folder | Host | Shows |
|---|---|---|---|
| Booking console | `samples/BookingApp` | console host | a polished custom console: the app's own text, prompt, scripts, a full CQRS write and read side |
| Weather desktop | `samples/Weather/WeatherDesktop` | embedded session in WinForms | a query typed in a text box, the result drawn as a chart in another control |
| Weather web | `samples/Weather/WeatherWeb` | ASP.NET | Commandeer added to an existing DI stack, questioned with `-r` and `-p`, a chart page fed by the same handlers |
| Hello Commandeer | `samples/HelloCommandeer` | console host | the smallest app: one query, one command and one test in about 30 lines; the source of `dotnet new commandeer` (X2, X3, packages track) |
| Hotel California | `samples/HotelCalifornia` | console host in docker compose | a creepy test app for long-running hosts: a background service changes state while you watch, and the only way out is stopping the container |

The two weather apps share one library of requests and handlers (D1), so the same `Forecast(...)` query
runs in a text box, a terminal and a web page.

**Target code:** [commandeer-mvp-samples.md](commandeer-mvp-samples.md) shows each demo app as it
looks when the MVP is done: program, handlers, formatter or form, terminal sessions and tests, each part
tagged with the slices that deliver it. Its last table lists everything the MVP must provide. A sample
slice is done when its part of that page works as written; a slice that changes a name there updates the
page.

#### 3.5.1 Booking console

Target code: [MVP samples, section 1](commandeer-mvp-samples.md#1-booking-console).

**Goal:** the booking console as the example of a polished, app-specific console, and of real write and
read sides. It is also the regression check (smoke script, section 8).

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| S1 `BookRoom` | Write port `IBookingStore`; availability check, `Error.Conflict` when full, raises `RoomBooked`. Remove the placeholder `TestCommand` and `QueryAutoAdded`. | M | C6 | book a room, then `Availability` shows one less. |
| S2 Read model | `IAvailabilityReader` built at startup and updated by `RoomBooked`; `Search` and `Availability` read from it, and query handlers no longer take `IDataContext`. | M | S1 | same results as the calculation for the sample data; replaying an event changes nothing. |
| S3 Save after commands (optional) | The sample's own `SaveAfterCommandBehavior`, as an example of an app-level behaviour. | S | C2 | saves only after successful commands; `Save()` still works. |
| S4 Polished console output | `BookingTextFormatter` (from H2a) gets one consistent layout: the banner once at startup instead of before every prompt, one success and one failure layout, aligned columns for `Hotels`, `RoomTypes` and `Bookings`, help with usage and aliases. `Search` takes "tomorrow" from the local date, not `DateTime.UtcNow` (shortly after local midnight it starts on today, seen in N1). Fix the spelling in messages and type names (`succesfully`, `RoomAvaialabilityServiceResult`, `BookingAppIdentifierLenght`, `ConstrainedLenghtStringConverter`). | M | H2a | formatter tests per value shape; the smoke script's expected output is updated in the same commit. |
| S5 Console comfort | The booking console turns on what the console host offers: Ctrl+C cancels a long command (A2), coloured success and error lines (A4), history and Tab completion of names, aliases and enum values (A6). The prompt text and colours come from `config.json`. | S | A2, A4, A6, S4 | manual check on Windows Terminal; configuration tests. |
| S6 Scripts and a second window | The smoke script becomes `samples/BookingApp/scripts/smoke.cmdr`, run with `-p --script` and checked by exit code and output in a test, replacing the manual list in section 8. The README shows driving a running booking console from a second terminal with `-r`. Decided before the M3 night run (design D27, D28, D32, D33): the script holds all ten lines of section 8; the test runs it in process through the runner with a fixed clock and `--continue`, compares stdout with `smoke.expected.txt` and expects exit 2; the booking `Main` gets D26's `TryRunClientAsync` line (A3 already gave it `return await app.RunOrProcessAsync(...)` and the banner only for `RunMode.Prompt`); it maps everything with `Require(AttachChecks.SameUser)`; one end-to-end test per OS starts the built booking console with its prompt open and drives it from a second process with `-r`, and runs `-p --script smoke.cmdr --output json`. | S | A3, R3, S4 | the smoke script test and the two-process test run in CI; manual `-r` check from a second terminal, including R3's open manual check: the `-r` prompt (`Help()`, a line, a failing line, `Exit()`), `--pid` with two instances, and closing the app while the prompt waits (the next line gives 70). |
| S7 Walkthrough | The sample README becomes a tour: commands and aliases, configuration, the custom formatter, scripts, `-r`, and where each lives in the code. | S | S5, S6 | a reader can run every step as written. |

#### 3.5.2 Weather desktop (WinForms)

Target code: [MVP samples, sections 2 and 3](commandeer-mvp-samples.md#3-weather-desktop-winforms).

**Goal:** the session inside a desktop app. The user types a query in a text box, and the typed result
(the handler's C# object, not text) is drawn as a chart in another control.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| D1 Weather sample library | `samples/Weather/WeatherSample` (net8.0 class library) and `WeatherSampleTest`. Queries `Forecast(city, days)` → `WeatherForecast(City, Hours)`, where each hour is `HourlyWeather(Time, TemperatureC, RainMm, CloudCoverPercent)`, and `Cities()`. Command `AddReading(city, time, temperatureC, rainMm, cloudCoverPercent)`. A validator keeps `days` within 1–14. Data comes from an in-memory `IWeatherStore` with a deterministic generator seeded per city, with no network, so tests and CI are stable. Shared by D2–D4 and W1–W3. | M | – | handler and validator tests; the same city and day always give the same forecast. |
| D2 Desktop shell and chart | `samples/Weather/WeatherDesktop` (net8.0-windows): a text box with Enter and a Run button, the session from `app.BuildSessionAsync()`, a log list of outcomes with errors shown inline, and auto-complete from `Commands`. A chart control subscribed to the event sink: when an outcome's value is a `WeatherForecast`, it draws temperature as a line (°C, left axis), rain as bars (mm, right axis) and cloud cover as a shaded area (%); other values go to the log. The series are built by a plain `ForecastChartModel`, so they can be tested without UI. The chart library (ScottPlot.WinForms, MIT, or GDI+ drawing) is chosen in the slice. Built on Windows only, not in the Linux CI. D3 merged in (2026-12-14): the shell alone does not reach M2's check, and most of the slice is UI checked by hand, so the L size is accepted. | L | H3, D1 | `ForecastChartModel` tests; manual on Windows: `Forecast(Oslo, 3)` draws three days, an unknown city shows the error in the log without clearing the chart; the session behaviour it relies on is covered by H3's tests. |
| D3 Weather chart | Merged into D2 (2026-12-14). | – | – | – |
| D4 Driven from a terminal | The desktop app turns on attach with `AddReading` allowed. `WeatherDesktop.exe -r "Forecast(Bergen, 5)"` redraws the running app's chart, and `-r "AddReading(...)"` changes the next forecast. Decided before the M3 night run (design D26, D30, D33): `Program.Main` starts with `TryRunClientAsync(args)` before any form exists (the client attaches to the parent console, which Cmd does for WinExe apps); the form maps everything (`MapAttachAll()`, no extra check: the pipe admits only the app's account); remote lines run on the UI thread through the captured context; the README shows `WeatherDesktop.exe -r "..." \| Out-Host` so the shell waits and sets the exit code. | S | D2, R3 | manual check with two windows, written down in the sample README; it includes R3's open manual check: `WeatherDesktop.exe -r \| Out-Host` opens the prompt in that terminal, reads its lines (`CONIN$`) and `Exit()` returns to PowerShell. |

#### 3.5.3 Weather web (ASP.NET)

Target code: [MVP samples, section 4](commandeer-mvp-samples.md#4-weather-web-aspnet).

**Goal:** Commandeer added to an ASP.NET app that already has its own DI stack, without replacing any of
it. The app is questioned from a terminal with `-r` and `-p`, and a chart page uses the same handlers.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| W1 Existing DI stack first | `samples/Weather/WeatherWeb` is a minimal API written first as an ordinary app: its own `IWeatherStore` singleton, options, logging, a health check and `GET /api/cities`. Then `builder.Services.AddCommandeer(typeof(ForecastQuery).Assembly).AddAttach()` is added in a few lines (D1's `AddWeatherSample()` registers the generated store and keeps a store or clock the app registered first). Handlers get the app's own registrations, so the endpoints and the commands see the same store. | M | R4, D1 | `WebApplicationFactory` tests: the endpoint and `IDispatcher` resolve the same store instance; the app's own registrations (options, logging, store) are unchanged after `AddCommandeer`. |
| W2 Chart page | `GET /api/forecast?city=&days=` sends `ForecastQuery` through `IDispatcher`: the same handler as the desktop app, with a failed `Result` mapped to a problem response. `/` is a static page using Chart.js (vendored in `wwwroot`, no CDN) that draws temperature, rain and cloud cover like D2, and refreshes every few seconds so changes made with `-r` appear. | M | W1 | endpoint tests for success, validation failure and an unknown city; manual chart check. |
| W3 `-r` and `-p` tests | Integration tests start the web app on a free port and drive it from outside. `-r "AddReading(Oslo, ...)"` followed by `GET /api/forecast` shows the reading. `-r "Requests()"` sees an in-memory counter that the HTTP calls changed. `-p "Cities()"` works with the app down and starts no web server, so the port stays free. Exit codes follow A3. The README shows the two-window commands. | M | W2, R2 | the integration tests pass on Windows and Linux; manual check with the README's commands. |

#### 3.5.4 Hotel California

**Goal:** a test app that shows the framework in a long-running host, and has some fun doing it: you can book, but
you can never check out. It is not one of the MVP demo apps, and no milestone check depends on it.

| Slice | Content | Size | Depends on | Done when |
|---|---|---|---|---|
| S4b Hotel California | A second console sample next to the booking sample, which stays as it is. `samples/HotelCalifornia` has its own projects, `HotelCalifornia.Console` and `HotelCalifornia.Console.Tests`. It reuses the booking sample's data and availability libraries (`BookingData`, `BookingApp`) by project reference and has its own handlers, formatter, `hotels.json` and banner. A simple `Book(hotelId, stay, roomType)` returns a booking id; there is no `Cancel` or `CheckOut`. A background service started in `OnStart` extends every open stay by a night on a fixed interval and saves it. `Exit()` still closes the console (no framework change), but the stays keep growing in a container started with `docker compose up` (a `Dockerfile` and `compose.yaml` in the sample folder), and stopping the compose project is the only way to stop them. Added 2026-12-14 at the user's request; changed the same day from a rename of the booking sample to a sample of its own. | M | S4 | `Book` tests, including that no cancel command exists; the extender tested with a fake time source; `docker compose up` shows stays growing and `docker compose down` stops it (manual). |
| S4c Creepy view (optional) | Hotel California turns on live views (A12) and adds its own `Lobby()` view: the guest register redrawn every second, each stay growing night by night as the background service (S4b) extends it, and a clock that never reaches checkout time. `Watch(Bookings(H1), 2)` shows the same growth with the built-in view. It is the example of an app's own `IConsoleView`. Added 2026-12-14 at the user's request. | S | A12, S4b | view tests with a fake clock: each tick shows one more night; manual check in `docker compose up` with an attached terminal. |

---

## 4. Milestones

Each milestone has a direction: what someone can do at its end that they could not do before. Slices run
in the order given; a milestone is done when every slice in it is and its check passes. Optional slices
are collected in M11 and can be picked up at any time once their dependencies are met.

| # | Milestone | Direction: at the end you can… | Slices, in order | Check |
|---|---|---|---|---|
| M0 | Review fixes (done) | rely on what exists: handler check, case-insensitive names, structs, "did you mean" | F1, F3–F7 | closed 2026-12-13 |
| M1 | Output as data | get every result as the handler's C# object in any number of outputs, as the JSON standard by default or through the app's own formatter; errors with per-field details | H1 (done), C0 (done), N1 (done), C1 (done), H2a, H2b, S4 | the booking sample prints its own polished text through its formatter; an app with no output attached prints JSON; [MVP samples 1.3–1.4](commandeer-mvp-samples.md#13-its-own-text) work as written |
| M2 | Inside other apps | host the session inside a desktop app and show a typed result as a chart, with one DI setup for every host | H3, D1, D2 | in the weather desktop app, `Forecast(Oslo, 3)` typed in the text box draws temperature, rain and cloud cover; [MVP samples 3.1–3.2](commandeer-mvp-samples.md#31-the-form) work as written |
| M3 | From another window | run lines and scripts with `-p` and exit codes, and drive any running app (a console app with its prompt open, the weather desktop app) from a second terminal with `-r` | N3, A3, A9, R1, F11, R2, F12, R3, F13, R8, F14, S6, D4, F16, F17, F18 | the booking smoke script runs as a `-p` script in CI; the desktop chart redraws for a line typed in another window; [MVP samples 1.5–1.6 and 3.3](commandeer-mvp-samples.md#15-from-a-script-in-ci) work as written |
| M4 | ASP.NET | add Commandeer to an existing ASP.NET app's DI stack and question it with `-r` and `-p` without starting a second web server | R0, N4, R4, R9, R11, W1, W2, W3 | the spike's answers are in the ASP.NET doc; in the weather web app, a reading added with `-r` shows on the chart page, and `-p` works with the app down; [MVP samples 4](commandeer-mvp-samples.md#4-weather-web-aspnet) works as written |
| M5 | A dependable pipeline | trust every request to be validated, logged, cancellable and safe from exceptions, written once | C2, C3, C4, C5, C8, A2, A5 | the booking sample's validators on FluentValidation; Ctrl+C cancels a long command; a log line per request; a handler can send a nested request in its scope, and callers can chain results with `BindAsync` |
| M6 | Startup configuration | declare startup arguments and options as records, validated before the app starts | N2, P2, P8, P9 | the booking sample starts from `BookingArgs`; bad arguments list every problem with the usage |
| M7 | Comfortable commands | type quoted, named and rest arguments, read per-command help, be asked for what is missing | P3, P4, P7, A1, A10, A11, P5, P6 | `Help(Name)` shows described parameters; a command with missing arguments prompts for them; a script books a room into `$b` and cancels it with `Cancel($b)` |
| M8 | A new app in minutes | start from `dotnet new`, test a command in five lines, read results as plain text without a formatter, install from NuGet | X1, A7, X2, X3, N5, N6, A8, X6, R6 | a fresh template app with one query and one test builds and passes in CI; each of the four packages installs from nuget.org into a fresh project |
| M9 | Full CQRS sample | see, in the booking sample, a write side with events and a read model kept current by them | C6, S1, S2, R7, S3 | book a room, then `Availability` shows one less, from the read model, and a terminal running `-r --watch` shows the `RoomBooked` event; [MVP samples 1.2 and 1.6](commandeer-mvp-samples.md#12-a-command-with-an-event) work as written |
| M10 | Polished booking console | use the booking console as a showcase: Ctrl+C, colours, history and completion, and a walkthrough | F10, F15, A4, A6, S5, S7 | the walkthrough's steps run as written, and every row of the [MVP table](commandeer-mvp-samples.md#5-what-the-mvp-must-provide) is done |
| M11 | Optional polish | – | C7, X5, X7, H5, R10, A12, S4c | per slice |

Why this order: the four directions come first. M1 fixes the public shape of output (objects, JSON,
own formatters) before anything builds on it; M2 puts the session inside other apps; M3 drives them from
another window; M4 brings in ASP.NET. Each of these four ends in a sample a user can run: the polished
booking console's output (M1), the weather desktop chart (M2), both driven from a terminal (M3) and the
weather web app (M4). M5 then hardens what M3 and M4 expose; params work (M6, M7) is
independent and can run in parallel with M3 to M5; M8 needs a stable surface to package and template.

---

## 5. Cross-cutting rules

* **Branching:** one branch per group of slices, one commit per slice, merged to `master` when green.
* **Boundaries:** packages follow design 2.2: App and Cqrs never reference each other, Console is where
  they meet, and each package references only those below it (checked by N1's test). New areas start as
  namespaces inside an existing package.
* **Naming:** Commandeer is the product name; projects, assemblies, root namespaces and packages are
  `Commandeer.*` (N1).
* **Breaking changes:** signatures may change freely until the first published release (N6). After that, semantic versioning.

## 6. Risks

| Risk | Impact | Mitigation |
|---|---|---|
| Reflection invoker bugs | handlers not found or called wrongly | thorough dispatcher tests; the generator (X5) reuses them |
| FluentValidation changes its API or licence | validators need edits | validators are plain app classes behind one behaviour (C4); only the behaviour talks to the library |
| Replacing `IConsoleShell` with sinks and formatters (H2a) breaks apps | every app's shell needs moving | done in H2a, before the first release (N6, no compatibility promise yet); the booking app's shell became `BookingTextFormatter` one for one, output byte for byte unchanged |
| JSON by default is not friendly at an interactive prompt | new apps look raw until they add a formatter | the opt-in plain-text formatter with `IValueFormatter<T>` per type (A7); the booking app shows a full custom formatter |
| Desktop hosts call into the session from the UI thread | frozen UI or cross-thread exceptions | sinks run on the caller's context and one command runs at a time (H3 tests); long work stays async |
| Terminal UI library changes or is dropped | the terminal window host breaks | kept in an optional add-on (H5); the core has no third-party UI dependency |
| Inline handlers (A8) grow into a second programming model | two ways to do everything | lambdas become ordinary requests and handlers; docs show moving to classes |
| Line editing differs between terminals | broken input on some consoles | only when interactive; fall back to `ReadLine` (A6) |
| The attach pipe opens a way into a running, possibly production, process | someone runs queries, or commands, against live state | secured like a REST API (design 6.13, D21): off until the app's code turns it on; local only; nothing reachable until mapped, each request and watched event type with its own authorization (R1, R7, R9); every caller identified and every attempt audited, refused ones included (R8); tokens where OS users are shared (R10); only deployed code runs; IIS identities checked in the spike (R0) |
| `-p` runs the app's startup code without the host | services that expect a started host fail, or code in `Program.cs` (migrations) runs | the host's services are built but not started; the app registers the startup work its commands need; `-r` is the main mode (R4, ASP.NET doc section 3) |
| Attach is seen as unsafe, and teams refuse the framework | adoption stops at the security review | presented as an operations console like the Rails console, `dotnet-counters` or `kubectl exec`, never as a side door or a way to patch production; a security page with the threat model and a production checklist (R8); guarantees as named tests; `SECURITY.md` (N6) |
| Samples need chart and UI libraries (ScottPlot, Chart.js) | a library change breaks a sample, or one creeps into the framework | only sample projects reference them; Chart.js is vendored in `wwwroot`; the chart series are built by plain, tested classes (D2) |
| The WinForms sample builds only on Windows | the Linux CI cannot check it | the Linux CI builds `Commandeer.Ci.slnf`, the solution without `WeatherDesktop` and `WeatherDesktopTest`; what it relies on is tested in H3 and D1 |
| The booking sample leaks into the framework | the framework fits one business | no framework slice depends on sample types; framework docs use a neutral example (design D17) |
| Projection drift on files or external stores | stale reads | idempotent projections, rebuild at startup (S2) |

## 7. Tracking checklist

By milestone, in order.

M0 Review fixes (closed)

- [x] F1 Handler check at startup
- [x] F3 Case-insensitive names
- [x] F4 Blank line does not exit
- [x] F5 Struct requests
- [x] F6 Constructor rejection is validation
- [x] F7 "Did you mean"

M1 Output as data

- [x] H1 Session API
- [x] C0 Command and query dispatch (taken early, outside the milestone order)
- [x] N1 Names and the dependency rule
- [x] C1 Error codes and details
- [x] H2a Output sinks and text output
- [x] F8 Output review leftovers
- [x] H2b JSON standard
- [x] S4 Polished console output
- [ ] S4b Hotel California (taken right after S4, outside the milestone's check)

M2 Inside other apps

- [x] H3 Embedding
- [x] D1 Weather sample library
- [x] D2 Desktop shell and chart

M3 From another window

- [x] N3 Cmd package
- [x] A3 `-p` runs and scripts
- [x] A9 `--output json`
- [x] R1 Attach pipe in any host
- [x] F11 Attach review leftovers
- [x] R2 `-r` client
- [x] F12 Client review leftovers
- [x] F13 Prompt review leftovers
- [x] R3 Interactive attach
- [x] R8 Caller identity and audit
- [x] F14 Security review leftovers
- [x] S6 Scripts and a second window
- [x] D4 Driven from a terminal
- [x] F16 Runs review leftovers
- [x] F17 Desktop attach review leftovers
- [x] F18 Attach shutdown leftovers

M4 ASP.NET

- [ ] R0 ASP.NET spike
- [ ] N4 Asp package
- [ ] R4 Generic host package
- [ ] R9 ASP.NET authorization for attach
- [ ] R11 `-r` against an app under another account
- [ ] W1 Existing DI stack first
- [ ] W2 Chart page
- [ ] W3 `-r` and `-p` tests

M5 A dependable pipeline

- [ ] C2 Behaviour infrastructure
- [ ] C3 Exception behaviour
- [ ] C4 Validation behaviour (FluentValidation)
- [ ] C5 Logging behaviour
- [ ] A2 Cancellation
- [ ] C8 Chaining in code
- [ ] A5 Logging setup

M6 Startup configuration

- [ ] N2 App package (replaces P1)
- [ ] P2 Startup-argument records
- [ ] P8 Configuration in DI (was F2)
- [ ] P9 Startup-argument validation

M7 Comfortable commands

- [ ] P3 Quoted values
- [ ] P4 Named arguments
- [ ] P7 Descriptions
- [ ] A1 `Help(Name)`
- [ ] A10 Prompt for missing arguments
- [ ] A11 Session variables
- [ ] P5 Rest parameters
- [ ] P6 Converters

M8 A new app in minutes

- [ ] X1 Testing package
- [ ] A7 Plain-text formatter (opt-in)
- [ ] X2 Sample
- [ ] X3 Template
- [ ] N5 Package build (replaces X4)
- [ ] N6 Publish
- [ ] A8 Inline handlers
- [ ] X6 Scaffolding
- [ ] R6 Connect tool (optional)

M9 Full CQRS sample

- [ ] C6 Events
- [ ] S1 `BookRoom`
- [ ] S2 Read model
- [ ] R7 Watch events
- [ ] S3 Save after commands (optional)

M10 Polished booking console

- [ ] F10 Booking console review leftovers
- [ ] F15 Scripts review leftovers
- [ ] A4 Coloured console output
- [ ] A6 Line editing
- [ ] S5 Console comfort
- [ ] S7 Walkthrough

M11 Optional polish

- [ ] C7 Timing (optional)
- [ ] X5 Analyzers, generator (optional)
- [ ] X7 Spectre add-on (optional)
- [ ] H5 Terminal window host (optional)
- [ ] R10 Token sign-in for attach (optional)
- [ ] A12 Live views (optional)
- [ ] S4c Creepy view (optional)

## 8. Smoke script for the sample app

Run after every slice. Expected output is unchanged unless the slice says otherwise. Since S6 the commands are
`samples/BookingApp/scripts/smoke.cmdr` and their expected output, with a fixed clock, is
`samples/BookingApp/scripts/smoke.expected.txt`; `SmokeScriptTests` in `ConsoleBookingAppTest` runs the script with
`-p --script --continue` and compares the two (design D27, D33), so `dotnet test` checks it in CI. A slice that
changes the booking output updates `smoke.expected.txt` in the same change.

```powershell
cd E:\repos\Guestline
dotnet build
dotnet test
```

By hand, from the sample (the `Search` line shows today's dates; exit code 2, the parse error of
`Availability(H1, 2027, SGL)` being the first failure):

```powershell
cd E:\repos\Guestline\samples\BookingApp\ConsoleBookingApp
$env:DOTNET_ENVIRONMENT = "dev"
dotnet run --no-launch-profile -- --hotels hotels.json --bookings bookings.json -p --script ../scripts/smoke.cmdr --continue; $LASTEXITCODE
```

At the prompt (`dotnet run --launch-profile ConsoleBookingApp-With-Args`) the same lines show the banner once, then
the same outcomes after each `booking> `.
