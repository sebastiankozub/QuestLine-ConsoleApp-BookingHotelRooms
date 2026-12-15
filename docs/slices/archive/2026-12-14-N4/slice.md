# N4 Asp package

Status: done
Plan row: | N4 Asp package | New Asp project on Cmd and `Microsoft.Extensions.Hosting`, with no ASP.NET Core framework reference, so workers can use it too (attach authorization later adds the standalone `Microsoft.AspNetCore.Authorization` and `Microsoft.IdentityModel` packages, R9 and R10). R4 is built here. Decided before the M4 night run (design D35): projects `Commandeer.Asp` and `Commandeer.Asp.Tests` (net8.0) in `Commandeer.sln` and `Commandeer.Ci.slnf`; `Microsoft.Extensions.Hosting` 9.0.0; R9 adds `Microsoft.AspNetCore.Authorization` 8.0.0; no other package. | S | N1, N3 | the dependency test covers Asp; the weather web sample (W1) references only Asp; the architecture test has Asp's row. |

## Goal

The framework has a `Commandeer.Asp` package (design 2.2, D35) on top of `Commandeer.Cmd` and
`Microsoft.Extensions.Hosting`, without the ASP.NET Core shared framework, that R4 (generic host), R9
(attach authorization) and the weather web sample (W1) are built on, with a test that keeps it above Cmd in
the package graph and keeps Cmd and below from referencing it.

## Out of scope

- Any behaviour or public type: `services.AddCommandeer(assemblies).AddAttach()`, the attach pipe as a
  hosted service, `IHost.RunOrProcessAsync(args)`, the options overload of `AddCommandeer` and sinks from
  the container all come with R4. N4 adds no public type.
- `InternalsVisibleTo` from Cmd or Console to Asp: R4 adds one only if its code needs an internal seam.
- `Microsoft.AspNetCore.Authorization` (R9) and `Microsoft.IdentityModel` (R10).
- The weather web sample and its "references only Asp" check (W1; the plan row's "done when" names it, but
  the sample does not exist until W1).
- `Commandeer.App` (N2) and its row in the rule table.
- NuGet metadata and packing (N5).
- CI workflow changes: both CI jobs build `Commandeer.Ci.slnf` / `Commandeer.sln`, so adding the projects
  there is enough.
- User guide: no public behaviour, so `docs/user-guide` does not change (R4 adds the hosting page).

## Segment and rules

Packaging only: new `Commandeer.Asp` and `Commandeer.Asp.Tests`, and `Commandeer.Architecture.Tests`.

- Package graph (design 2.2): Asp may reference Cmd and the packages below it; today that is
  `Commandeer.Cmd`, `Commandeer.Console`, `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` (App joins with
  N2). Nothing below Asp references it.
- No ASP.NET Core framework reference (`FrameworkReference Microsoft.AspNetCore.App` or
  `Microsoft.NET.Sdk.Web`), so workers can use Asp too; the only new package is `Microsoft.Extensions.Hosting`
  9.0.0 (D35).
- The graph is read from compiled metadata, so an empty Asp references no `Commandeer.*` assembly yet (the
  compiler drops unused references); its row is what R4 is then checked against.
- Every public and internal member gets XML docs; Asp generates its doc file like the other framework
  projects and builds with 0 warnings. Framework tests do not reference `samples/`.

## Examples

Rule table under test after N4:

| Assembly | May reference (`Commandeer.*`) |
|---|---|
| `Commandeer.Cqrs.Abstractions` | nothing |
| `Commandeer.Cqrs` | `Commandeer.Cqrs.Abstractions` |
| `Commandeer.Console` | `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` |
| `Commandeer.Cmd` | `Commandeer.Console`, `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` |
| `Commandeer.Asp` | `Commandeer.Cmd`, `Commandeer.Console`, `Commandeer.Cqrs`, `Commandeer.Cqrs.Abstractions` |

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a made-up graph where `Commandeer.Asp` references `Commandeer.Cmd`, `Commandeer.Console`, `Commandeer.Cqrs` and `Commandeer.Cqrs.Abstractions` | the rule checks it | no violation | `DependencyRuleTests.Asp_may_reference_cmd_and_below` | [x] |
| 2 | a made-up graph where `Commandeer.Cmd` references `Commandeer.Console` and `Commandeer.Asp` | the rule checks it | one violation: "Commandeer.Cmd must not reference Commandeer.Asp" | `DependencyRuleTests.Cmd_must_not_reference_asp` | [x] |
| 3 | the built `Commandeer.Asp` (loaded by name: it has no types yet) | its `Commandeer.*` references are read | no violation of its row | `DependencyRuleTests.Asp_references_only_cmd_and_below` | [x] |
| 4 | the five framework assemblies, Asp included | their public types are listed | every type's namespace is the assembly name or starts with it plus `.` | `NamingTests.Public_types_live_under_the_assembly_name` | [x] |
| 5 | `Commandeer.Architecture.Tests`, which references every framework project, Asp included | its `runtimeconfig.json` is read | it names only `Microsoft.NETCore.App`, not `Microsoft.AspNetCore.App`: no framework package pulls in the ASP.NET Core shared framework | `DependencyRuleTests.No_framework_package_needs_the_aspnetcore_shared_framework` | [x] |
| 6 | `Commandeer.Asp.Tests` | it runs | the assembly it tests is `Commandeer.Asp`, so the test project is wired and runs in CI before R4 adds real tests | `AspPackageTests.Tests_run_against_the_asp_assembly` | [x] |
| 7 | `Commandeer.Asp.csproj` | read it | `Microsoft.NET.Sdk`, `net8.0`, one `PackageReference` (`Microsoft.Extensions.Hosting` 9.0.0), one `ProjectReference` (`Commandeer.Cmd`), no `FrameworkReference` | by hand | [x] |
| 8 | `Commandeer.sln` and `Commandeer.Ci.slnf` | `dotnet sln list` / reading the filter | both list `Commandeer.Asp` and `Commandeer.Asp.Tests` | by hand | [x] |
| 9 | the solution | `dotnet build`, `dotnet test`, `dotnet test Commandeer.Ci.slnf` and `nightctl gate -Linux` | 0 warnings, all green | all suites | [x] |

## Approach

1. `Commandeer.Asp/Commandeer.Asp.csproj`: `Microsoft.NET.Sdk`, `net8.0`, `ImplicitUsings`, `Nullable`,
   `GenerateDocumentationFile`, `InternalsVisibleTo("Commandeer.Asp.Tests")`, `PackageReference`
   `Microsoft.Extensions.Hosting` 9.0.0, `ProjectReference` to `Commandeer.Cmd`. No source files yet.
2. `Commandeer.Asp.Tests/Commandeer.Asp.Tests.csproj`: same test packages and versions as
   `Commandeer.Cmd.Tests`, reference to `Commandeer.Asp`; `AspPackageTests.cs` (example 6).
3. Add both projects to `Commandeer.sln` (`--in-root`, like the other framework projects) and to
   `Commandeer.Ci.slnf`.
4. `Commandeer.Architecture.Tests`: reference `Commandeer.Asp`; test-first examples 1–2, then the
   `Commandeer.Asp` row in `DependencyRule.Allowed` (its doc comment: N4 done, only N2 App to come); then
   3–5 on the built assemblies (Asp loaded by name in `DependencyRuleTests` and `NamingTests`).
5. Build, test, gate (examples 7–9), docs.

Deletes: nothing.

## Docs

- `CLAUDE.md`: the framework list names `Commandeer.Asp` too (empty until R4).
- `README.md` (root): project table gets `Commandeer.Asp` (generic-host and ASP.NET hosting, coming with
  R4, R9); the sentence "`Commandeer.App` and `Commandeer.Asp` come later" keeps only App, and "four
  `Commandeer.*` projects" becomes five.
- `Commandeer.Console/README.md`: package table gets an Asp row; the "Package graph" status row mentions
  Asp (N4) above Cmd.
- `docs/commandeer-framework-design.md`: section 8 "Current state", cross-cutting row (projects now include
  `Commandeer.Asp`: N4).
- `docs/commandeer-implementation-plan.md`: tick N4 at close.
- No user guide change (no public behaviour).

## Manual check

```powershell
cd E:\repos\Guestline
dotnet build
dotnet test
dotnet sln list
pwsh scripts/night/nightctl.ps1 gate -Linux
```

The smoke script (plan section 8) is unaffected: N4 changes no behaviour, and `SmokeScriptTests` runs it in
`dotnet test`.

## Notes

- Decided overnight: N4 adds no type to `Commandeer.Asp`, only the project, its tests, the rule row and the
  `Microsoft.Extensions.Hosting` reference, because the plan row says "R4 is built here" (R4 is its own
  slice) and N3 set the same pattern for Cmd.
- Decided overnight: "no ASP.NET Core framework reference" is checked by the architecture tests'
  `runtimeconfig.json` naming no `Microsoft.AspNetCore.App` (example 5), because a framework reference in
  any referenced project flows into that file, and an empty assembly's metadata cannot show it.
- Decided overnight: the "weather web sample references only Asp" part of the plan row's "done when" is
  checked in W1, because the sample does not exist before W1 (design D35 lists W1 after N4 and R4).
- Decided overnight: examples approved by the night run (`.claude/autonomous.md`).
- Example 5 passed on its first run (nothing pulled in the shared framework yet); it was checked red by adding
  `FrameworkReference Microsoft.AspNetCore.App` to `Commandeer.Asp` for one run (it then listed two frameworks),
  then removed again. Examples 2 and 6 also passed at once: Cmd's row already forbids Asp, and 6 only checks wiring.
- Implemented overnight: `nightctl gate -Linux` green (Linux builds and tests `Commandeer.Ci.slnf`, Asp included);
  the smoke script runs inside `dotnet test` (`SmokeScriptTests`), unaffected since N4 changes no behaviour.
- Review: example 3 (`Asp_references_only_cmd_and_below`) cannot fail today, since the empty Asp assembly keeps no
  `Commandeer.*` reference in its metadata; examples 1 and 2 cover the row itself, and 3 starts to matter with R4.
- Review: example 5 only sees projects that `Commandeer.Architecture.Tests` references, so a future package left out
  of that csproj would escape it; the `DependencyRule.Allowed` doc comment now says a new package needs a
  `ProjectReference` there too.
- Review: `AspPackageTests.Tests_run_against_the_asp_assembly` checks wiring only (it loads the assembly by name), as
  the slice intends.
- Closed overnight: the root README and `CLAUDE.md` no longer call `Commandeer.Cmd` empty (older than N4, fixed while
  editing the same sentences). The "weather web sample references only Asp" check is now in W1's "done when".
- Review nit left as is: the `Assert` line in `No_framework_package_needs_the_aspnetcore_shared_framework` runs to
  about 140 columns (the style check covers only doc and guide lines).
- Closed overnight: `nightctl gate -Linux` green, 0 warnings (Architecture 21, Asp 1, Cmd 244, Console 151, Cqrs
  Abstractions 25, and the samples' tests). No open manual checks.
