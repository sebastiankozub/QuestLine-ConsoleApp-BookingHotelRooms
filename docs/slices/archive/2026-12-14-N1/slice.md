# N1 Names and the dependency rule

Status: done (2026-12-14)
Plan row: | N1 Names and the dependency rule | Rename projects, assemblies and root namespaces to the package IDs: `QuickConsole.Abstractions` → `Commandeer.Cqrs.Abstractions`, `QuickConsole.Cqrs` → `Commandeer.Cqrs`, `QuickConsole` → `Commandeer.Console` (framework code inside `Commandeer.*` writes `System.Console`, which the namespace would otherwise hide). The product is renamed from QuickConsole to Commandeer (design open question 10), with `QuickConsoleApp` → `CommandeerApp` and `AddQuickCqrs` → `AddCommandeerCqrs`. Add an architecture test that every framework assembly references only the assemblies below it in design 2.2. Docs, samples and the user guide follow the new names. Best done early, while renaming is cheap. | S | – | the rename builds and tests green; the dependency test fails when a forbidden reference is added. |

## Goal

An app developer references `Commandeer.Cqrs.Abstractions`, `Commandeer.Cqrs` and `Commandeer.Console` under the names
they will install from NuGet, and a test stops any framework assembly from referencing one above it in
the package graph (design 2.2).

## Out of scope

- New packages: `Commandeer.App` (N2), `Commandeer.Cmd` (N3), `Commandeer.Asp` (N4). The rule table lists only the three
  assemblies that exist; each of those slices adds its row.
- NuGet metadata, one shared version, packing and publishing (N5, N6).
- FluentValidation in `Commandeer.Cqrs` (C4); the graph test checks only `Commandeer.*` references, not third-party.
- Renaming the solution file (`Guestline.sln`) and the sample projects (`BookingApp`, `ConsoleBookingApp`, …).
- Any behaviour change: no public type, member or message changes except its namespace.
- Archived slices in `docs/slices/archive/` keep the old names (they are history).

## Segment and rules

Touches all three segments by name only (cqrs: `Commandeer.Cqrs.Abstractions`, `Commandeer.Cqrs`; params and app:
`Commandeer.Console`), plus tests and docs.

- params and cqrs never reference each other; app is the only place they meet. The new test makes this
  mechanical: `Commandeer.Cqrs` may reference only `Commandeer.Cqrs.Abstractions`.
- Framework tests do not reference `samples/`.
- Namespace mapping, one for one:
  `QuickConsole.Abstractions` → `Commandeer.Cqrs.Abstractions`, `QuickConsole.Cqrs` → `Commandeer.Cqrs`,
  `QuickConsole` → `Commandeer.Console`, `QuickConsole.Core` → `Commandeer.Console.Core`,
  `QuickConsole.Commands` → `Commandeer.Console.Commands`.
- Inside `Commandeer.Console.*` the bare name `Console` means the namespace, so framework code writes
  `System.Console` (today: `CommandeerApp.Input` and its `<see cref="Console.In"/>`). App code that only
  has `using Commandeer.Console;` is not affected.
- The graph is read from compiled metadata (`Assembly.GetReferencedAssemblies()`), so it reflects what the
  code really uses; a project reference with no used type does not appear. That is the stricter check.

## Examples

Rule table under test (design 2.2, today's part):

| Assembly | May reference (`Commandeer.*`) |
|---|---|
| `Commandeer.Cqrs.Abstractions` | nothing |
| `Commandeer.Cqrs` | `Commandeer.Cqrs.Abstractions` |
| `Commandeer.Console` | `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` |

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | the built `Commandeer.Cqrs.Abstractions` | its `Commandeer.*` references are read | none | `DependencyRuleTests.Abstractions_references_no_framework_assembly` | [x] |
| 2 | the built `Commandeer.Cqrs` | its `Commandeer.*` references are read | only `Commandeer.Cqrs.Abstractions` | `DependencyRuleTests.Cqrs_references_only_abstractions` | [x] |
| 3 | the built `Commandeer.Console` | its `Commandeer.*` references are read | a subset of `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` | `DependencyRuleTests.Console_references_only_cqrs_and_abstractions` | [x] |
| 4 | a made-up graph where `Commandeer.Cqrs` references `Commandeer.Console` | the rule checks it | one violation: "Commandeer.Cqrs must not reference Commandeer.Console" | `DependencyRuleTests.Forbidden_reference_is_reported` | [x] |
| 5 | a made-up graph where `Commandeer.Cqrs.Abstractions` references `Commandeer.Cqrs` | the rule checks it | one violation naming both assemblies | `DependencyRuleTests.Reference_from_the_base_is_reported` | [x] |
| 6 | a made-up graph with an assembly `Commandeer.Cmd` that is not in the table | the rule checks it | a violation: "Commandeer.Cmd has no row in the dependency rule" (a new package must add its row) | `DependencyRuleTests.Unknown_framework_assembly_is_reported` | [x] |
| 7 | a made-up graph where `Commandeer.Console` references `System.Text.Json` and `Microsoft.Extensions.DependencyInjection` | the rule checks it | no violation (only `Commandeer.*` names are checked) | `DependencyRuleTests.Non_framework_references_are_ignored` | [x] |
| 8 | each of the three framework assemblies | its public types are listed | every type's namespace is the assembly name or starts with it plus `.` | `NamingTests.Public_types_live_under_the_assembly_name` | [x] |
| 9 | the renamed solution | `dotnet build` and `dotnet test` | builds with no new warnings; every existing test passes unchanged except its `using` lines | all suites | [x] |
| 10 | the repository after the rename | search code, project files and current docs for `QuickConsole.Abstractions`, `QuickConsole.Cqrs`, `namespace QuickConsole`, `using QuickConsole`, `QuickConsoleApp`, `AddQuickCqrs` | no hits outside `docs/slices/archive/` | by hand (grep) | [x] |
| 11 | the booking sample | run the smoke script | output unchanged | by hand | [x] |

Examples 4–7 test a pure rule (`DependencyRule.Check(graph) → violations`) so that "fails when a forbidden
reference is added" is proven without breaking the build: every forbidden edge between today's three
assemblies would also be a project cycle.

## Approach

1. Move folders and project files with `git mv` (keeps history):
   `QuickConsole.Abstractions/` → `Commandeer.Cqrs.Abstractions/`, `QuickConsole.Cqrs/` → `Commandeer.Cqrs/`,
   `QuickConsole/` → `Commandeer.Console/` (the README moves with it); `.csproj` names follow the folder.
2. Rename the test projects to match (decision A below):
   `QuickConsole.AbstractionsTest/` → `Commandeer.Cqrs.Abstractions.Tests/`,
   `UserInterfaceTest/` → `Commandeer.Console.Tests/`. Update `InternalsVisibleTo` in `Commandeer.Console.csproj`
   and `Commandeer.Cqrs.csproj`.
3. Update `Guestline.sln` paths and names; update `ProjectReference` paths in the framework, test and
   sample projects (`BookingApp`, `BookingAppTest`, `ConsoleBookingApp`, `ConsoleBookingAppTest`).
4. Change `namespace` and `using` lines in framework, framework tests and samples (mapping above).
   Fix `Console.In` → `System.Console.In` in `CommandeerApp.cs` and any other bare `Console` that stops
   compiling.
5. Build and test green (example 9).
6. New test project `Commandeer.Architecture.Tests` (decision B), referencing the three framework projects:
   `DependencyRule` (the table and `Check`), then examples 4–7 test-first, then 1–3 and 8 on the real
   assemblies. Add it to the solution.
7. Docs (below), then the grep of example 10 and the smoke script.

Deletes: nothing but the old folder names (moved, not copied).

## Docs

- `README.md` (root): project table and links to the new folders and names.
- `Commandeer.Console/README.md` (moved): diagram and text name the new assemblies; product name stays
  Commandeer; a "Changed" note for the namespace rename.
- `docs/user-guide/` (`README.md`, `getting-started.md`, `requests-and-handlers.md`,
  `dispatcher-only.md`): project references and `using` lines.
- `docs/commandeer-framework-design.md`: section 4 headings (`QuickConsole.Abstractions`,
  `QuickConsole.Cqrs`), section 8 "Current state"; 2.2's last rule points at the test's real name.
- `docs/commandeer-cqrs.md`: assembly and namespace names.
- `docs/commandeer-implementation-plan.md`: section 5 "Naming" still says packages are `QuickConsole.*`;
  change it to `Commandeer.*` with the product name Commandeer. Other mentions of old project names.
- `CLAUDE.md`: the framework project list, the "planned (plan N1)" bullet, the `Commandeer/README.md`
  path in the doc table.
- `.claude/skills/` (`project-status`, `slice-close`, `slice-implement`, `slice-new`): project names and
  the README path.

## Manual check

```powershell
cd E:\repos\Guestline
dotnet build
dotnet test
```

```powershell
cd E:\repos\Guestline\samples\BookingApp\ConsoleBookingApp
dotnet run --launch-profile ConsoleBookingApp-With-Args
```

Type the smoke script lines (plan section 8); output is unchanged.

Then, to see the real test fail: temporarily remove `Commandeer.Cqrs` from `Commandeer.Console`'s row in the rule
table, run `dotnet test --filter DependencyRuleTests`, and see example 3 fail with
"Commandeer.Console must not reference Commandeer.Cqrs". Put the row back.

## Notes

- Decided 2026-12-13: test projects are renamed to `Commandeer.Console.Tests` and
  `Commandeer.Cqrs.Abstractions.Tests` (A); the dependency and naming tests live in a new
  `Commandeer.Architecture.Tests` project (B). Branch: `feature/m1-output-as-data`.

- Close any running `ConsoleBookingApp` before building (lessons: a running sample locks the build).
- `git mv` the folders before editing files in them, so the history follows the files.
- Decided 2026-12-14 (design open question 10): the framework is renamed **Commandeer**, so the target
  names are `Commandeer.*` instead of the `Quick.*` names first used in this slice (never released).
  With it, `QuickConsoleApp` became `CommandeerApp` and `AddQuickCqrs` became `AddCommandeerCqrs`,
  `docs/quickconsole-*.md` became `docs/commandeer-*.md`, and `Guestline.sln` became `Commandeer.sln`.
- Closed 2026-12-14: build with 0 warnings; tests 108 + 66 + 10 + 9 + 4 green; smoke script as expected;
  review of the diff found nothing. Seen on the way, not part of N1: the sample's `Search` takes
  "tomorrow" from `DateTime.UtcNow`, so shortly after local midnight it starts on today's date; added to S4.
