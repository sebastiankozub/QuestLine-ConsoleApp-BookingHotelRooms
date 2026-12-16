# Results and errors

Expected failures are **values**, not exceptions. Handlers return a `Result` or a `Result<T>`, a validator's
failures become one `Validation` error, and the dispatcher returns the same type to the caller.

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

The same works on a `Task<Result<T>>`, such as the one a dispatcher returns, without awaiting each step:

```csharp
Result<BookingDetails> details = await commands.SendAsync(new BookRoomCommand(hotel, stay, type)) // Task<Result<int>>
    .BindAsync(id => queries.QueryAsync(new BookingQuery(id)))  // an asynchronous step that can fail
    .Ensure(booking => booking.Nights > 0, Error.Conflict("The booking has no nights."))  // a check
    .MapAsync(booking => new BookingDetails(booking));           // a step that cannot fail
```

- `BindAsync` takes an asynchronous step that returns `Task<Result<TOut>>`, such as another request.
- `MapAsync` takes a synchronous map, and `Ensure` a synchronous check and the `Error` to return when it fails.
- A failure skips every later step, unchanged. A null argument throws `ArgumentNullException` at the call.

See [Chaining requests](dispatcher-only.md#chaining-requests) for when to chain at the call site and when a
handler should send a request itself.

## Errors

An `Error` is a `Code` that code can match on, a `Message` for the user, and optional `Details`.

| Code | Created with | Who produces it |
|---|---|---|
| `Parse` | `Error.Parse(msg)` | the binder: wrong number of arguments, or a value of the wrong type |
| `Validation` | `Error.Validation(msg)` | your validators (the place for a request's rules), all failures in one error with a detail per field; the binder as a safety net when a request's constructor throws `ArgumentException` (with the parameter as the detail's field when the exception names it) |
| `NotFound` | `Error.NotFound(msg)` | your handlers |
| `Conflict` | `Error.Conflict(msg)` | your handlers: the request clashes with the current state (room already booked) |
| `Forbidden` | `Error.Forbidden(msg)` | your handlers: the caller may not do this |
| `Cancelled` | `Error.Cancelled(msg)` | the dispatcher, "<Name> was cancelled." when the caller's own token is cancelled (Ctrl+C at the prompt or in a `-p` run); a session names the command as typed (`Note`), the dispatcher alone the request type (`NoteCommand`). A `Cancelled` failure your handler returns itself keeps its message |
| `Unexpected` | `Error.Unexpected(msg)` | the dispatcher, for a request with no handler, or "An unexpected error occurred (id 3f2a9c1b)." for an exception thrown by a handler or behaviour, logged under that id |
| `InvalidFormat` | constant `ConsoleCommands.InvalidFormatCode` | the parser: the line is not `Name(...)` |
| `UnknownCommand` | constant `ConsoleCommands.UnknownCommandCode` | the parser: no such command or alias; suggests the closest name when it looks like a typo |

You can define codes of your own: `new Error("Overbooked", "The hotel is overbooked.")`. Match on
`error.Code` in your formatter to display them differently.

### Details

Every factory takes optional details, one `ErrorDetail(Field, Message)` per problem, in order. An empty
field means the problem is about the whole request. A list goes through the constructor.

```csharp
return Error.Validation("Dates are wrong.",
    new ErrorDetail("from", "must be before to"),
    new ErrorDetail("", "the stay is longer than 30 days"));

Error fromList = new(Error.ValidationCode, "Dates are wrong.", details);   // any IEnumerable<ErrorDetail>
```

`Details` is never null: an error without details has an empty list. The error keeps its own copy of
the list you pass.

`ToString()` gives `[Code] Message`, then each detail on its own line, indented two spaces:

```
[Validation] Dates are wrong.
  from: must be before to
  the stay is longer than 30 days
```

### Equality

Errors compare by value: code, message and details in order. Results do too: two successes are equal,
two failures are equal when their errors are, and a `Result<T>` also compares its value. A `Result` and
a `Result<int>` are never equal. So in tests you can write
`Assert.That(result, Is.EqualTo(Result.Failure<int>(Error.NotFound("x"))))`, and two `SessionOutcome`s
for the same line and outcome are equal.

The value is compared with its own `Equals`, so this holds when the value compares by value: records,
strings, numbers, `Unit`. A list or a class without its own `Equals` compares by reference, so two results
holding freshly built lists with the same items are **not** equal; compare the items instead
(`Assert.That(result.Value, Is.EqualTo(expected))`, which NUnit compares item by item).

Next: [Output and the prompt](output-and-prompt.md).
