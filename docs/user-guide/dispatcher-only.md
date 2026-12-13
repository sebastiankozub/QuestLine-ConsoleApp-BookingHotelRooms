# Using the dispatcher without a console

The CQRS part (`QuickConsole.Abstractions` and `QuickConsole.Cqrs`) has no dependency on consoles. A worker
service, a web app or a test can register the handlers and send requests directly:

```csharp
using Microsoft.Extensions.DependencyInjection;
using QuickConsole.Abstractions;
using QuickConsole.Cqrs;

var services = new ServiceCollection()
    .AddSingleton<IOrderStore, InMemoryOrderStore>()
    .AddQuickCqrs(typeof(ListOrdersQuery).Assembly);    // dispatcher + every handler and validator found

await using var provider = services.BuildServiceProvider();
var dispatcher = provider.GetRequiredService<IDispatcher>();

Result<IReadOnlyList<string>> orders = await dispatcher.SendAsync(new ListOrdersQuery("C42"));
```

## What `SendAsync` guarantees

- Each request runs in its **own DI scope**.
- Every `IValidator<TRequest>` runs first. The first failure is returned and the handler isn't called.
- An exception thrown by a handler comes back as an `Unexpected` failure carrying the exception's message.
  The only exception that passes through is `OperationCanceledException` from **your own** cancelled
  token.
- A request with no handler gives an `Unexpected` failure. `AddQuickCqrs` throws at registration if a
  request has two handlers.

## When the type is known only at run time

`SendAsync(object request)` is for callers that build requests dynamically, such as a parser. It returns
`Result<object>` with the response boxed. An object that isn't an `IRequest<T>` gives an `Unexpected`
failure.

## Lifetimes

| Service | Lifetime |
|---|---|
| `IDispatcher` | singleton |
| handlers, validators | transient, resolved in the request's scope |

The dispatcher implementation is internal. Always depend on `IDispatcher`.

Next: [Testing](testing.md).
