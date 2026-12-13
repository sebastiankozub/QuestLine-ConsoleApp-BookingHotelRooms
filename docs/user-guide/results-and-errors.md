# Results and errors

Expected failures are **values**, not exceptions. Handlers and validators return a `Result` or a
`Result<T>`, and the dispatcher returns the same type to the caller.

## Creating results

```csharp
Result ok        = Result.Success();
Result<int> one  = Result.Success(1);
Result<int> none = Result.Failure<int>(Error.NotFound("Nothing here."));

// implicit conversions make handlers short
Result<int> value = 42;
Result<int> fail  = Error.Validation("Must be positive.");
Result      check = Error.Validation("Must be positive.");
```

## Reading results

```csharp
if (result.IsSuccess) Use(result.Value);         // Value throws on a failure
if (result.IsFailure) Log(result.Error);         // Error throws on a success

if (result.TryGetValue(out var value)) Use(value);
```

## Composing results

```csharp
Result<HotelSummary> summary = FindHotel(id)            // Result<Hotel>
    .Bind(hotel => CheckOpen(hotel))                    // a step that can fail: returns Result<Hotel>
    .Map(hotel => new HotelSummary(hotel.Id, hotel.Name)); // a step that cannot fail
```

A failure skips every later `Map` and `Bind` and passes through unchanged.

## Errors

An `Error` is a `Code` that code can match on and a `Message` for the user. `ToString()` gives
`[Code] Message`.

| Code | Created with | Who produces it |
|---|---|---|
| `Parse` | `Error.Parse(msg)` | the binder: wrong number of arguments, or a value of the wrong type |
| `Validation` | `Error.Validation(msg)` | your validators; the binder when a request's constructor throws `ArgumentException` |
| `NotFound` | `Error.NotFound(msg)` | your handlers |
| `Unexpected` | `Error.Unexpected(msg)` | the dispatcher, for an exception thrown by a handler or a request with no handler |
| `InvalidFormat` | constant `ConsoleCommands.InvalidFormatCode` | the parser: the line is not `Name(...)` |
| `UnknownCommand` | constant `ConsoleCommands.UnknownCommandCode` | the parser: no such command or alias; suggests the closest name when it looks like a typo |

You can define codes of your own: `new Error("Conflict", "The room is already booked.")`. Match on
`error.Code` in the shell to display them differently.

Next: [The shell and the prompt](shell-and-prompt.md).
