# Commandeer

A .NET 8 framework giving text and attach access to CQRS handlers. The framework is `Commandeer.Cqrs.Abstractions`,
`Commandeer.Cqrs`, `Commandeer.App` (startup: `AppBuilder`, `ValueBinder`), `Commandeer.Console` (it was called
QuickConsole until 2026-12-14), `Commandeer.Cmd` (the `-p` runner, the attach pipe and the `-r` client) and
`Commandeer.Asp` (generic-host and ASP.NET hosting:
`AddAttach()`, `MapAttach` on the host and `RunOrProcessAsync(args)`, R4). Everything under `samples/` is a sample only: `samples/BookingApp` today, and four more are planned (weather
desktop, weather web, Hello Commandeer, Hotel California; plan 3.5).

```powershell
dotnet build
dotnet test
```

The weather desktop sample targets `net8.0-windows`; the Linux CI builds and tests `Commandeer.Ci.slnf`, the
solution without it, and a Windows CI job builds and tests the full `Commandeer.sln`. A new project goes into
both `Commandeer.sln` and that filter (unless it is Windows-only). OS-specific tests use NUnit's
`[Platform("Win")]` / `[Platform("Linux")]` (design D33).

## Positioning

* **The value is in the layers above the CQRS core:** structured console tools (`Commandeer.App`,
  `Commandeer.Console`), automation and CI with `-p` (`Commandeer.Cmd`), and inspecting live apps with `-r` and
  `--watch` (`Commandeer.Cmd`, `Commandeer.Asp`). Each layer is usable on its own.
* **The layers reuse shared components** instead of duplicating them: text into handlers (one parser, one
  binder, one session) and outputs (typed outcomes to every attached sink).
* **The CQRS core only makes things easier.** It is not another mediator, stays small and standard
  (separate command and query dispatch, behaviours, events, nothing more) and has no licence risk. Don't
  grow it; put new value in a layer above (design "Positioning", D1, D18).
* Projects, assemblies and root namespaces carry the package names (`Commandeer.*`, plan N1). Inside
  `Commandeer.Console.*` write `System.Console`: the namespace hides the class. `Commandeer.Architecture.Tests` checks
  that each assembly references only those below it (design 2.2); a new package adds its row there.

## Documentation: read on demand

These files are not loaded automatically. Open only the page the task needs.

| When the task is about | Read |
|---|---|
| how an app uses the framework (requests, handlers, shell, errors, testing) | `docs/user-guide/README.md`, then the one page it points to |
| the framework's overview and current status | `Commandeer.Console/README.md` |
| why the framework is built this way, or where it is going | `docs/commandeer-framework-design.md` |
| positioning and where new features belong | `docs/commandeer-framework-design.md`, section "Positioning" |
| the MVP target code of the three demo apps (booking console, weather desktop, weather web) | `docs/commandeer-mvp-samples.md` |
| milestones and slices | `docs/commandeer-implementation-plan.md`, `docs/slices/` |
| the cqrs segment's status | `docs/commandeer-cqrs.md` |
| hosting in ASP.NET | `docs/commandeer-aspnet.md` |
| lessons from earlier slices | `docs/lessons.md` |
| running slices unattended (`/night`, `scripts/night/night.ps1`) | `.claude/autonomous.md` |

## Conventions

* Use the narrowest access that works. Only types an app needs are public; everything else is
  `internal` (tests see internals through `InternalsVisibleTo`). Classes are `sealed` unless they are
  designed for inheritance.
* Every public and internal member gets `///` XML docs: a 2–3 sentence summary with `<see cref>` links
  to related types, plus params, returns and exceptions. The framework projects generate doc files, so
  a public member without docs is a build warning.
* When public behaviour changes, update `docs/user-guide` in the same change.
