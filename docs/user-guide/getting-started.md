# Getting started

The goal of this page is a small console app with one query, one command and a text formatter that prints the
results.

## 1. Create the project

```powershell
dotnet new console -n OrdersConsole
cd OrdersConsole
dotnet add reference ..\Commandeer.Console\Commandeer.Console.csproj
dotnet add reference ..\Commandeer.Cmd\Commandeer.Cmd.csproj
```

`Commandeer.Console` brings `Commandeer.Cqrs.Abstractions` and `Commandeer.Cqrs` with it.

## 2. Declare a query and its handler

```csharp
using Commandeer.Cqrs.Abstractions;

// typed as: ListOrders(C42)
public record ListOrdersQuery(string CustomerId) : IQuery<IReadOnlyList<string>>;

public class ListOrdersQueryHandler(IOrderStore store) : IQueryHandler<ListOrdersQuery, IReadOnlyList<string>>
{
    public Task<Result<IReadOnlyList<string>>> HandleAsync(ListOrdersQuery query, CancellationToken ct = default)
    {
        var orders = store.ForCustomer(query.CustomerId);
        return Task.FromResult<Result<IReadOnlyList<string>>>(
            orders.Count > 0 ? Result.Success(orders) : Error.NotFound($"Customer {query.CustomerId} has no orders."));
    }
}
```

The command name is the type name without its `Query` or `Command` suffix: `ListOrders`. The arguments
are the constructor's parameters, in order.

## 3. Declare a command

```csharp
// typed as: CancelOrder(7)
public record CancelOrderCommand(int OrderId) : ICommand;

public class CancelOrderCommandHandler(IOrderStore store) : ICommandHandler<CancelOrderCommand>
{
    public Task<Result<Unit>> HandleAsync(CancelOrderCommand command, CancellationToken ct = default) =>
        Task.FromResult<Result<Unit>>(store.Cancel(command.OrderId) ? Unit.Value : Error.NotFound("No such order."));
}
```

## 4. Write the text formatter

Commandeer gives you each result as a C# object; a formatter turns it into the text the user sees. See
[Output and the prompt](output-and-prompt.md) for details.

```csharp
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

sealed class OrdersTextFormatter : IOutputFormatter
{
    public string Format(SessionOutcome outcome) => outcome.Kind switch
    {
        _ when outcome.Result.IsFailure => outcome.Result.Error.ToString(),     // "[NotFound] No such order."
        OutcomeKind.Exit => "Bye",
        OutcomeKind.Help => string.Join(Environment.NewLine,
            ((IReadOnlyList<CommandInfo>)outcome.Result.Value).Select(c => c.Usage)),
        _ => outcome.Result.Value switch
        {
            IReadOnlyList<string> orders => string.Join(Environment.NewLine, orders),
            Unit => "OK",
            var other => other.ToString() ?? "",
        },
    };
}
```

## 5. Build and run the app

```csharp
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cmd;
using Commandeer.Console;

var app = CommandeerApp.CreateBuilder(args);

app.Services.AddSingleton<IOrderStore, InMemoryOrderStore>();
app.Aliases["ListOrders"] = "lo";                              // optional: lo(C42) works too
app.AddTextOutput(Console.Out, new OrdersTextFormatter());     // what the user sees
app.Console.Prompt = "> ";

return await app.RunOrProcessAsync();                          // the prompt, or -p lines; returns the exit code
```

`RunOrProcessAsync()` (project `Commandeer.Cmd`) runs the prompt, or with `-p "line"` the given lines and
exits with a code ([Runs and scripts](runs-and-scripts.md)). An app that only ever has the prompt can call
`await app.RunAsync();` from `Commandeer.Console` instead. Both scan the app's entry assembly for requests,
handlers and validators (pass assemblies to scan others) and check that every command has exactly one handler.
Then `RunAsync`, and `RunOrProcessAsync` without `-p`, run the prompt loop, which ends when the user types
`Exit()` or input ends; a `-p` run runs its lines without a prompt and exits.

```
> ListOrders(C42)
#1001
#1002
> lo(c42)
#1001
#1002
> CancelOrder(x)
[Parse] 'x' is not a valid whole number for 'orderId'. Usage: CancelOrder(orderId)
> Help()
CancelOrder(orderId)
ListOrders(customerId)
Help()
Exit()
> Exit()
Bye
```

## Startup arguments, settings and startup work

```csharp
var file = app.RequiredArgument("orders");        // from: OrdersConsole --orders orders.json; throws when missing

app.Configuration.AddJsonFile("config.json");     // the app's own settings (package Microsoft.Extensions.Configuration.Json);
                                                   // Commandeer reads only Logging:LogLevel from them

app.OnStart(async services =>                      // runs before the first prompt, in the order added
    await services.GetRequiredService<IOrderStore>().LoadAsync(file));
```

### Logging

`app.Logging` is an `ILoggingBuilder` over `app.Services`. Commandeer's own entries go through it: one line per
request ("BookRoom ended with NotFound in 3 ms."), handler faults, failing event handlers and the attach audit. It
has no provider by default, so nothing is written until the app adds one:

```csharp
// package Microsoft.Extensions.Logging.Console; stderr for every level keeps a -p run's stdout the outcomes only
app.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
app.Logging.AddFilter("Commandeer.Cqrs.LoggingBehavior", LogLevel.Information);   // levels in code, if wanted
```

Levels can also come from `app.Configuration`, under `Logging:LogLevel`, read when the app is built:

```json
{ "Logging": { "LogLevel": { "Default": "Warning", "Commandeer.Cqrs.LoggingBehavior": "Information" } } }
```

`Default` is for every category, any other key for the categories it starts, and the longer key wins. Level names
ignore case and the spaces around them. Levels are names only: a number such as "2", which a generic host accepts,
stops the app at startup, so change numbers to names in a config.json copied from such an app. A filter added in code
wins over configuration at the same category. Provider sections such as `Logging:Console` are not read: set provider
options in code. `app.Services.AddLogging(...)` configures the same logging as `app.Logging`.

## A tool with App alone

A small tool that needs startup arguments, services, logging and startup work, but no text commands, can use
`Commandeer.App` without Console. `CommandeerApp` is the same builder with commands on top, so everything above
works the same way there.

```csharp
using Commandeer.App;
using Microsoft.Extensions.DependencyInjection;

var app = AppBuilder.Create(args);
var file = app.RequiredArgument("orders");          // from: OrdersTool --orders orders.json; throws when missing
var nights = ValueBinder.TryBind(app.RequiredArgument("nights"), typeof(int), out var value)
    ? (int)value!
    : throw new ArgumentException($"--nights is not a valid {ValueBinder.TypeName(typeof(int))}.");

app.Services.AddSingleton<IOrderStore, OrderStore>();
app.OnStart(async services => await services.GetRequiredService<IOrderStore>().LoadAsync(file));

await using var services = await app.BuildAsync();  // builds the services, then runs the OnStart work once
```

`ValueBinder` turns text into the types a command's parameters take: a string, an enum (by member name, ignoring
case) or a type with its own `IParsable<T>`, such as `int`, `decimal`, `DateOnly` or `DateRange`, nullable too, read
with the invariant culture. `TryBind` returns false for text that does not convert and throws for a type it cannot
bind (check with `CanBind`). `BuildAsync` builds once; when an `OnStart` action throws, the services are disposed
and the exception comes out unchanged. A bad `Logging:LogLevel` value fails it before any `OnStart` work, as below.
A console app starts with `RunAsync` (or `BuildSessionAsync`, or `RunOrProcessAsync`), never with `BuildAsync`: that
would build its services without the commands and use up the builder's one build.

## What fails at startup

`RunAsync` (and `BuildSessionAsync`, and a `-p` run through `RunOrProcessAsync`) throws an
`InvalidOperationException` before any `OnStart` work runs when:

- two commands share a name, or a name and an alias clash (names compare ignoring case)
- an alias in `app.Aliases` names a command that doesn't exist
- a request has more than one public constructor, or a constructor parameter can't be bound from text
- a command has no handler (the message names the interface to implement) or has two handlers
- a value under `Logging:LogLevel` in `app.Configuration` is not a log level name (`Trace` to `Critical`, or `None`);
  a number such as "2" is refused too, on purpose, and the message quotes the value without the spaces around it

Catch the exception in `Main`, print it and return a non-zero exit code, as the sample app's
`ConsoleBookingAppEntry` does.

Next: [Requests, handlers and validators](requests-and-handlers.md).
