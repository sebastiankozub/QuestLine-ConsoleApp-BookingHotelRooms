# F1 Handler check at startup

Status: done
Plan row: | F1 Handler check at startup | `RunAsync` fails when a command type (other than `Help`/`Exit`) has no handler, like duplicate names do today. | S | – | test: a request without a handler stops `RunAsync` with a clear message. |

## Goal

An app developer who forgets a handler (or gets its generic arguments wrong) finds out when the app
starts, with a message naming the command and the handler to write, instead of when a user types it.

## Out of scope

- Checking that a handler can be **constructed** (its own dependencies are registered). That is DI's
  `ValidateOnBuild`; not planned in any slice yet.
- Requests sent only from code (`IDispatcher` used outside the app): the dispatcher keeps its runtime
  "No handler is registered" failure. A cqrs-level check at registration would belong to the cqrs track,
  not here.
- Handlers written as lambdas: A8 (inline handlers) will register ordinary handlers, which this check
  will then see.
- Case-insensitive names in the message or lookups: F3.

## Segment and rules

Segment: **app** (`QuickConsoleApp.RunAsync`), reading the command list from **params**
(`ConsoleCommands`) and the registrations made by **cqrs** (`AddQuickCqrs`) from the service collection.

- params and cqrs never reference each other; the check lives in app, the only place they meet.
- Bad declarations fail at startup, not when typed: the check runs before the service provider is built,
  so `OnStart` work and the shell never run.
- The framework never writes to the console itself: the failure is an exception from `RunAsync`, the
  app decides how to show it.
- Framework tests do not reference `samples/`.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | every public request in the scanned assembly has a scanned handler | `RunAsync` | runs as today; `Help` and `Exit` need no handler | `QuickConsoleAppTests.TypedRequests_AreHandedToTheShell_UntilExit` (existing, kept green) | [x] |
| 2 | public `OrphanCommand : ICommand` with no handler | `RunAsync` | throws `InvalidOperationException`: `Command 'Orphan' has no handler: add a class implementing ICommandHandler<OrphanCommand>.` | `QuickConsoleAppTests.RequestWithoutHandler_StopsRunAsync` | [x] |
| 3 | as 2, with `OnStart` work | `RunAsync` | the startup work does not run, the shell gets no calls | `QuickConsoleAppTests.RequestWithoutHandler_FailsBeforeStartupWork` | [x] |
| 4 | the handler name in the message follows the request kind | `RunAsync` with a handlerless `ICommand<T>` / `IQuery<T>` | `ICommandHandler<X, T>` / `IQueryHandler<X, T>` | `QuickConsoleAppTests.MissingHandler_MessageNamesTheHandlerToWrite` (test cases) | [x] |
| 5 | two requests without handlers | `RunAsync` | one exception naming both, ordered by command name, one per line | `QuickConsoleAppTests.RequestsWithoutHandlers_AreAllNamed` | [x] |
| 6 | no handler class, but the app registered one itself in `app.Services` (factory registration) | `RunAsync` | starts normally | `QuickConsoleAppTests.HandlerRegisteredByTheApp_Counts` | [x] |
| 7 | the booking sample | run it | starts and answers as today | by hand: smoke script | [x] |
| 8 | the booking sample with `ICommandHandler<SaveCommand>` removed from `SaveCommandHandler` | run it | stops at startup with the message for `Save`; revert afterwards | by hand | [x] |

## Approach

1. `UserInterfaceTest/ConsoleCommandsTests.cs`: make `EchoQuery`, `DoneCommand`, `PickyCommand` private
   (they are only passed to `ConsoleCommands` directly), so the app tests' assembly scan does not see
   them as handlerless commands. Verified: no other file uses them.
2. `UserInterfaceTest/QuickConsoleAppTests.cs`: give `NoteCommand` a handler class; add the handlerless
   request types for examples 2–5. Since every test scans this assembly, the `Run` helper registers a
   factory handler for them by default and the failure tests opt out (this also covers example 6).
3. `QuickConsole/Commands/CommandRegistry.cs`: `CommandDescriptor` keeps the request type (and its
   response type).
4. `QuickConsole/ConsoleCommands.cs`: expose the commands' request types internally to the app.
5. `QuickConsole/QuickConsoleApp.cs`: after `AddQuickCqrs`, before `BuildServiceProvider`, look for an
   `IRequestHandler<TRequest, TResponse>` registration in `Services` for each command except
   `HelpCommand`/`ExitCommand`; throw with all missing ones.

Deletes: nothing. The dispatcher's runtime "No handler is registered" stays for use without the app.

## Docs

- `QuickConsole/README.md`, "Commands come from types": add "requests without a handler" to what fails at
  startup.
- Design doc: 5.1 already says it; in the status table (section 8) move "handler check at startup" from
  Open to Done for app.
- CQRS doc: no change.

## Manual check

Smoke script (plan section 8), output unchanged:

```
Help()
Search(H1, 30, SGL)
Availability(H1, 20270115, SGL)
Availa(H1, 20240901-20240903, DBL)
Availability(H1, 2027, SGL)
Search(ZZ, 5, SGL)
NoSuchCommand()
Exit()
```

Then example 8 by hand.

## Notes

- Examples 4 and 5 passed when first written: the green step for example 2 already built the whole
  message. Checked by breaking the code: removing the check fails examples 2–5; ignoring factory
  registrations fails example 6.

- `docs/lessons.md` does not exist yet.
- The plan's section 1 calls the smoke script "section 7"; it is section 8.
- Example 8 checked by hand by the user.
- Review (low): generic response types printed as ``List`1``; fixed, with a `Dictionary<String, Int32[]>`
  test case.
