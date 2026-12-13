# Using the CQRS core without a console

The CQRS core (`Commandeer.Cqrs.Abstractions` and `Commandeer.Cqrs`) has no dependency on consoles or text.
A worker service, a web endpoint or a test can register the handlers and send commands and queries
directly. The text layer is an optional front end on top of the same handlers.

```csharp
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;
using Commandeer.Cqrs;

var services = new ServiceCollection()
    .AddSingleton<IOrderStore, InMemoryOrderStore>()
    .AddCommandeerCqrs(typeof(ListOrdersQuery).Assembly);    // dispatchers + every handler and validator found

await using var provider = services.BuildServiceProvider();
```

## Commands and queries

Depend on the side you need, so the command/query split shows in your constructors:

```csharp
public class OrdersEndpoint(IQueryDispatcher queries, ICommandDispatcher commands)
{
    public Task<Result<IReadOnlyList<string>>> List(string customer) =>
        queries.QueryAsync(new ListOrdersQuery(customer));      // IQuery<T> only

    public Task<Result<Unit>> Cancel(int id) =>
        commands.SendAsync(new CancelOrderCommand(id));         // ICommand → Result<Unit>

    public Task<Result<int>> Place(string customer) =>
        commands.SendAsync(new PlaceOrderCommand(customer));    // ICommand<int> → Result<int>
}
```

`IQueryDispatcher` doesn't accept commands, so read-only code can't change state by accident.

`IDispatcher` is the general form that accepts any request. Use it only in code that treats commands and
queries alike. The text layer is one example: it learns the request type at run time.

All three are **the same singleton**, so the pipeline below is identical whichever you use.

## What every dispatch guarantees

- Each request runs in its **own DI scope**.
- Every `IValidator<TRequest>` runs first. The first failure is returned and the handler isn't called.
- An exception thrown by a handler comes back as an `Unexpected` failure carrying the exception's message.
  The only exception that passes through is `OperationCanceledException` from **your own** cancelled
  token.
- A request with no handler gives an `Unexpected` failure. `AddCommandeerCqrs` throws at registration if a
  request has two handlers.

## When the type is known only at run time

`SendAsync(object request)` is for callers that build requests dynamically, such as a parser. It returns
`Result<object>` with the response boxed. An object that isn't an `IRequest<T>` gives an `Unexpected`
failure.

## Lifetimes

| Service | Lifetime |
|---|---|
| `ICommandDispatcher`, `IQueryDispatcher`, `IDispatcher` | one singleton behind all three |
| handlers, validators | transient, resolved in the request's scope |

The dispatcher class itself is internal. Depend on `ICommandDispatcher` or `IQueryDispatcher`, or on `IDispatcher` in generic code.

Next: [Testing](testing.md).
