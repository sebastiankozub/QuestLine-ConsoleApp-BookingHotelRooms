# N3 Cmd package

Status: done
Plan row: | N3 Cmd package | New Cmd project on Console. A3, A9 and R1–R3 are built here, not in Console. The `-r` client path checks arguments and connects without building the app (R2). Decided before the M3 night run (design D26, D33): project `Commandeer.Cmd` with tests in `Commandeer.Cmd.Tests`, both in `Commandeer.sln` and `Commandeer.Ci.slnf`; its row in `Commandeer.Architecture.Tests` allows Console and the packages below it; Console gets `InternalsVisibleTo("Commandeer.Cmd")` for its one internal seam (raw arguments, starting the pipe with the session, registering `RunMode`); no new NuGet package (a Microsoft `System.*` or `Microsoft.Extensions.*` one is approved if needed, anything else blocks). | S | N1 | Console has no pipe or runner code; the dependency test covers Cmd. |

## Goal

The framework has a `Commandeer.Cmd` package (design 2.2, D19, D26) that the `-p` runner, the attach pipe
and the `-r` client (A3, A9, R1–R3) are built into, so an app that never runs from another window takes no
pipe or runner code, and a test keeps Console free of it and Cmd above Console in the package graph.

## Out of scope

- Any behaviour: no `-p` runner, `RunOrProcessAsync`, exit codes or `RunMode` (A3), `--output json` (A9),
  pipe server, `EnableAttach`, `MapAttach*` (R1), `CommandeerAttach.TryRunClientAsync` (R2), the
  interactive client (R3). N3 adds no public type.
- Console's internal seam members (raw arguments, starting the pipe with the session, registering
  `RunMode`): each comes with the slice that first uses it (A3 for raw arguments and `RunMode`, R1 for the
  pipe). N3 adds only the `InternalsVisibleTo` that lets Cmd see them.
- `Commandeer.App` (N2) and `Commandeer.Asp` (N4) and their rows in the rule table.
- The `windows-latest` CI job and `[Platform]` tests (design D33): they come with the first OS-specific
  code (R1). CI already builds `Commandeer.Ci.slnf`, so the new projects are built and tested there
  without a workflow change.
- NuGet metadata and packing (N5).
- User guide: no public API changes, so `docs/user-guide` does not change (A3 and R2 add the pages).

## Segment and rules

Touches the app segment's packaging only (`Commandeer.Console`, new `Commandeer.Cmd`) and the
architecture tests.

- Package graph (design 2.2): Cmd may reference Console and the packages below it. Today that is
  `Commandeer.Console`, `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` (App joins all rows with N2).
- Nothing in Console references Cmd; Console keeps no pipe or runner code (D26).
- The graph is read from compiled metadata, so an empty Cmd references no `Commandeer.*` assembly yet;
  its row is what A3 and R1 are then checked against.
- Framework tests do not reference `samples/`.
- Every public and internal member gets XML docs; Cmd generates its doc file like the other framework
  projects (CLAUDE.md conventions), and builds with 0 warnings.
- No new NuGet package.

## Examples

Rule table under test after N3:

| Assembly | May reference (`Commandeer.*`) |
|---|---|
| `Commandeer.Cqrs.Abstractions` | nothing |
| `Commandeer.Cqrs` | `Commandeer.Cqrs.Abstractions` |
| `Commandeer.Console` | `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` |
| `Commandeer.Cmd` | `Commandeer.Console`, `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` |

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a made-up graph where `Commandeer.Cmd` references `Commandeer.Console`, `Commandeer.Cqrs` and `Commandeer.Cqrs.Abstractions` | the rule checks it | no violation | `DependencyRuleTests.Cmd_may_reference_console_and_below` | [x] |
| 2 | a made-up graph where `Commandeer.Console` references `Commandeer.Cmd` | the rule checks it | one violation: "Commandeer.Console must not reference Commandeer.Cmd" | `DependencyRuleTests.Console_must_not_reference_cmd` | [x] |
| 3 | a made-up graph with an assembly `Commandeer.Unknown` that is not in the table | the rule checks it | "Commandeer.Unknown has no row in the dependency rule" (the existing test used `Commandeer.Cmd` as its unknown name, which now has a row; only the made-up name changes) | `DependencyRuleTests.Unknown_framework_assembly_is_reported` | [x] |
| 4 | the built `Commandeer.Cmd` (loaded by name: it has no types yet) | its `Commandeer.*` references are read | no violation of its row | `DependencyRuleTests.Cmd_references_only_console_and_below` | [x] |
| 5 | the built `Commandeer.Console` | its referenced assemblies are read | neither `System.IO.Pipes` nor `System.Net.Sockets` (where the named pipe and the Unix domain socket live): Console has no pipe code | `DependencyRuleTests.Console_has_no_pipe_code` | [x] |
| 6 | the built `Commandeer.Console` | its `InternalsVisibleTo` attributes are read | one names `Commandeer.Cmd` (the seam of D26) | `DependencyRuleTests.Console_shows_its_internals_to_cmd` | [x] |
| 7 | the four framework assemblies, Cmd included | their public types are listed | every type's namespace is the assembly name or starts with it plus `.` | `NamingTests.Public_types_live_under_the_assembly_name` | [x] |
| 8 | `Commandeer.Cmd.Tests` | it runs | the Cmd assembly it tests is `Commandeer.Cmd`, so the test project is wired and runs in CI before A3 adds real tests | `CmdPackageTests.Tests_run_against_the_cmd_assembly` | [x] |
| 9 | `Commandeer.sln` and `Commandeer.Ci.slnf` | `dotnet sln list` / reading the filter | both list `Commandeer.Cmd` and `Commandeer.Cmd.Tests` | by hand | [x] |
| 10 | the solution | `dotnet build` and `dotnet test` (also `dotnet test Commandeer.Ci.slnf`) | 0 warnings, all green | all suites | [x] |
| 11 | `Commandeer.Console` | search its code for runner or pipe code (`NamedPipe`, `Socket`, `ExitCode`, `-p`, `--script`) | no hits | by hand (grep) | [x] |

## Approach

1. `Commandeer.Cmd/Commandeer.Cmd.csproj`: `net8.0`, `ImplicitUsings`, `Nullable`,
   `GenerateDocumentationFile`, `InternalsVisibleTo("Commandeer.Cmd.Tests")`, one `ProjectReference` to
   `Commandeer.Console`. No source files yet (root namespace `Commandeer.Cmd` from the project name).
2. `Commandeer.Cmd.Tests/Commandeer.Cmd.Tests.csproj`: same test packages and versions as
   `Commandeer.Console.Tests`, reference to `Commandeer.Cmd`, `CmdPackageTests.cs` (example 8, loading
   the assembly with `Assembly.Load("Commandeer.Cmd")`).
3. Add both projects to `Commandeer.sln` (at the root, like the other framework projects) and to
   `Commandeer.Ci.slnf`.
4. `Commandeer.Console/Commandeer.Console.csproj`: add `InternalsVisibleTo` `Commandeer.Cmd`.
5. `Commandeer.Architecture.Tests`: reference `Commandeer.Cmd`; test-first examples 1–3, then add the
   `Commandeer.Cmd` row to `DependencyRule.Allowed` (and update its doc comment: N3 done); then 4–7 on the
   built assemblies (Cmd loaded by name in `DependencyRuleTests` and `NamingTests`).
6. Build, test, grep (examples 9–11), docs.

Deletes: nothing.

## Docs

- `CLAUDE.md`: the framework list names `Commandeer.Cmd` too.
- `README.md` (root): project table gets `Commandeer.Cmd` (the `-p` runner, attach pipe and `-r` client,
  coming with A3 and R1–R3).
- `Commandeer.Console/README.md`: package table and the "Package graph" status row mention Cmd.
- `docs/commandeer-framework-design.md`: section 8 "Current state", cross-cutting row (projects now
  include `Commandeer.Cmd`).
- `docs/commandeer-implementation-plan.md`: tick N3 at close.
- No user guide change (no public behaviour).

## Manual check

```powershell
cd E:\repos\Guestline
dotnet build
dotnet test
dotnet sln list
```

The smoke script (plan section 8) is unaffected: N3 changes no behaviour. Piping it into the booking
console once confirms that.

## Notes

- Decided overnight: N3 adds no type to `Commandeer.Cmd` and no seam member to Console, only the project,
  its tests, the rule row and `InternalsVisibleTo`, because the plan row puts the runner and pipe in A3 and
  R1–R3 and the seam (D26) only serves code those slices write; an empty public `CommandeerAttach` would
  be API with no behaviour.
- Decided overnight: "Console has no pipe or runner code" is checked mechanically by Console's metadata
  having no `System.IO.Pipes` or `System.Net.Sockets` reference (example 5), plus a grep for runner code
  (example 11), because the plan row's "done when" asks for it and runner code has no single assembly to
  test for.
- Decided overnight: the existing `Unknown_framework_assembly_is_reported` changes its made-up assembly
  name from `Commandeer.Cmd` to `Commandeer.Unknown`, because `Commandeer.Cmd` now has a row (N1's slice
  wrote that each new package adds one); what it checks is unchanged.
- Decided overnight: examples approved by the night run (`.claude/autonomous.md`).
- Red runs: example 1 failed on "Commandeer.Cmd has no row in the dependency rule"; 4 and 7 on
  `FileNotFoundException` for `Commandeer.Cmd` (not yet referenced by the architecture tests); 6 on
  "exactly one item equal to Commandeer.Cmd, but was Commandeer.Console.Tests". Examples 2, 3 and 5 passed
  right away: the rule already rejects any reference not in Console's row, the unknown-name check is
  unchanged (only the made-up name moved), and Console had no pipe code before N3. They stay as guards.
- Example 9: `dotnet sln Commandeer.sln list` lists both projects (added `--in-root`), and
  `Commandeer.Ci.slnf` names both. Example 11: the grep for `NamedPipe`, `Socket`, `ExitCode`, `"-p"` and
  `--script` in `Commandeer.Console/**/*.cs` has no hits.
- Smoke script (plan section 8) piped into the booking console: output as expected, no `*.json.saved` left.
- Gate at close: `dotnet build` 0 warnings; `dotnet test` green: Cqrs.Abstractions.Tests 25,
  Architecture.Tests 16, Cmd.Tests 1, Console.Tests 149, WeatherSampleTest 29, WeatherDesktopTest 12,
  BookingAppTest 4, ConsoleBookingAppTest 75.
- Review (still true at close): examples 4 (`Cmd_references_only_console_and_below`) and 7 (`NamingTests`
  for Cmd) pass trivially while Cmd has no source: the compiler drops the unused reference to Console and
  there are no public types, so for now they prove only that the assembly loads. They start to bite when
  A3 and R1 add code.
- Review: example 5 is a metadata guard for named pipes and Unix domain sockets only; runner code
  (exit codes, `-p` parsing) is kept out of Console by the grep of example 11, re-run by the reviewer with
  no hits.
- Review: Console's `InternalsVisibleTo("Commandeer.Cmd")` has no public key, like the
  `Commandeer.Console.Tests` entry. Fine while nothing is strong-named; N5 checks it if signing comes in
  (added to N5's row).
- Review nits, left as they are: `CmdPackageTests` is a non-sealed `public class` without XML docs on its
  test method, consistent with the other test classes; the root README's `Commandeer.Cmd` row is plain
  code text, not a link, because the folder has no README yet (link it once A3 adds one).
