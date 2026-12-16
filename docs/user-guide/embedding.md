# Hosting the session in your own app

The console prompt is one host. A desktop form, a service or a test can host the same session itself:
it calls `ExecuteAsync` with each line and gets the outcomes through its outputs, with no console at all.
[samples/Weather/WeatherDesktop](../../samples/Weather/WeatherDesktop) is a complete WinForms app built
this way: a text box, a log and a chart drawn from the typed result.

## From the builder

```csharp
public partial class ForecastForm(string[] args) : Form
{
    private ICommandSession? _session;

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        var app = CommandeerApp.CreateBuilder(args);
        app.Services.AddWeatherSample();

        var output = app.AddEventOutput();                      // an EventSink: raises Written for every outcome
        output.Written += Show;                                 // called on the UI thread

        _session = await app.BuildSessionAsync(typeof(ForecastQuery).Assembly);
    }

    private async void Input_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && _session is { IsClosed: false })
            await _session.ExecuteAsync(input.Text);            // the outcome arrives in Show
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || _session is not { } session) return;

        e.Cancel = true;                                        // close once the session is disposed
        _session = null;
        await session.DisposeAsync();
        Close();
    }

    private void Show(SessionOutcome outcome) =>
        log.Items.Add(outcome.Result.IsSuccess ? $"✓ {outcome.Line}" : $"✗ {outcome.Line}: {outcome.Result.Error.Message}");
}
```

`BuildSessionAsync` does what `RunAsync` does up to the first prompt: it registers the commands and
handlers, fails at once on a command without a handler, builds the services and runs the `OnStart`
actions. Then it gives you the session instead of starting a prompt loop. Nothing reads `app.Input` and
nothing writes a prompt. With no output attached the session writes nothing anywhere: unlike the console
host, it has no JSON default, and the outcomes are only what `ExecuteAsync` returns. A builder makes one
session: a second `BuildSessionAsync` or `RunAsync` throws, so create a new builder for another one.

`app.AddEventOutput()` is an output like any other (see [Output and the prompt](output-and-prompt.md)):
it gets every outcome after the outputs attached before it. Its `Written` event hands you the
`SessionOutcome` with the handler's C# value, so a form can draw a chart from it. Each subscriber is
called on its own: one that throws gets the outcome again as an `Unexpected` failure without the request,
and the other subscribers and outputs see the line once.

## From your own container

An app that already has a container (ASP.NET, a worker, a test) registers Commandeer in it and creates
sessions from it:

```csharp
services.AddMyAppServices();
services.AddCommandeer(typeof(ForecastQuery).Assembly);        // commands, dispatcher, handlers, session factory
await using var provider = services.BuildServiceProvider();

var output = new EventSink();
output.Written += outcome => Console.WriteLine(outcome.Line);
await using var session = provider.GetRequiredService<ICommandSessionFactory>().CreateSession(output);
await session.ExecuteAsync("Forecast(Oslo, 3)");
```

`AddCommandeer` is the registration `CommandeerApp` uses too. It checks right away that every command has
one handler, so register any handler you add by hand before you call it. Call it once per container, with
every assembly to scan; the factory then makes as many sessions as you need. `CreateSession` takes the outputs
for that session, in order; none is fine. `AddCommandeer(aliases, assemblies)` takes aliases as well, such as
`new Dictionary<string, string> { ["Forecast"] = "f" }`, as `app.Aliases` does for a console app; an alias of a
command that does not exist throws there.

A generic-host or ASP.NET app goes one step further with the `Commandeer.Asp` package: `-p` runs with its
container, the attach pipe runs as a hosted service, and the outputs are the `IOutputSink` services registered in
the container. See [Generic-host and ASP.NET apps](hosting.md).

## Threads and order

* **The caller's context.** The handler's result and every output are handled on the context
  `ExecuteAsync` was called from. Called from a WinForms or WPF event handler, your outputs run on the UI
  thread and can touch controls directly.
* **One line at a time.** A second `ExecuteAsync` while a line is running waits for it, then runs. The
  outputs see the lines in the order they were run. Don't await `ExecuteAsync`, `CloseAsync` or
  `DisposeAsync` from inside an output (a `Written` handler included): they wait for the running line, which
  waits for the output. A blank line neither waits nor is cancelled.
* **Closed is final.** After `Exit()`, `CloseAsync()` or disposing, `ExecuteAsync` throws
  `InvalidOperationException`, also for a line that was waiting when the session closed. Keep the session
  in a field and check `IsClosed` before each line.
* **Cancelling.** A cancelled token stops a line that is still waiting with `OperationCanceledException`,
  and it reaches no output. A line cancelled while its request runs comes back as a `Cancelled` outcome
  ("Note was cancelled.", with the command's name, not the request type's) that reaches every output like any
  other. Your host passes its own token: the session does not listen to Ctrl+C. Once a line has run, its outcome
  reaches every output.

## Attaching from another window

A session from `BuildSessionAsync` can be reached from another process too: call `app.EnableAttach()` and map
what may be reached before building it. Lines from the pipe then run in this session on the UI thread it was
built on, and your outputs (an event output included) see them like a line typed in the form. See
[Attaching from another window](attach.md).

## Disposing

Disposing a session closes it without an exit outcome, so a form that is closing gets no late call. It
waits for a running line. A form disposes it in `FormClosing`, as in the example above: an `async void`
handler returns at its first `await`, so disposing in `FormClosed` may let the app end before the dispose
finishes. A session from `BuildSessionAsync` owns the services it was built with and disposes them too. A session from `ICommandSessionFactory` leaves the container to you.

Next: [Generic-host and ASP.NET apps](hosting.md).
