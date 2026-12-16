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
| Ctrl+C while a line runs | cancels it: the handler's token is cancelled, the outputs show `Cancelled` "BookRoom was cancelled." (the command's name) and the prompt comes back; more presses are ignored until that line ends, so a handler that ignores its token cannot be ended with Ctrl+C (close the window or kill the process) |
| Ctrl+C at an idle prompt | writes "Press Ctrl+C again to exit." and the prompt again; a second Ctrl+C within 2 s closes the session (the outputs get the exit outcome) and leaves with exit code 0; after 2 s, or after a line, it starts over |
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

### JSON, the default

An app with no output attached writes each outcome as one JSON line to `app.Console.Output` (`Console.Out`
by default, the same writer as the prompt). Attaching any output replaces this default; to keep JSON next
to your own outputs, attach it like the others. A prompt you set is written to the same writer, before each
line, so leave `app.Console.Prompt` empty (the default) when another program reads the JSON. In a `-p` run,
`--output json` puts the same JSON in place of your text on the console without changing the app (see
[Runs and scripts](runs-and-scripts.md)):

```csharp
app.AddTextOutput(Console.Out, new OrdersTextFormatter());   // your text on the console
app.AddJsonOutput(File.CreateText("session.jsonl"));         // and JSON lines in a file
```

Each line is one object: `line`, `kind`, `request` (the request's public properties, or `null`), then
`value` for a success or `error` for a failure:

```json
{"line":"Find(A)","kind":"result","request":{"name":"A"},"value":{"id":1,"name":"A"}}
{"line":"Find(Z)","kind":"result","request":{"name":"Z"},"error":{"code":"NotFound","message":"No item Z.","details":[]}}
{"line":"Book(H1, 20270115-20270117, 0)","kind":"result","request":{"hotelId":"H1","dates":{"from":"2027-01-15","to":"2027-01-17"},"guests":0},"error":{"code":"Validation","message":"The booking is not valid.","details":[{"field":"guests","message":"must be at least 1"}]}}
{"line":"Fnd(A)","kind":"parseError","request":null,"error":{"code":"UnknownCommand","message":"Command 'Fnd' not found.","details":[]}}
{"line":"Help()","kind":"help","request":{},"value":[{"name":"Find","usage":"Find(name)"},{"name":"Help","usage":"Help()"},{"name":"Exit","usage":"Exit()"}]}
{"line":"Save()","kind":"result","request":{},"value":null}
{"line":"","kind":"exit","request":null,"value":null}
```

- `kind` is `result`, `help`, `exit` or `parseError`.
- `Unit` is `null`, at the top (`"value":null`) and inside a value; `error.details` is always there, empty when there are none.
- Names are camelCase, enums are their names (`"SGL"`), `DateOnly` is `"2027-01-15"`, and text such as
  `"Café"` is not escaped beyond what JSON needs. Text JSON can't hold (a lone UTF-16 surrogate) is written
  as `\uFFFD`.
- A value or request JSON can't write (a cycle, a delegate, a property that throws) makes the JSON output
  throw, so it gets an `Unexpected` error for that line instead, with `"request":null` (see "Failures in an
  output" below).

`JsonFormatter` is the formatter behind it; pass it to `AddTextOutput` or use it in your own sink if you
need it elsewhere. Its settings can't be changed yet.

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
        _ when outcome.Result.IsFailure => outcome.Result.Error.ToString(),     // "[NotFound] No such order."
        OutcomeKind.Exit => "Bye",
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
        if (outcome.Request is { } request && IsCommand(request)) log.Record(outcome.Line, outcome.Result.IsSuccess);
        return ValueTask.CompletedTask;
    }

    // ICommand or ICommand<T>; queries, Help() and Exit() are not recorded
    private static bool IsCommand(object request) => request.GetType().GetInterfaces().Any(i =>
        i == typeof(ICommand) || i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>));
}
```

An app that hosts the session itself (a form) can take the outcomes as an event instead of writing a sink:
`app.AddEventOutput()` attaches an `EventSink` and returns it, and its `Written` event is raised for every
outcome. See [Hosting the session in your own app](embedding.md).

### Failures in an output

If an output throws, it gets the outcome again with the same line and kind, no request (the request may be
what it failed on) and an `Unexpected` failure carrying the exception's message, so it can still say
something. If it throws again, that is ignored. The other outputs get the outcome unchanged and the session
goes on. This holds for cancellation too: once a line has run, its outcome reaches every output, even if the
caller cancels while the outputs are writing. In a formatter, check `IsFailure` before `Kind`, or a failed
exit looks like a normal one.

## The prompt

The console host writes `app.Console.Prompt` before each line is read; it may be several lines, such as a
banner. It goes to `app.Console.Output`; until you set that, it is whatever `Console.Out` is when the
prompt is written, so a `Console.SetOut` after `CreateBuilder` counts. The prompt is empty by default, so
nothing is written.

```csharp
app.Console.Prompt = "> ";
```

## Help text

`CommandInfo.Usage` is generated from the constructor, for example `Search(hotelId, daysAhead, roomType)`.
Override it with `[ConsoleCommand(Usage = "...")]` when the format needs explaining, such as a date
format. The same usage string is appended to argument errors, so a good usage line helps in both places.

Next: [Runs and scripts with `-p`](runs-and-scripts.md).
