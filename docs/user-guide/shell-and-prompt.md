# The shell and the prompt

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

## The shell

`IConsoleShell` is your app's side of the console. The host reads each line, the session turns it into an
outcome, and the host calls one shell method for each outcome:

| Method | Called when |
|---|---|
| `ShowPrompt()` | before each line is read |
| `ShowResult(line, request, result)` | the line became a request and was sent. `result` can still be a failure from a validator or the handler |
| `ShowError(line, error)` | the line didn't become a request (`InvalidFormat`, `UnknownCommand`, `Parse`, `Validation` from a constructor), or showing an outcome threw |
| `ShowHelp(line, commands)` | `Help()`; `commands` lists your commands by name, then `Help` and `Exit` |
| `ShowExit(line)` | `Exit()` (line as typed) or end of input (`line` is empty); nothing is called afterwards |

The shell is registered as a singleton and built by DI, so its constructor can take any service, such as
a `TextWriter` or your options. If you register an instance of the shell yourself, QuickConsole uses
yours.

### Displaying results by type

`ShowResult` receives the request and the boxed response. Matching on both keeps the display code in one
place:

```csharp
public void ShowResult(string line, object request, Result<object> result)
{
    if (result.IsFailure) { ShowError(line, result.Error); return; }

    output.WriteLine((request, result.Value) switch
    {
        (_, SearchResponse search)         => Format(search),
        (_, IReadOnlyList<HotelSummary> h) => string.Join(Environment.NewLine, h.Select(x => $"{x.Id} {x.Name}")),
        (SaveCommand, _)                   => "Saved",
        (_, Unit)                          => "OK",
        _                                  => result.Value.ToString(),
    });
}
```

### Failures while showing

If your `ShowResult`, `ShowHelp` or `ShowExit` throws, the host reports it through `ShowError` as
`Unexpected` and reads the next line. If `ShowError` itself throws, the app stops, so keep it simple.

## Help text

`CommandInfo.Usage` is generated from the constructor, for example `Search(hotelId, daysAhead, roomType)`.
Override it with `[ConsoleCommand(Usage = "...")]` when the format needs explaining, such as a date
format. The same usage string is appended to argument errors, so a good usage line helps in both places.

Next: [Using the dispatcher without a console](dispatcher-only.md).
