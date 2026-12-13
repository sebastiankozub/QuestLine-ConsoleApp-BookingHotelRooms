# QuickConsole user guide

This folder is for **people and agents building an app on QuickConsole**. It covers how to use the
framework as it is today. Design notes, the plan and slice records live one level up in [docs](..);
you don't need them to write an app.

QuickConsole turns text commands such as `ListOrders(C42, 30)` into typed CQRS requests, runs them through
their handlers and gives the results back to your app. You write a request record, a handler and,
optionally, a validator. QuickConsole does the parsing, argument binding, dispatching and the prompt loop.

## Pages

| Page | Read it when you want to |
|---|---|
| [Getting started](getting-started.md) | build a first console app in five minutes |
| [Requests, handlers and validators](requests-and-handlers.md) | add commands and queries, name them, bind their arguments |
| [Results and errors](results-and-errors.md) | return failures, compose results, know which error codes reach the user |
| [The shell and the prompt](shell-and-prompt.md) | decide what the user sees and what they can type |
| [Using the dispatcher without a console](dispatcher-only.md) | send requests from another host, such as a service or a test |
| [Testing](testing.md) | test handlers, validators and the whole app |

## The packages

There are no NuGet packages yet: reference the projects.

| Project | Namespace(s) | What you use from it |
|---|---|---|
| `QuickConsole.Abstractions` | `QuickConsole.Abstractions` | `IQuery<T>`, `ICommand`, `ICommand<T>`, handler interfaces, `IValidator<T>`, `IDispatcher`, `Result`, `Result<T>`, `Error`, `Unit`, `DateRange` |
| `QuickConsole.Cqrs` | `QuickConsole.Cqrs` | `services.AddQuickCqrs(assemblies)`: registers the dispatcher, handlers and validators |
| `QuickConsole` | `QuickConsole`, `QuickConsole.Commands` | `QuickConsoleApp`, `IConsoleShell`, `CommandInfo`, `ConsoleCommands`, `ICommandSession`, `[ConsoleCommand]` |

A library that only declares requests and handlers needs `QuickConsole.Abstractions` alone.

## How a line flows

```
 "Search(H1, 30, SGL)"
        │  QuickConsoleApp's prompt loop reads the line
        ▼
 ConsoleCommands        name lookup (ignoring case, aliases too) → arguments bound to the constructor
        │               → new SearchQuery("H1", 30, "SGL")
        ▼
 IDispatcher            new DI scope → every IValidator<SearchQuery> → the one handler
        │               → Result<SearchResponse>
        ▼
 your IConsoleShell     ShowResult / ShowError / ShowHelp / ShowExit
```

QuickConsole never writes to the console itself. Everything the user sees comes from your shell.

## Version

This guide covers the framework as of December 2026 (.NET 8). Planned changes are described in the
[implementation plan](../quickconsole-implementation-plan.md), not here:
- output formatters (JSON by default) replacing `IConsoleShell`
- driving a running app with `-r` and `-p`
- ASP.NET hosting

When those land, this guide changes with them.

A complete sample app lives in [samples/BookingApp](../../samples/BookingApp). It is a sample, not part
of the framework.
