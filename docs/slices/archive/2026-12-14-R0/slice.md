# R0 ASP.NET spike

Status: done
Plan row: | R0 ASP.NET spike | Answers the open points in [commandeer-aspnet.md](commandeer-aspnet.md) section 4 (argument parsing, IIS identity, containers, App Service, shutdown, startup order) with small tests or manual runs, and records them there. Decided before the M4 night run (design D35): runs first in the night; point 1 is a test in `Commandeer.Cmd.Tests` (command-line configuration given `-r`/`-p` items, and `WithoutOwnArguments`), point 5 comes from R2's and F17's tests, points 6 and 7 are R4's tests; points 2 (IIS: `OperatorsGroup` plus R11), 3 (containers) and 4 (App Service: `-p` only until checked) are recorded with their expected answers as open manual checks for the owner. | S | R1 | each open point has an answer in the doc; R4 and R5 adjusted to them; the point-1 test passes; points 2–4 are listed in the doc as open manual checks. |

## Goal

An app developer reading `docs/commandeer-aspnet.md` finds each open point of section 4 answered (or listed as an
open manual check with its expected answer), and a generic-host or ASP.NET app can pass
`CommandeerAttach.WithoutOwnArguments(args)` to its own `CreateBuilder` so Commandeer's `-r`/`-p` switches never
reach, break or pollute the host's command-line configuration.

## Out of scope

- The `Commandeer.Asp` package and its projects (N4), `AddCommandeer(...).AddAttach()` as a hosted service and
  `RunOrProcessAsync` (R4). R4 writes the tests that answer points 6 (a line running while the host stops) and 7
  (listening only after `ApplicationStarted`); R0 only records in the doc that they are R4's and what they expect.
- `--app-account` (R11): when R11 adds its switch to `CommandeerSwitches`, `WithoutOwnArguments` leaves it out with
  the others; R0 does not add it.
- Running under IIS, in a container or on Azure App Service: points 2-4 are open manual checks for the owner (D35).
- `RequireAuthorization` (R9), the weather web sample (W1-W3).
- Any change to how `CommandeerApp.CreateBuilder` strips its switches: it already does (`CommandeerSwitches.RemoveFrom`);
  `WithoutOwnArguments` reuses it.

## Segment and rules

Cmd (`Commandeer.Cmd/CommandeerAttach.cs`), tests in `Commandeer.Cmd.Tests`; docs. No change in Console's behaviour
or in the CQRS core.

- No new package (D35): `Microsoft.Extensions.Configuration.CommandLine` already reaches `Commandeer.Cmd.Tests`
  through `Commandeer.Console`; the test uses `new ConfigurationBuilder().AddCommandLine(args)`, the same provider
  `WebApplication.CreateBuilder(args)` and `Host.CreateApplicationBuilder(args)` add (no switch mappings).
- Narrowest access: `WithoutOwnArguments` is the only new public member (the name the aspnet doc section 3 and plan
  R4 give); it delegates to the internal `CommandeerSwitches.RemoveFrom`, so console apps and host apps strip the same
  switches.
- Every new member gets `///` docs; public behaviour changes, so `docs/user-guide/attach.md` changes too.
- Framework tests do not reference `samples/`.
- Spike rows record what the provider does: if the provider behaves otherwise than a row's "Then" for rows 1-4, the
  implementer records the observed behaviour in the row, the test and the doc (that is the spike's answer), and says so
  under Notes. Rows 5-9 (`WithoutOwnArguments`) are ordinary examples.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `["-r", "Cities()"]`, then `["-p", "Cities()"]` | each is given to `new ConfigurationBuilder().AddCommandLine(args).Build()` | nothing throws and the configuration has no keys (a single-dash switch without a mapping is skipped, and a line without `=` is skipped) | `CommandLineConfigurationTests.Switch_and_plain_line_add_no_key` | [x] |
| 2 | `["-p", "AddReading(city=Oslo)"]` | given to `AddCommandLine` | the line with `=` becomes a stray key `AddReading(city` with value `Oslo)` | `CommandLineConfigurationTests.Line_with_equals_becomes_a_stray_key` | [x] |
| 3 | `["-r", "A()", "--pid", "42", "--timeout", "5"]` and `["-p", "--script", "f.cmdr", "--output", "json"]` | given to `AddCommandLine` | Commandeer's double-dash switches become stray keys: `pid`=`42`, `timeout`=`5`, `script`=`f.cmdr`, `output`=`json` | `CommandLineConfigurationTests.Own_double_dash_switches_become_stray_keys` | [x] |
| 4 | `["-p", "A()", "--continue", "--city", "Oslo"]`, and `["-p=A()"]` | given to `AddCommandLine` | `--continue` takes the next argument as its value (`continue`=`--city`), so the app's `city` is lost; `-p=A()` throws `FormatException` (a short switch with `=` and no mapping) | `CommandLineConfigurationTests.Continue_swallows_the_next_argument_and_short_equals_throws` | [x] |
| 5 | `["--city", "Oslo", "-p", "AddReading(city=Oslo)", "--continue", "-p", "--script", "f.cmdr", "--output", "json"]` | `CommandeerAttach.WithoutOwnArguments(args)`, then `AddCommandLine` | returns `["--city", "Oslo"]`; the configuration has exactly `city`=`Oslo` | `CommandLineConfigurationTests.Without_own_arguments_keeps_only_the_apps` | [x] |
| 6 | `["-r", "A()", "--pid", "42", "--timeout", "5", "--urls", "http://127.0.0.1:5280"]`, and `["-r", "--urls", "http://127.0.0.1:5280"]` (the prompt) | `WithoutOwnArguments`, then `AddCommandLine` | both return `["--urls", "http://127.0.0.1:5280"]`; the configuration has exactly `urls` | `CommandLineConfigurationTests.Without_own_arguments_strips_running_switches` | [x] |
| 7 | `["-p=A()", "--pid=3", "--continue=yes", "--city=Oslo", "/region", "North"]` | `WithoutOwnArguments`, then `AddCommandLine` | returns `["--city=Oslo", "/region", "North"]`; nothing throws; the configuration has `city`=`Oslo` and `region`=`North` (Commandeer's switches written with `=` are left out, the app's own forms kept) | `CommandLineConfigurationTests.Without_own_arguments_drops_equals_forms_of_own_switches_only` | [x] |
| 8 | any `args`, for example row 5's | `WithoutOwnArguments(args)` | returns a new array (not `args` itself) and leaves `args` unchanged, element for element | `CommandLineConfigurationTests.Without_own_arguments_returns_a_new_array` | [x] |
| 9 | `null` | `WithoutOwnArguments(null!)` | `ArgumentNullException` naming `args` | `CommandLineConfigurationTests.Without_own_arguments_rejects_null` | [x] |
| 10 | `docs/commandeer-aspnet.md` section 4 | read by hand | each point has an answer: 1 from rows 1-8; 5 from `AttachClientTests.Several_instances_need_pid`, `AttachClientTests.Pid_not_listening_gives_70` and `TwoProcessTests.Pid_chooses_between_two_running_consoles`; 6 and 7 named as R4's tests with their expected answer (6 follows F18: the connection closes at once without a reply, a started line keeps its caller until it ends and is audited `Failed`, a waiting one is dropped and audited `Refused`; no "stopping" reply); 2, 3 and 4 listed as open manual checks with their expected answers (D35) | by hand | [x] |
| 11 | the plan's R4 row and the aspnet doc's state line | read by hand | R4 no longer builds `WithoutOwnArguments` (R0 did, in `Commandeer.Cmd`) and points to point 6's F18 answer; the state line says the spike answered section 4 on 2026-12-14 except the owner's manual checks; R5 needs nothing (moved to W1-W3) | by hand | [x] |

## Approach

1. `Commandeer.Cmd.Tests/CommandLineConfigurationTests.cs` (new, `sealed`): rows 1-9. Rows 5-9 call
   `CommandeerAttach.WithoutOwnArguments` and compare with literal arrays (`Commandeer.Console` grants its internals
   to `Commandeer.Cmd`, not to `Commandeer.Cmd.Tests`; do not add an `InternalsVisibleTo` for this).
2. `Commandeer.Cmd/CommandeerAttach.cs`: `public static string[] WithoutOwnArguments(string[] args)`, which
   `ArgumentNullException.ThrowIfNull(args)` and returns `CommandeerSwitches.RemoveFrom(args)`; `///` docs with an
   `<example>` from aspnet doc section 3 (`WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args))`).
3. `docs/commandeer-aspnet.md`: state line; section 4 gets an "Answer" column (or answer lines under the table) per
   row 10, naming the tests; a short "Open manual checks (owner)" list for points 2-4 with what to run
   (IIS: an app pool identity with `OperatorsGroup` set, driven with `-r --app-account "IIS AppPool\<pool>"` once R11
   is in, from a shell in that group; containers: `docker exec <c> app -r "line"` as the app's user; App Service:
   Kudu console `-r`, `-p` only until checked). Section 3's snippet stays as is.
4. `docs/commandeer-implementation-plan.md`: R4 row adjusted (row 11). The R0 tick is `slice-close`'s.
5. `docs/user-guide/attach.md`: a short paragraph (before "Not yet") on `WithoutOwnArguments` for an app that hands
   `args` to another builder (a generic host's or ASP.NET's `CreateBuilder`), with what it strips and why (rows 2-4:
   stray keys, a lost argument after `--continue`, a `FormatException` for `-p=...`).
6. `Commandeer.Console/README.md` and the design doc: only if they promise something about section 4 that changed
   (search `commandeer-aspnet`, `stopping`, `WithoutOwnArguments`).

Nothing is deleted.

## Docs

- `docs/commandeer-aspnet.md` (answers, open manual checks, state line).
- `docs/commandeer-implementation-plan.md` (R4 row).
- `docs/user-guide/attach.md` (`WithoutOwnArguments`).
- Design doc and `Commandeer.Console/README.md` only where step 6 finds a stale promise.

## Manual check

- `dotnet build` and `dotnet test`; the smoke script runs in `SmokeScriptTests` (unchanged output).
- Read section 4 of `docs/commandeer-aspnet.md` against rows 10 and 11.

## Notes

- Decided overnight: `WithoutOwnArguments` is added in R0 to `CommandeerAttach` in `Commandeer.Cmd` (not in R4's
  Asp package), because design D35 puts the point-1 test with `WithoutOwnArguments` in `Commandeer.Cmd.Tests`, which
  can reference only `Commandeer.Cmd` and below, and the aspnet doc section 3 already calls it as
  `CommandeerAttach.WithoutOwnArguments`, the class `Commandeer.Cmd` owns. R4's row is adjusted to match.
- Decided overnight: point 6's expected answer ("replies 'stopping'") is replaced by F18's behaviour (closed at once
  without a reply), because F18 (design D34) settled what the attach server does when it stops while a line runs, and
  R4's hosted service stops that same server.
- Decided overnight: the signature is `string[] WithoutOwnArguments(string[] args)`, because section 3 passes its
  result straight to `WebApplication.CreateBuilder(string[])`.
- Open manual check (overnight): R0 point 2, IIS in-process hosting: run the app under an app pool identity with
  `AttachOptions.OperatorsGroup` set and, once R11 is in, drive it with `-r --app-account "IIS AppPool\<pool>"` from
  a shell whose user is in that group.
- Open manual check (overnight): R0 point 3, containers: `docker exec <container> <app> -r "line"` as the app's user
  reaches the instance; the socket is under `$XDG_RUNTIME_DIR/commandeer` or `/tmp/commandeer-<uid>/`.
- Open manual check (overnight): R0 point 4, Azure App Service: whether `-r` from the Kudu console reaches the site
  process; until checked the doc says `-p` only there.
- Rows 1-4 (spike): the command-line provider behaved exactly as the rows' "Then" said; nothing to record as
  different.
- Step 6: design 6.11 said "the open points to check"; it now points to R0's answers. `Commandeer.Console/README.md`
  shows `WithoutOwnArguments` in the package table and under the `-r` example.
- Review (night): rows 1-9 are each covered by the named test in `CommandLineConfigurationTests` (sealed, literal
  expected arrays and dictionaries, private helpers with `///` docs); the spike rows match the .NET 8
  `CommandLineConfigurationProvider`. `WithoutOwnArguments` calls `ThrowIfNull` and delegates to
  `CommandeerSwitches.RemoveFrom`, which always builds a new array, so row 8 holds for any input, an empty one
  included. Scope matches: the only new public member is `CommandeerAttach.WithoutOwnArguments(string[])`; no new
  package, no `InternalsVisibleTo`, no samples reference, nothing of R4, R9, R11 or W1-W3. Rows 10 and 11 hold.
- Review nits fixed at close: the `WithoutOwnArguments` summary is three sentences and names the long spellings
  `--process` and `--running`; attach.md names them too, says the switch names are reserved for Commandeer (an app's
  own `--timeout 30` or `--output file` is left out with its value) and that `-p`/`-r` take the next argument as
  their line only when it does not start with `-` (true before R0, now documented).
- Review nit left open: no row of this slice covers `--process`/`--running` through `WithoutOwnArguments`; it is
  the same `RemoveFrom` the console app's tests already cover, so no slice was filed.
