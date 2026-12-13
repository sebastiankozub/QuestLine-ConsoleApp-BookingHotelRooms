# Getting started

The goal of this page is a small console app with one query, one command and a shell that prints the
results.

## 1. Create the project

```powershell
dotnet new console -n OrdersConsole
cd OrdersConsole
dotnet add reference ..\Commandeer.Console\Commandeer.Console.csproj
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

## 4. Write the shell

The shell is the only place that writes output. See [The shell and the prompt](shell-and-prompt.md) for
details.

```csharp
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;

class OrdersShell : IConsoleShell
{
    public void ShowPrompt() => Console.Write("> ");

    public void ShowResult(string line, object request, Result<object> result)
    {
        if (result.IsFailure) { ShowError(line, result.Error); return; }

        Console.WriteLine(result.Value switch
        {
            IReadOnlyList<string> orders => string.Join(Environment.NewLine, orders),
            Unit => "OK",
            var other => other.ToString(),
        });
    }

    public void ShowError(string line, Error error) => Console.WriteLine(error);   // "[NotFound] No such order."

    public void ShowHelp(string line, IReadOnlyList<CommandInfo> commands)
    {
        foreach (var command in commands) Console.WriteLine(command.Usage);
    }

    public void ShowExit(string line) => Console.WriteLine("Bye");
}
```

## 5. Build and run the app

```csharp
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Console;

var app = CommandeerApp.CreateBuilder(args);

app.Services.AddSingleton<IOrderStore, InMemoryOrderStore>();
app.Aliases["ListOrders"] = "lo";                              // optional: lo(C42) works too

await app.RunAsync<OrdersShell>();
```

`RunAsync<TShell>()` scans the assembly of `TShell` for requests, handlers and validators. It also checks
that every command has exactly one handler and then runs the prompt loop. The loop ends when the user
types `Exit()` or input ends.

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
                                                   // Commandeer reads nothing from them

app.OnStart(async services =>                      // runs before the first prompt, in the order added
    await services.GetRequiredService<IOrderStore>().LoadAsync(file));
```

## What fails at startup

`RunAsync` throws an `InvalidOperationException` before any `OnStart` work runs when:

- two commands share a name, or a name and an alias clash (names compare ignoring case)
- an alias in `app.Aliases` names a command that doesn't exist
- a request has more than one public constructor, or a constructor parameter can't be bound from text
- a command has no handler (the message names the interface to implement) or has two handlers

Catch the exception in `Main`, print it and return a non-zero exit code, as the sample app's
`ConsoleBookingAppEntry` does.

Next: [Requests, handlers and validators](requests-and-handlers.md).
