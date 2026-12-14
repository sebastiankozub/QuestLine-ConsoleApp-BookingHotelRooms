# Output and the prompt

## What the user can type

| Input | Result |
|---|---|
| `Search(H1, 30, SGL)` | arguments are split on `,` and trimmed |
| `Search ( H1 , 30 , SGL )` | spaces around the name and the arguments are allowed |
| `Save()` | brackets are required, even with no arguments |
| `search(h1, 30, sgl)` | command names and aliases match ignoring case (argument values are passed as typed) |
| `Help()` | lists the commands |
| `Exit()` | closes the session and leaves |
| end of input (Ctrl+Z / Ctrl+D, or a script that ends) | leaves |
| an empty or blank line | nothing happens; the prompt is shown again |

Quoted values and named arguments are not supported yet.

## Where output goes

A line's result stays a C# object until an output takes it. The session turns each line into a
`SessionOutcome` (the line, its `Kind`, the request and a `Result<object>` with the handler's value) and
passes it to every output you attached, in the order you attached them:

```csharp
app.AddTextOutput(Console.Out, new OrdersTextFormatter());   // your text on the console
app.AddTextOutput(File.CreateText("session.log"), new OrdersTextFormatter());   // and the same text in a file
app.AddOutput(new AuditSink());                              // and the objects themselves, for your own code
```

| Kind | When | `Result` |
|---|---|---|
| `Result` | the line became a request and was sent | the handler's value, or a failure from a validator or the handler |
| `ParseError` | the line didn't become a request (`InvalidFormat`, `UnknownCommand`, `Parse`, `Validation` from a constructor) | a failure; `Request` is null |
| `Help` | `Help()` | success; the value is the `IReadOnlyList<CommandInfo>`: your commands by name, then `Help` and `Exit` |
| `Exit` | `Exit()` (line as typed) or end of input (line empty, `Request` null) | success with `Unit`; nothing comes after it |

Blank lines go to no output.

An app with no output attached fails at startup with a message naming `AddTextOutput`. (A built-in JSON
output as the default is planned.)

### A text formatter

`AddTextOutput(writer, formatter)` attaches a `TextSink`: it asks your `IOutputFormatter` for the text of
each outcome and writes it to the writer, followed by a newline. Return the text without a trailing
newline; return an empty string to show nothing. A formatter knows nothing about where the text goes, so
the same one works on the console, in a file and in a test:

```csharp
public sealed class OrdersTextFormatter : IOutputFormatter
{
    public string Format(SessionOutcome outcome) => outcome.Kind switch
    {
        OutcomeKind.Exit => "Bye",
        _ when outcome.Result.IsFailure => outcome.Result.Error.ToString(),     // "[NotFound] No such order."
        OutcomeKind.Help => string.Join(Environment.NewLine,
            ((IReadOnlyList<CommandInfo>)outcome.Result.Value).Select(c => c.Usage)),
        _ => (outcome.Request, outcome.Result.Value) switch
        {
            (_, IReadOnlyList<string> orders) => string.Join(Environment.NewLine, orders),
            (SaveCommand, _)                  => "Saved",
            (_, Unit)                         => "OK",
            (_, var other)                    => other.ToString() ?? "",
        },
    };
}
```

The booking sample's `BookingTextFormatter` is a fuller example.

### Your own output

Anything that is not text (a form, an audit log, a test) implements `IOutputSink` and uses the objects
directly:

```csharp
public sealed class AuditSink(IAuditLog log) : IOutputSink
{
    public ValueTask WriteAsync(SessionOutcome outcome, CancellationToken cancellationToken)
    {
        if (outcome.Request is ICommand) log.Record(outcome.Line, outcome.Result.IsSuccess);
        return ValueTask.CompletedTask;
    }
}
```

### Failures in an output

If an output throws, it gets the same outcome again with an `Unexpected` failure carrying the exception's
message, so it can still say something. If it throws again, that is ignored. The other outputs get the
outcome unchanged and the session goes on. This holds for cancellation too: once a line has run, its outcome
reaches every output, even if the caller cancels while the outputs are writing.

## The prompt

The console host writes `app.Console.Prompt` before each line is read; it may be several lines, such as a
banner. It goes to `app.Console.Output` (`Console.Out` by default). The prompt is empty by default, so
nothing is written.

```csharp
app.Console.Prompt = "> ";
```

## Help text

`CommandInfo.Usage` is generated from the constructor, for example `Search(hotelId, daysAhead, roomType)`.
Override it with `[ConsoleCommand(Usage = "...")]` when the format needs explaining, such as a date
format. The same usage string is appended to argument errors, so a good usage line helps in both places.

Next: [Using the CQRS core without a console](dispatcher-only.md).
