# Commandeer user guide

This folder is for **people and agents building an app on Commandeer**. It covers how to use the
framework as it is today. Design notes, the plan and slice records live one level up in [docs](..);
you don't need them to write an app.

Commandeer gives **text access to your CQRS handlers**. It turns text commands such as
`ListOrders(C42, 30)` into typed CQRS requests, runs them through their handlers and gives the results back
to your app. You write a request record, a handler and, optionally, a validator. Commandeer does the
parsing, argument binding, dispatching and the prompt loop.

The CQRS core underneath is small and standard, and also works on its own with no text at all. The value
is in what sits on top of it. Today that's structured console apps and the same session hosted inside
your own app, such as a desktop form, and running the app's handlers from scripts and CI with `-p`
(this guide). A running app can open a local pipe so another window sends it lines (attach), with `-r` from
the terminal; every caller is identified, checked and audited. A worker or ASP.NET app gets the same `-p` and
attach in its own container.

## Pages

| Page | Read it when you want to |
|---|---|
| [Getting started](getting-started.md) | build a first console app in five minutes |
| [Requests, handlers and validators](requests-and-handlers.md) | add commands and queries, name them, bind their arguments |
| [Results and errors](results-and-errors.md) | return failures, compose results, know which error codes reach the user |
| [Output and the prompt](output-and-prompt.md) | decide what the user sees and what they can type |
| [Runs and scripts with `-p`](runs-and-scripts.md) | run lines and script files from the command line or CI, with exit codes |
| [Attaching from another window](attach.md) | let another process of your user send lines to the running app over a local pipe, and choose what it may reach and who may run it |
| [Security of attach](security.md) | review attach: threat model, trust boundary, defaults, the guarantees and their tests, a production checklist |
| [Hosting the session in your own app](embedding.md) | type lines into the session from a form, a service or a test, with outputs on your UI thread |
| [Generic-host and ASP.NET apps](hosting.md) | add `-p` and attach to a worker or ASP.NET app: `AddCommandeer(...).AddAttach()`, `MapAttach` on the host, `RunOrProcessAsync(args)` |
| [Using the CQRS core without a console](dispatcher-only.md) | send commands and queries from your own code, such as a service, a web endpoint or a test |
| [Testing](testing.md) | test handlers, validators and the whole app |

## The packages

There are no NuGet packages yet: reference the projects.

| Project | Namespace(s) | What you use from it |
|---|---|---|
| `Commandeer.Cqrs.Abstractions` | `Commandeer.Cqrs.Abstractions` | `IQuery<T>`, `ICommand`, `ICommand<T>`, handler interfaces, `IPipelineBehavior<TRequest, TResponse>`, `IEvent`, `IEventHandler<T>`, `IEventCollector`, `ICommandDispatcher`, `IQueryDispatcher`, `IDispatcher`, `Result`, `Result<T>`, `Error`, `Unit`, `DateRange` |
| `Commandeer.Cqrs` | `Commandeer.Cqrs`, `FluentValidation` | `services.AddCommandeerCqrs(assemblies)`: registers the dispatchers, handlers, event handlers and validators; `AbstractValidator<T>` (FluentValidation 12, comes with the package): a request's rules; `services.AddCommandeerBehavior<T>()` or `AddCommandeerBehavior(typeof(T<,>))`: wraps requests in your own behaviour; publishes a command's events after it succeeds |
| `Commandeer.App` | `Commandeer.App` | `AppBuilder.Create(args)`: `Services`, `Configuration`, `Logging`, `RequiredArgument`, `OnStart` and `await app.BuildAsync()` for a tool without text commands; `ValueBinder`: text to a typed value (`CanBind`, `TryBind`, `TypeName`) |
| `Commandeer.Console` | `Commandeer.Console`, `Commandeer.Console.Commands` | `CommandeerApp`, an `AppBuilder` with text commands on top (with `app.Logging` for log providers and levels), `services.AddCommandeer(assemblies)`, `ICommandSessionFactory`, `IOutputSink`, `IOutputFormatter`, `TextSink`, `EventSink`, `SessionOutcome`, `CommandInfo`, `ConsoleCommands`, `ICommandSession`, `RunMode`, `[ConsoleCommand]` |
| `Commandeer.Cmd` | `Commandeer.Cmd` | `app.RunOrProcessAsync(assemblies)`: `-p` runs and scripts with exit codes, otherwise the prompt; `app.EnableAttach()`, `AttachOptions`, `app.MapAttach<T>()`, `app.MapAttachQueries()`, `app.MapAttachAll()`, `AttachRequestBuilder.Require(...)`, `AttachChecks.SameUser`, `ICaller`: the attach pipe; `CommandeerAttach.TryRunClientAsync(args)`: the `-r` client; `CommandeerAttach.WithoutOwnArguments(args)` for another builder |
| `Commandeer.Asp` | `Commandeer.Asp` | `services.AddAttach()`, `host.MapAttach<T>()`, `host.MapAttachQueries()`, `host.MapAttachAll()`, `host.RunOrProcessAsync(args)`: `-p` and the attach pipe in a generic-host or ASP.NET app |

A library that only declares requests and handlers needs `Commandeer.Cqrs.Abstractions` alone.

## How a line flows

```
 "Search(H1, 30, SGL)"
        │  CommandeerApp's prompt loop reads the line
        ▼
 ConsoleCommands        name lookup (ignoring case, aliases too) → arguments bound to the constructor
        │               → new SearchQuery("H1", 30, "SGL")
        ▼
 IDispatcher            new DI scope → behaviours: exceptions (-400), logging (-300), validation (-200), events (-100) → the one handler
        │               → Result<SearchResponse>
        ▼
 SessionOutcome         line, kind, request, Result<object> with the handler's C# value
        │
        ▼
 your outputs           each attached IOutputSink, in order; AddTextOutput writes your formatter's text
```

Commandeer writes to the console itself only when you attached no output, or in a `-p` run with `--output json`:
then each outcome is one JSON line. Otherwise everything the user sees comes from the outputs you attached, and
the prompt you set.

## Version

This guide covers the framework as of December 2026 (.NET 8). Planned changes are described in the
[implementation plan](../commandeer-implementation-plan.md), not here:
- ASP.NET authorization policies and signed-in callers for attach
- watching a running app's events (`-r --watch`)

When those land, this guide changes with them. To see where it is going, the
[MVP samples](../commandeer-mvp-samples.md) show the three demo apps in their target code.

A complete sample app lives in [samples/BookingApp](../../samples/BookingApp). It is a sample, not part
of the framework.
