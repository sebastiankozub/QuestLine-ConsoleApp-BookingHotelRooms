# QuickConsole

A .NET 8 framework giving text and attach access to CQRS handlers. The framework is `Quick.Cqrs.Abstractions`,
`Quick.Cqrs` and `Quick.Console`; the product name stays QuickConsole. `samples/BookingApp` is a sample only.

```powershell
dotnet build
dotnet test
```

## Positioning

* **The value is in the layers above the CQRS core:** structured console tools (`Quick.App`,
  `Quick.Console`), automation and CI with `-p` (`Quick.Cmd`), and inspecting live apps with `-r` and
  `--watch` (`Quick.Cmd`, `Quick.Asp`). Each layer is usable on its own.
* **The layers reuse shared components** instead of duplicating them: text into handlers (one parser, one
  binder, one session) and outputs (typed outcomes to every attached sink).
* **The CQRS core only makes things easier.** It is not another mediator, stays small and standard
  (separate command and query dispatch, behaviours, events, nothing more) and has no licence risk. Don't
  grow it; put new value in a layer above (design "Positioning", D1, D18).
* Projects, assemblies and root namespaces carry the package names (`Quick.*`, plan N1). Inside
  `Quick.Console.*` write `System.Console`: the namespace hides the class. `Quick.Architecture.Tests` checks
  that each assembly references only those below it (design 2.2); a new package adds its row there.

## Documentation: read on demand

These files are not loaded automatically. Open only the page the task needs.

| When the task is about | Read |
|---|---|
| how an app uses the framework (requests, handlers, shell, errors, testing) | `docs/user-guide/README.md`, then the one page it points to |
| the framework's overview and current status | `Quick.Console/README.md` |
| why the framework is built this way, or where it is going | `docs/quickconsole-framework-design.md` |
| positioning and where new features belong | `docs/quickconsole-framework-design.md`, section "Positioning" |
| the MVP target code of the three demo apps (booking console, weather desktop, weather web) | `docs/quickconsole-mvp-samples.md` |
| milestones and slices | `docs/quickconsole-implementation-plan.md`, `docs/slices/` |
| the cqrs segment's status | `docs/quickconsole-cqrs.md` |
| hosting in ASP.NET | `docs/quickconsole-aspnet.md` |
| lessons from earlier slices | `docs/lessons.md` |

## Conventions

* Use the narrowest access that works. Only types an app needs are public; everything else is
  `internal` (tests see internals through `InternalsVisibleTo`). Classes are `sealed` unless they are
  designed for inheritance.
* Every public and internal member gets `///` XML docs: a 2–3 sentence summary with `<see cref>` links
  to related types, plus params, returns and exceptions. The framework projects generate doc files, so
  a public member without docs is a build warning.
* When public behaviour changes, update `docs/user-guide` in the same change.
