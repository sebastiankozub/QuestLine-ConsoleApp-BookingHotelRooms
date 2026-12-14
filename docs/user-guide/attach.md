# Attaching from another window

A running app can open a local pipe so that another process of the same user on the same machine sends it
lines: the console app with its prompt open, or a form that hosts the session itself. Each line runs in the
running app, with its memory, caches and open windows, and one JSON line comes back. The client for the
terminal (`app -r "line"`) comes next; this page covers the app's side.

## Turn it on

Reference the `Commandeer.Cmd` project, turn attach on and map what may be reached:

```csharp
using Commandeer.Cmd;
using Commandeer.Console;

var app = CommandeerApp.CreateBuilder(args);
// ... services, outputs, OnStart as usual
app.EnableAttach();                     // the pipe; nothing is reachable yet
app.MapAttach<ListOrdersQuery>();       // this request may be sent from another window
return await app.RunOrProcessAsync();
```

Attach is off unless your code calls `EnableAttach`. Nothing is reachable until it is mapped:

| Call | Maps |
|---|---|
| `app.MapAttach<T>()` | the request `T`, one of the app's commands |
| `app.MapAttachQueries()` | every query (`IQuery<T>`) of the app |
| `app.MapAttachAll()` | every request of the app, commands included: for local tools where that is the point |

`Help()` and `Exit()` are always reachable. Mapping a type that is not one of the app's commands stops the app
when it is built (`InvalidOperationException` naming the type), before any `OnStart` action runs. Mapping
without `EnableAttach` opens nothing.

## When the pipe is open

The pipe opens when the session is built for the prompt (`RunAsync`, or `RunOrProcessAsync` without `-p`) or
for your own host (`BuildSessionAsync`), and closes when the session does: `Exit()`, the end of input,
`CloseAsync` or disposing it. A `-p` run never opens one.

`Commandeer:Attach:Enabled = false` in `app.Configuration` (for example in `appsettings.json`) switches attach
off for that run. Configuration never switches it on, and never maps anything.

## Its name

| | Where |
|---|---|
| Windows | the named pipe `commandeer.<app>.<pid>`, which admits only your own account and denies network logons |
| Linux | the socket `$XDG_RUNTIME_DIR/commandeer/<app>.<pid>.sock` (or `/tmp/commandeer-<uid>/` without that variable), in a folder only you can open (0700), the socket itself 0600 |

`<app>` is the entry assembly's name unless you give another, and `<pid>` the app's process id:

```csharp
app.EnableAttach(o => o.AppName = "orders");
```

A name that is empty, only white space, or holds `/` or `\` stops the app when it is built
(`InvalidOperationException` naming `AttachOptions.AppName`), with the mapping check and before any `OnStart`
action runs, also for a `-p` run and when configuration switches attach off. On Linux a socket path longer than
107 bytes (a long name or `XDG_RUNTIME_DIR`) cannot be bound: starting the session (after the `OnStart` actions)
fails with an `IOException` that names the path, before anything is created or bound; pick a shorter `AppName`.

One process can attach several sessions only under different names. Building a second session with a name whose
pipe is already open (in this process, or taken by another one) fails with an `IOException`, and the first keeps
its pipe. On Linux a socket file nothing listens on, left by an earlier process with the same id, is replaced.

## What a line does there

A client connects, sends each line as one JSON request `{"line":"ListOrders(C42)"}` and reads one line back,
in the JSON standard of [Output and the prompt](output-and-prompt.md). The connection stays open for the next
line. A leading UTF-8 byte order mark on the connection's first request, as Windows PowerShell 5's
`StreamWriter` writes, is skipped; anywhere else it makes the request malformed.

* **Like a typed line.** A mapped line runs through the app's own session: its validators, its DI scope, and
  your outputs see the outcome too, so a form shows what a remote line did and the console prints it. The
  console host writes its prompt again after it, and never prints it between a typed line's outcome and the
  prompt after that line.
* **One at a time.** Remote lines and the ones typed at the prompt or in a form take turns, as in
  [Hosting the session in your own app](embedding.md). A remote line that arrives while a typed command still
  runs waits for it, however long it takes: there is no timeout on the pipe yet (see [Not yet](#not-yet)).
* **On your UI thread.** A line from the pipe runs on the `SynchronizationContext` that was current when the
  session was built: built from a form's `Load`, your outputs run on its UI thread as for a line typed there.
* **Not mapped.** A line naming anything else gets exactly the parse error of an unknown command
  (`UnknownCommand`), with "did you mean" only among the mapped commands. It never reaches the session, so your
  outputs don't see it.
* **`Help()`** runs through the session (your outputs see the whole list), and the client gets only the mapped
  commands, then `Help` and `Exit`.
* **`Exit()`** ends that client's connection, without a reply. The app keeps running.
* **An empty line.** A `line` that is empty or only white space gets a `parseError` with code `Validation`
  ("The request's line is empty."). It never reaches the session, and the connection stays open.
* **Not a request.** Anything that is not one JSON object with a string `line` gets a `parseError` with code
  `Validation` and the connection closes.

## The audit

Every request that comes through the pipe is logged through the app's `ILogger`: register an `ILoggerFactory`
in `app.Services` (for example with `services.AddLogging(...)`) to receive it. Without one, nothing is logged.
Lines typed into the session directly are not audited.

| Field | Value |
|---|---|
| category | `Commandeer.Attach` |
| `Line` | the line, or the raw request when it was not one |
| `RequestType` | the request's type name, such as `ListOrdersQuery`; none when the line became no request |
| `Outcome` | `Succeeded` (a remote `Exit()` too, with request type `ExitCommand`), `Failed` (a failed result or a parse error of a mapped command), `Unmapped`, `Refused` (not a request, or an empty line; no request type) |
| `DurationMs` | from reading the request to answering it |

## Not yet

* The `-r` client in the terminal (`app -r "line"`, finding the instance, `--pid`, exit codes) comes with R2,
  and its interactive prompt with R3.
* Caller checks (`Require(...)`, an operators group), size limits and timeouts on the pipe, and the caller in
  the audit come with R8. Until then, mapped requests are reachable by your own account only.
* Generic-host and ASP.NET apps (`AddCommandeer(...).AddAttach()`) and `--watch` come later.

Next: [Hosting the session in your own app](embedding.md).
