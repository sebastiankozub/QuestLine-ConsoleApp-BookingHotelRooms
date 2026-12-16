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
- The request's validators (FluentValidation `AbstractValidator<T>`, found by the scan) all run in Commandeer's
  `ValidationBehavior` at `Order` -200. If any rule fails, every failure comes back in one `Validation` error
  with a detail per field, and the behaviours inside it and the handler aren't called.
- The behaviours you registered run around the handler (see below).
- An exception thrown by a behaviour or a handler comes back as an `Unexpected` failure "An unexpected error
  occurred (id 3f2a9c1b).", never with the exception's message. The full exception is logged at Error under
  the same id (`ErrorId`) through the app's `ILoggerFactory`, so the id a user reports finds the log entry;
  without logging the reply still carries an id.
- When **your own** token is cancelled, the request comes back as a `Cancelled` failure "<Name> was
  cancelled." (the request type's name) instead of throwing. A handler's own timeout stays `Unexpected`.
- Commandeer's `ExceptionBehavior` does this at `Order` -400, and `AddCommandeerCqrs` always registers it. A
  behaviour of yours with a lower `Order` runs outside it: it sees these failures, and what it throws itself
  reaches your call, so it handles its own exceptions. `Order` -400 itself is reserved: pick -401 or lower to
  run outside, -399 or higher to run inside.
- Validation runs inside `ExceptionBehavior`, so an exception thrown by a validator (in a rule or its
  constructor) is `Unexpected` too.
- When the app registers an `ILoggerFactory` (a generic host always does), Commandeer's `LoggingBehavior` at
  `Order` -300 logs **one line per request**, category `Commandeer.Cqrs.LoggingBehavior`:
  "BookRoom ended with NotFound in 3 ms." (template `{RequestName} ended with {Outcome} in {DurationMs} ms.`,
  written inside a scope holding the same three properties). `Outcome` is `Succeeded` or the error's code;
  the line is at Information on success, Error for `Unexpected` and Warning for any other failure, your own
  codes included. It never logs the request's fields or the error's message, since a message may quote a
  field. A fault gives this Error line and `ExceptionBehavior`'s entry, which carries the exception and its
  id. Without an `ILoggerFactory` nothing is logged. To quieten it, set the `Commandeer.Cqrs` category to
  Warning in your logging configuration.
- A request with no handler gives an `Unexpected` failure. `AddCommandeerCqrs` throws at registration if a
  request has two handlers; calling it again with the same assembly changes nothing.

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
  requests. A behaviour below -200 runs outside validation: it also sees invalid requests and their
  `Validation` failures. One between -400 and -300 runs outside logging: what it returns without calling
  `next` is not logged. Declare `public int Order => -500;` in your class to run outside them all. Equal
  orders run in registration order.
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
