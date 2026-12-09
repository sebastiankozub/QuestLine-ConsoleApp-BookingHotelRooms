# QuickConsole

QuickConsole is a small framework for interactive (REPL-style) .NET console apps. You write handler
classes; QuickConsole discovers them, wires them into `Microsoft.Extensions.DependencyInjection`,
reads lines like `Search(H1, 30, SGL)` from the console, dispatches them to the matching handler and
prints the result.

`ConsoleBookingApp` is the reference consumer. Its booking logic is only sample content.

---

## 1. Approach

```
 Console.ReadLine()
        │
        ▼
 ConsoleAppInterface      REPL loop: prompt, read, print result, catch-all for exceptions
        │
        ▼
 CommandLineProcessor     resolves built-ins (Help/Exit/blank line), aliases, then a handler
        │   ILineCommandParser  "Name(a, b, c)"  →  ("Name", ["a","b","c"])
        ▼
 IHandler (keyed DI service, new scope per command)
   ├─ CommandHandler<T>   → CommandHandlerResult { string ResultData }
   └─ QueryHandler<T>     → QueryHandlerResult   { string[] ResultData }
        │
        ▼  template method inside the base class
   BuildParametersForHandleInternal(string[])   parse/validate raw args
   HandleInternalAsync(parameters)  → T         call your services
   BuildResultFrom(T)               → result    format output
   (any exception → ExceptionHandlerResult)
```

Key design ideas:

* **Command/query split at the handler level.** `CommandHandler<T>` is for state-changing actions that
  return a single value; `QueryHandler<T>` is for reads that return lines of output. Both use the same
  three-step template method, so parsing, execution and formatting are separate and each can be tested
  on its own.
* **Convention-based registration.** `AddQuickHandlers()` scans the loaded assemblies for non-abstract
  classes that implement `IHandler` and registers each one as a *keyed transient* (key = class name).
  A lookup table maps each handler's `DefaultHandlerName` (the command the user types) to that key.
  To add a command, you add a class.
* **Per-command DI scope.** Every command runs in its own `IServiceScope`, so scoped services
  (DbContext-like objects, unit of work) behave the way they would in ASP.NET.
* **Exceptions become results.** The handler base classes catch exceptions and return an
  `ExceptionHandlerResult`, so a failing command doesn't crash the REPL.
* **Configuration through the options pattern.** The prompt and the built-in command aliases come from
  the `UserInterface` section and are validated with DataAnnotations.

---

## 2. How to use it

### 2.1 Reference the library

```xml
<ProjectReference Include="..\QuickConsole\QuickConsole.csproj" />
```

### 2.2 Configuration (`config.json`)

```json
{
  "UserInterface": {
    "CommandPrompt": ">>",
    "CommandsAliases": {
      "Help": "Help",
      "Exit": "Exit"
    }
  }
}
```

`CommandPrompt` is required. The alias values are optional; built-in command names fall back to `Help`
and `Exit`.

### 2.3 Bootstrap (`Program.cs`)

```csharp
var configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("config.json", optional: false)
    .Build();

var services = new ServiceCollection();

// your own services, which handlers receive through constructor injection
services.AddTransient<IOrderService, OrderService>();

services
    .AddQuickConsole(code => Environment.Exit(code), args)  // core + exit callback
    .AddQuickOptions(configuration)                         // binds "UserInterface"
    .AddQuickHandlers();                                    // discovers IHandler classes

var provider = services.BuildServiceProvider();
await provider.RunQuickConsole();                           // blocks in the REPL loop
```

### 2.4 Write a query

```csharp
public class ListOrdersQuery(IOrderService orders)
    : QueryHandler<IReadOnlyList<Order>>("ListOrders")        // name the user types
{
    protected override Task<Dictionary<string, IEnumerable<object>>> BuildParametersForHandleInternal(string[] p)
    {
        if (p.Length != 1 || string.IsNullOrWhiteSpace(p[0]))
            throw new ArgumentException("Usage: ListOrders(customerId)");

        return Task.FromResult(new Dictionary<string, IEnumerable<object>>
        {
            ["customerId"] = [p[0]]
        });
    }

    protected override async Task<IReadOnlyList<Order>> HandleInternalAsync(Dictionary<string, IEnumerable<object>> p)
        => await orders.GetByCustomerAsync((string)p["customerId"].First());

    public override IHandlerResult BuildResultFrom(IReadOnlyList<Order> result)
        => new QueryHandlerResult { ResultData = result.Select(o => $"{o.Id}  {o.Total:C}").ToArray() };
}
```

### 2.5 Write a command

```csharp
public class CancelOrderCommand(IOrderService orders)
    : CommandHandler<bool>("CancelOrder")                   // T must be a struct (current limitation)
{
    protected override Task<Dictionary<string, IEnumerable<object>>> BuildParametersForHandleInternal(string[] p)
        => Task.FromResult(new Dictionary<string, IEnumerable<object>> { ["id"] = [int.Parse(p[0])] });

    protected override Task<bool> HandleInternalAsync(Dictionary<string, IEnumerable<object>> p)
        => orders.CancelAsync((int)p["id"].First());

    public override CommandHandlerResult BuildResultFrom(bool ok)
        => new() { Success = ok, ResultData = ok ? "Cancelled" : "Not found" };
}
```

That's all. No registration is needed: the class is picked up on the next start.

### 2.6 Using it at the prompt

| Input                      | Effect                                                  |
|----------------------------|---------------------------------------------------------|
| `ListOrders(C42)`          | runs the handler; parameters are split on `,` and trimmed |
| `CancelOrder( 7 )`         | spaces around the name and parameters are allowed       |
| `Ping()`                   | parentheses are required even when there are no parameters |
| `Help()`                   | lists all commands                                      |
| `Exit()` or an empty line  | calls the exit callback                                 |

### 2.7 Testing handlers

Handlers are plain classes with constructor dependencies, so you can instantiate them with mocks and
call `HandleAsync(new[] { "C42" })`. Assert on the returned `IHandlerResult`; no console is involved.
`LineCommandParser` is covered by `UserInterfaceTest`.

---

## 3. Current status (December 2026)

Builds on .NET 8 and all 53 tests pass. The REPL works end to end for the sample app.

| Area | State |
|------|-------|
| Line parser `Name(a, b)` | ✅ works, unit-tested |
| New handler model (`IHandler`, `CommandHandler<T>`, `QueryHandler<T>`) | ✅ works: `TestCommand()` and `QueryAutoAdded()` run |
| Auto-discovery and keyed DI registration | ✅ works |
| Legacy handler model (`IOldCommandHandler`) | ⚠️ still used by the real booking commands (`Search`, `Availability`, `Save`) and runs side by side with the new model |
| Aliases | ⚠️ hard-coded for `Search`/`Availability` in `CommandLineProcessor.IsAlias`; `HandlerNameResolver`/`QuickHandlerAliasStore` are stubs |
| Run arguments (`--switch value`) | ❌ `RunCommandArgsParser.Parse()` parses hard-coded sample data; the other methods throw `NotImplementedException`; `QuickEntryPoint.Run()` is never called |
| Typed parameters (`Parameter`, `ParameterBuiler`) | ❌ stub |
| `AddQuickOptions(string)` / `AddQuickOptions(QuickConsoleConfiguration)` | ❌ empty stubs |
| Logging, cancellation, I/O abstraction | ❌ not started |

### Fixed (December 2026)

These are covered by `UserInterfaceTest/CommandLineProcessorTests.cs`:

* An unknown command now returns *"Command [...] not found"* instead of a `KeyNotFoundException`.
* A malformed line now returns *"Invalid command format"*.
* When a handler throws, the result is a failure that carries the original exception message, instead
  of "not found".
* A handler that returns a custom `IHandlerResult` type is no longer reported as "not found".
* `Help()` now lists the new-model handlers as well.

### Known issues

5. **Captive dependencies.** `CommandLineProcessor` is a singleton that receives transient dictionaries.
   Legacy handlers are therefore created once at startup and live for the whole app, and building the
   name map resolves every new handler from the root provider.
6. **Generic DI types are registered.** `Dictionary<string,string>` and
   `Dictionary<string,IOldCommandHandler>` are registered directly, so any other registration of the
   same type in the host app would collide with them.
7. **`AddQuickRunCommandArgs` is registered twice** in the sample app: once inside `AddQuickConsole` with
   `Environment.GetCommandLineArgs()`, and once explicitly with `args`. The last registration wins.

### Booking-app code left inside the library

These pieces stop QuickConsole from being generic:

* `RunCommand/ConsoleBookingAppArgsParser.cs` (`--hotels`/`--bookings`)
* `UserInterfaceCommandsOptions.Search` / `.Availability`, and the matching branches in `IsAlias`
* the `"CONSOLE BOOKING APP"` banner in `ConsoleAppInterface`
* `InternalsVisibleTo ConsoleBookingAppTest`
* `AvailabilityCommandHandlerResult` / `SearchCommandHandlerResult` in `OldCommandHandlerResult.cs`

---

## 4. What could be done better

Ordered roughly by value for the effort.

### Finish the core
1. ~~Fix the dispatcher bugs~~ (done; see "Fixed" above).
2. **Migrate `Search`/`Availability`/`Save` to `QueryHandler<T>`/`CommandHandler<T>`.** Then delete
   `OldCommandHandler` and the dual dispatch path. `SearchTestGenericCommandHandler` is a copy of
   `SearchCommandHandler` and can go.
3. **Move booking-specific code out of the library** (list above). Generate the banner text from
   options.
4. **Replace the reflection scan and string maps with a registry.** Build a
   `HandlerRegistry { name → Type, aliases, description }` once at startup from type metadata, for
   example a `[QuickCommand("Search", Aliases = ["s"], Description = "...")]` attribute instead of a
   constructor string. That removes the need to instantiate handlers to read their name, fixes the
   captive-dependency problem, gives `Help()` everything it needs, and replaces the hard-coded alias
   logic. Scan an explicit assembly (`AddQuickHandlers(typeof(Program).Assembly)`) instead of
   `AppDomain.GetAssemblies()`, which only sees assemblies that are already loaded.
5. **Aliases come from configuration** as a dictionary (`"Aliases": { "s": "Search" }`), merged into
   the registry.

### Make the CQRS part real
6. **Typed requests instead of `Dictionary<string, IEnumerable<object>>`.** For example:
   ```csharp
   public record SearchQuery(string HotelId, int Days, string RoomType) : IQuery<IReadOnlyList<RoomAvailability>>;
   public class SearchQueryHandler : IQueryHandler<SearchQuery, IReadOnlyList<RoomAvailability>> { ... }
   ```
   A generic binder maps positional console arguments to record constructor parameters, using
   `TypeConverter` or `IParsable<T>` for int, DateOnly, enums and so on. Handlers then contain only
   logic, and the `Parameter`/`ParameterBuiler` stubs get a purpose.
7. **Separate formatting from handling.** Handlers return domain data (`T`), and an
   `IResultFormatter<T>` (or a default table/JSON formatter) turns it into lines. Then
   `ICommandHandlerResult` (string) and `IQueryHandlerResult` (string[]) don't both need to exist, and
   the same handler can be reused from tests, a batch mode or an API.
8. **Pipeline behaviours** (MediatR-style decorators) for validation (FluentValidation or
   DataAnnotations on the request record), logging, timing and exception mapping. This replaces the
   per-handler `try/catch` and the `*Validator` static classes.
9. **Relax `where T : struct`** on `CommandHandler<T>`. Commands commonly return an id, a DTO or
   nothing (a `Unit` type).

### Host and I/O
10. **Build on `Microsoft.Extensions.Hosting`.** Use `Host.CreateApplicationBuilder(args)` with
    `builder.Services.AddQuickConsole()`, and run the REPL as a `BackgroundService`. That gives you
    configuration layering, `ILogger`, real `ValidateOnStart`, async initialisation (replacing the
    manual `await dataContext.Initialization`) and graceful shutdown through
    `IHostApplicationLifetime` instead of `Environment.Exit`.
11. **Abstract the console** (`IConsoleIO { ReadLineAsync; Write; WriteLine }`) so that you can
    unit-test the REPL loop, script it from a file, or swap in Spectre.Console for tables and colours.
12. **Pass a `CancellationToken`** through `HandleAsync`, and map Ctrl+C to cancelling the running
    command rather than killing the app.
13. **Run arguments:** use `System.CommandLine` or bind `--key value` straight into `IConfiguration`
    with `AddCommandLine(args)`, instead of maintaining a custom parser.
14. **Parser:** support quoted parameters (`Add("Doe, John", 2)`), because commas inside values
    currently split them.

### Packaging
15. Publish `QuickConsole` as a NuGet package, add a minimal `samples/HelloQuickConsole`, and move the
    tests that need internal access into a `QuickConsole.Tests` project, so the library has no
    `InternalsVisibleTo` pointing at the app.
16. Treat nullable warnings as errors. The 4 current warnings point at the stub code.
