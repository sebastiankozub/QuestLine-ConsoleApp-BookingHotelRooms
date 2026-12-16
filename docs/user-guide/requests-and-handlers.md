# Requests, handlers and validators

## Pick the request kind

| You want to | Declare | Handle with |
|---|---|---|
| read data | `record XQuery(...) : IQuery<TResponse>` | `IQueryHandler<XQuery, TResponse>` |
| change state, nothing to return | `record XCommand(...) : ICommand` | `ICommandHandler<XCommand>`, returning `Unit.Value` |
| change state and return something | `record XCommand(...) : ICommand<TResponse>` | `ICommandHandler<XCommand, TResponse>` |

All three are `IRequest<TResponse>`. Implement `IRequestHandler<TRequest, TResponse>` directly only for a
request that is none of them.

## Requests become commands

Every **public**, concrete request type in the scanned assemblies becomes a console command. To keep a
request off the prompt, make it `internal`. Handlers and validators may be internal.

- **Name.** The type name without a trailing `Query` or `Command`: `SearchQuery` → `Search`. Names and
  aliases match ignoring case.
- **Arguments.** The parameters of the request's **only public constructor**, in order. A
  `record struct` declared without parentheses is a command without arguments.
- **Usage.** Generated as `Name(param1, param2)` with camelCase parameter names. It is shown in help and
  appended to argument errors.

`[ConsoleCommand]` (namespace `Commandeer.Console.Commands`) overrides any of these:

```csharp
[ConsoleCommand("Find", Aliases = ["f"], Usage = "Find(hotelId, yyyyMMdd | yyyyMMdd-yyyyMMdd)")]
public record SearchHotelQuery(string HotelId, DateRange Period) : IQuery<SearchResponse>;
```

Aliases can also be added at startup from configuration: `app.Aliases["Find"] = "fd";`.

## Parameter types

A parameter can be any of these types. Each argument is trimmed and parsed with the invariant culture.

| Type | Example input |
|---|---|
| `string` | `H1` (no quoting; a `,` or `)` can't be part of a value) |
| an enum | `Single`, `single` (by name, ignoring case; must be a defined value) |
| `int`, `long`, `decimal`, `bool`, `Guid`, `DateOnly`, ... | `30`, `12.5`, `true` |
| `DateRange` (Commandeer.Cqrs.Abstractions) | `20240901` or `20240901-20240905` (ends may be reversed) |
| your own `IParsable<T>` type | whatever its `TryParse` accepts |
| `T?` of any of the above | the same |

A parameter with a default value is optional: `record Top(int Count = 10)` accepts `Top()` and `Top(3)`.
Only trailing arguments can be left out, and an empty argument such as `Top(, 3)` is an error.

Rules about a request's values (ranges, lengths, "must exist") belong in a validator, not in the
request's constructor: see [Validators](#validators). A validator runs for every caller, the prompt, a
form or a test, and returns a `Validation` result; a constructor that throws is a `Validation` error only
at the prompt, and an exception everywhere else.

A constructor that throws an `ArgumentException` anyway is caught at the prompt as a safety net: the user
gets a `Validation` error that names the parameter, instead of an `Unexpected` one. Keep constructors for
what makes a value a value at all, such as your own `IParsable<T>` types (a bad one is a `Parse` error).

## Handlers

```csharp
public class SearchHandler(IHotelService hotels) : IQueryHandler<SearchQuery, SearchResponse>
{
    public async Task<Result<SearchResponse>> HandleAsync(SearchQuery query, CancellationToken ct = default)
    {
        var hotel = await hotels.FindAsync(query.HotelId, ct);
        if (hotel is null)
            return Error.NotFound($"Hotel {query.HotelId} not found.");   // expected failure: return it

        return new SearchResponse(hotel.FreeRooms(query.Period));         // success: implicit conversion
    }
}
```

- **One handler per request.** A second one fails at startup.
- **Lifetime.** Handlers are transient and resolved in a new DI scope for each request, so they can take
  scoped services.
- **Return expected failures; let faults throw.** The dispatcher turns any exception into an
  `Unexpected` error "An unexpected error occurred (id 3f2a9c1b).", logs the exception at Error under that
  id, and the app keeps running. The user never sees the exception's message; look the id up in the log.
  Don't wrap handlers in `try/catch`. Catch only a specific exception that you want to turn into a
  meaningful `Error`.
- **Honour the `CancellationToken`.** When the caller cancels, the `OperationCanceledException` you let
  through becomes a `Cancelled` error "<Name> was cancelled.". Passing the token on (to `Task.Delay`, a query, an
  `HttpClient`) is what makes Ctrl+C stop a long command at the prompt or in a `-p` run; a handler that ignores it
  runs to its end, and after the first press Ctrl+C cannot end it: at the prompt and in a `-p` run further presses
  wait for it (close the window or kill the process instead), and an `-r` client leaves with 130 while the line
  runs on in the app. A cancellation the handler causes itself,
  such as an `HttpClient` timeout, is reported as `Unexpected`, like any other fault.
- **Registered by hand.** You can register a handler yourself in `app.Services` instead of relying on the
  scan. It counts toward the one-handler rule.
- **Announce what happened with events.** A command handler takes `IEventCollector` and calls
  `events.Raise(new RoomBooked(...))`; every `IEventHandler<RoomBooked>` the scan found runs once the command
  has succeeded, in its DI scope. A failed command publishes nothing, and an event handler that throws is
  logged without undoing the command. See [Events](dispatcher-only.md#events).

## Validators

Validators are the one place for a request's rules: they keep rules out of handlers and out of request
constructors. A validator is a FluentValidation `AbstractValidator<T>` (the `FluentValidation` package comes
with `Commandeer.Cqrs`). Any number of them can exist for one request type.

```csharp
using FluentValidation;

public sealed class SearchQueryValidator : AbstractValidator<SearchQuery>
{
    public SearchQueryValidator()
    {
        RuleFor(q => q.HotelId).Length(2, 10).WithMessage("hotelId must be 2 to 10 characters.");
        RuleFor(q => q.DaysAhead).InclusiveBetween(1, 9999).WithMessage("daysAhead must be 1 to 9999.");
    }
}

public record TopQuery(int Count) : IQuery<IReadOnlyList<string>>;   // no rules in the request

public sealed class TopQueryValidator : AbstractValidator<TopQuery>
{
    public TopQueryValidator() => RuleFor(q => q.Count).GreaterThan(0).WithMessage("count must be positive.");
}
```

- **All failures at once.** The built-in validation behaviour runs every validator of the request, each to the
  end of its rules, before the handler. If any rule fails, the caller gets one `Validation` error. Its message
  is the failures' messages joined by one space, and it has a detail per failure: the field is the property
  path in camelCase (`HotelId` is `hotelId`, `Stay.To` is `stay.to`, a rule on the whole request has none),
  the text is the rule's message. Write each message as a sentence that names its field, because the
  message joins them: `Search(H, 0, SGL)` gives "daysAhead must be 1 to 9999. hotelId must be 2 to 10
  characters.".
- **Async rules and services.** `MustAsync` rules get the caller's `CancellationToken`; a cancelled request
  comes back as `Cancelled`. A validator's constructor can take services, resolved from the request's DI
  scope, so it sees the same scoped instances as the handler.
- **Found by the scan.** Validators are found by the same assembly scan as handlers and registered as
  transient; nothing is registered by hand. Abstract and open generic validators are skipped, so a shared
  base class or a rule set you `Include` stays out of the scan. A validator you also register by hand after
  `AddCommandeerCqrs` runs twice and reports each failure twice; if you must, register it before the call
  or with `TryAddEnumerable`.
- **Exact request type only.** A validator runs for the request type it names: an
  `AbstractValidator<BaseQuery>` or a validator of an interface does not run for a derived request. Write one
  per request type and share the rules with `Include`.
- **A validator that throws is a fault.** An exception in a rule or in a validator's constructor becomes
  `Unexpected` with an id, as a handler's does.

## Built-in commands

`Help()` and `Exit()` always exist. The session answers them itself and never sends them to the
dispatcher. They can be aliased like any other command (`app.Aliases["Exit"] = "q"`), and their names
are reserved.

Next: [Results and errors](results-and-errors.md).
