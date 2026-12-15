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
- The behaviours you registered run around the handler (see below).
- An exception thrown by a behaviour or a handler comes back as an `Unexpected` failure carrying the exception's message.
  The only exception that passes through is `OperationCanceledException` from **your own** cancelled
  token.
- A request with no handler gives an `Unexpected` failure. `AddCommandeerCqrs` throws at registration if a
  request has two handlers.

## Wrapping every request

To run the same code around every request, or every command (auditing, saving after a successful command,
timing), write a pipeline behaviour instead of repeating it in each handler:

```csharp
public sealed class AuditCommands<TRequest, TResponse>(IAuditLog audit)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : ICommand, IRequest<TResponse>              // commands only: queries skip it
{
    public async Task<Result<TResponse>> HandleAsync(
        TRequest request, Func<Task<Result<TResponse>>> next, CancellationToken cancellationToken)
    {
        var result = await next();                              // the inner behaviours, then the handler
        if (result.IsSuccess)
            audit.Record(request);
        return result;
    }
}

services
    .AddCommandeerCqrs(typeof(ListOrdersQuery).Assembly)
    .AddCommandeerBehavior(typeof(AuditCommands<,>));           // open generic: every request it fits
```

- Register each behaviour yourself, with `AddCommandeerBehavior<MyBehavior>()` for a class that implements
  `IPipelineBehavior<,>` for given request types, or `AddCommandeerBehavior(typeof(MyBehavior<,>))` for an
  open generic one. Behaviours are **never scanned**: a class you did not register does not run. A type that
  is not a behaviour throws `ArgumentException` at registration.
- `Order` decides where it runs: lower runs further outside. It defaults to 0, which is inside Commandeer's
  own behaviours (exceptions, logging, validation, events, all below 0), so your behaviour sees only valid
  requests. Declare `public int Order => -500;` in your class to run outside them; from C4 on, such a
  behaviour also sees invalid requests (until then Commandeer's validators run before every behaviour).
  Equal orders run in registration order.
- A closed behaviour applies to its own request type only: `IPipelineBehavior<IAuditable, Unit>` does not
  wrap a request that implements `IAuditable`. To wrap a family of requests, write an open generic with a
  constraint, as above.
- A behaviour can stop a request by returning a failure, such as `Error.Forbidden("...")`, without calling
  `next`. The behaviours inside it and the handler don't run.
- Each request resolves new behaviour instances in its own DI scope, so a behaviour can take the same scoped
  services (a unit of work, a `DbContext`) as the handler.
- `AddCommandeerCqrs` replaces an `IDispatcher` you registered yourself: wrapping dispatch is a behaviour's
  job, not a decorator's.

## When the type is known only at run time

`SendAsync(object request)` is for callers that build requests dynamically, such as a parser. It returns
`Result<object>` with the response boxed. An object that isn't an `IRequest<T>` gives an `Unexpected`
failure.

## Lifetimes

| Service | Lifetime |
|---|---|
| `ICommandDispatcher`, `IQueryDispatcher`, `IDispatcher` | one singleton behind all three |
| handlers, validators | transient, resolved in the request's scope |
| behaviours (`AddCommandeerBehavior`) | scoped: one instance per request |

The dispatcher class itself is internal. Depend on `ICommandDispatcher` or `IQueryDispatcher`, or on `IDispatcher` in generic code.

Next: [Testing](testing.md).
