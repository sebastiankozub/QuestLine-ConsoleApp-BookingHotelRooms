# QuickConsole

QuickConsole is a small framework for interactive (REPL-style) .NET console apps. You write a request record and a
handler class; QuickConsole turns the record into a console command, binds a line like
`Search(H1, 30, SGL)` to it, dispatches it through `Microsoft.Extensions.DependencyInjection` and
prints the result.

`ConsoleBookingApp` is the reference consumer. Its booking logic is only sample content.

---

## 1. Approach

```
 Console.ReadLine()
        │
        ▼
 ConsoleAppInterface      REPL loop: prompt, read, print result
        │
        ▼
 CommandLineProcessor     built-ins (Help/Exit/blank line), then the command registry
        │   ILineCommandParser  "Name(a, b, c)"  →  ("Name", ["a","b","c"])
        │   CommandRegistry     name or alias    →  request type
        │   ArgumentBinder      ["a","b","c"]    →  the request record
        ▼
 IDispatcher (QuickConsole.Cqrs)   new DI scope per request
        │   IValidator<TRequest>                 rules, optional
        │   IRequestHandler<TRequest, TResponse> your logic  → Result<TResponse>
        ▼
 IResultFormatter<TRequest, TResponse>           console text, optional
```

Key design ideas:

* **Command/query split in the types.** A request is an `ICommand`, `ICommand<T>` or `IQuery<T>`, and
  its handler is an `ICommandHandler` or `IQueryHandler`.
* **Handlers contain only logic.** Parsing is done by the binder, rules by `IValidator<T>`, output by
  `IResultFormatter<,>`. Each can be tested on its own.
* **Commands come from types.** The registry is built at startup from the request types in the
  assemblies you pass to `AddQuickHandlers`. Duplicate names, clashing aliases and parameters that
  cannot be bound fail at startup.
* **Failures are values.** Expected failures are a failed `Result` carrying an `Error(Code, Message)`.
  The dispatcher turns unexpected exceptions into an `Unexpected` error, so a failing command never
  crashes the REPL.
* **Configuration through the options pattern.** The prompt and aliases come from the `UserInterface`
  section.

---

## 2. How to use it

### 2.1 Reference the library

```xml
<ProjectReference Include="..\QuickConsole\QuickConsole.csproj" />
```

A service or domain project only needs `QuickConsole.Abstractions`: the request and handler contracts,
`Result`, `Error`, `Unit` and `DateRange`, with no console dependencies.

### 2.2 Configuration (`config.json`)

```json
{
  "UserInterface": {
    "CommandPrompt": ">>",
    "CommandsAliases": {
      "Help": "Help",
      "Exit": "Exit",
      "ListOrders": "lo"
    }
  }
}
```

`CommandPrompt` is required. `Help` and `Exit` rename the built-in commands and are optional. Every
other entry is `"command name": "alias"`; an alias for an unknown command stops the app at startup.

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
    .AddQuickHandlers(typeof(Program).Assembly);            // requests, handlers, validators, formatters

var provider = services.BuildServiceProvider();
await provider.RunQuickConsole();                           // blocks in the REPL loop
```

### 2.4 Write a query

```csharp
// ListOrders(customerId): the name is the type name without "Query"
public record ListOrdersQuery(string CustomerId) : IQuery<IReadOnlyList<Order>>;

public class ListOrdersQueryHandler(IOrderService orders)
    : IQueryHandler<ListOrdersQuery, IReadOnlyList<Order>>
{
    public Task<Result<IReadOnlyList<Order>>> HandleAsync(ListOrdersQuery query, CancellationToken ct = default)
        => orders.GetByCustomerAsync(query.CustomerId, ct);   // the service returns a Result
}
```

By default each item of a collection is printed on its own line with `ToString()`. For another layout,
add a formatter:

```csharp
public class ListOrdersFormatter : IResultFormatter<ListOrdersQuery, IReadOnlyList<Order>>
{
    public string Format(ListOrdersQuery query, IReadOnlyList<Order> orders)
        => string.Join(Environment.NewLine, orders.Select(o => $"{o.Id}  {o.Total:C}"));
}
```

### 2.5 Write a command

```csharp
[ConsoleCommand(Aliases = ["cancel"])]
public record CancelOrderCommand(int OrderId) : ICommand;      // nothing to return: prints OK

public class CancelOrderValidator : IValidator<CancelOrderCommand>
{
    public Result Validate(CancelOrderCommand command)
        => command.OrderId > 0 ? Result.Success() : Error.Validation("orderId must be positive.");
}

public class CancelOrderCommandHandler(IOrderService orders) : ICommandHandler<CancelOrderCommand>
{
    public async Task<Result<Unit>> HandleAsync(CancelOrderCommand command, CancellationToken ct = default)
        => await orders.TryCancelAsync(command.OrderId, ct)
            ? Unit.Value
            : Error.NotFound("No such order");
}
```

No registration is needed: the classes are picked up on the next start.

To print your own text instead of `OK` when a command succeeds, register it where the app is set up:

```csharp
services.AddQuickHandlers(typeof(Program).Assembly)
        .AddSuccessMessage<CancelOrderCommand>("Cancelled");
```

A failed command never shows the message. When the text depends on the input, write an
`IResultFormatter<CancelOrderCommand, Unit>` instead.

Command parameters can be `string`, enums, any `IParsable<T>` type (`int`, `decimal`, `DateOnly`,
`Guid`, `DateRange`, your own), their nullable forms, and may have default values.
`[ConsoleCommand]` can set the name, aliases and usage text.

### 2.6 Using it at the prompt

| Input                      | Effect                                                  |
|----------------------------|---------------------------------------------------------|
| `ListOrders(C42)`          | runs the query; parameters are split on `,` and trimmed |
| `CancelOrder( 7 )`         | spaces around the name and parameters are allowed       |
| `Ping()`                   | parentheses are required even when there are no parameters |
| `Help()`                   | lists all commands                                      |
| `Exit()` or an empty line  | calls the exit callback                                 |

### 2.7 Testing

Handlers, validators and formatters are plain classes: create them with fakes and call
`HandleAsync(new CancelOrderCommand(7))`. Assert on the returned `Result`; no console is involved.

---

## 3. Current status (December 2026)

Builds on .NET 8 and all tests pass. The REPL works end to end for the sample app.

| Area | State |
|------|-------|
| Line parser `Name(a, b)` | ✅ works, unit-tested |
| Typed requests, handlers, dispatcher, validators (`QuickConsole.Cqrs`) | ✅ all sample commands use them |
| Command registry, argument binder, aliases | ✅ works; positional arguments only |
| Output formatting | ⚠️ custom formatters work; no default table layout for records |
| Run arguments (`--switch value`) | ❌ `RunCommandArgsParser.Parse()` parses hard-coded sample data; the other methods throw `NotImplementedException`; `QuickEntryPoint.Run()` is never called |
| `AddQuickOptions(string)` / `AddQuickOptions(QuickConsoleConfiguration)` | ❌ empty stubs |
| Pipeline behaviours, logging, cancellation, I/O abstraction | ❌ not started |

### Fixed (December 2026)

These are covered by `UserInterfaceTest/CommandLineProcessorTests.cs`:

* An unknown command now returns *"Command [...] not found"* instead of a `KeyNotFoundException`.
* A malformed line now returns *"Invalid command format"*.
* When a handler throws, the result is a failure that carries the original exception message, instead
  of "not found".
* `Help()` lists every command.
* The old handler models (`IOldCommandHandler`, then `QueryHandler<T>` / `CommandHandler<T>` with
  `string[]` and dictionary parameters) are replaced by typed requests. The name map that resolved
  every handler from the root provider went with them.
* Errors are returned as `Result` values with a code and a real message (for example
  `[Parse] ... Usage: Availability(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd, roomType)`) instead of
  exception type names.

### Known issues

* **`AddQuickRunCommandArgs` is registered twice** in the sample app: once inside `AddQuickConsole` with
  `Environment.GetCommandLineArgs()`, and once explicitly with `args`. The last registration wins.

### Booking-app code left inside the library

These pieces stop QuickConsole from being generic:

* `RunCommand/ConsoleBookingAppArgsParser.cs` (`--hotels`/`--bookings`)
* the `"CONSOLE BOOKING APP"` banner in `ConsoleAppInterface`
* `InternalsVisibleTo ConsoleBookingAppTest`

---

## 4. What comes next

See [the implementation plan](../docs/quickconsole-implementation-plan.md). In short: named and quoted
arguments, table formatting and `Help(Name)`; pipeline behaviours; Generic Host, `IConsoleIO` and
moving the booking code out of the library; unit of work and events; a testing package and packaging.
