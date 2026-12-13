# QuickConsole

A .NET 8 framework giving text and attach access to CQRS handlers. It is not another mediator: its own
CQRS core stays small and standard (separate command and query dispatch, behaviours, events, nothing
more) and has no licence risk (design D1, D18). The framework is `QuickConsole.Abstractions`,
`QuickConsole.Cqrs` and `QuickConsole`. `samples/BookingApp` is a sample only. `Eratostenes` is unrelated.

```powershell
dotnet build
dotnet test
```

## Documentation: read on demand

These files are not loaded automatically. Open only the page the task needs.

| When the task is about | Read |
|---|---|
| how an app uses the framework (requests, handlers, shell, errors, testing) | `docs/user-guide/README.md`, then the one page it points to |
| the framework's overview and current status | `QuickConsole/README.md` |
| why the framework is built this way, or where it is going | `docs/quickconsole-framework-design.md` |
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
