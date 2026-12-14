# Attaching from another window

A running app can open a local pipe so that another process of the same user on the same machine sends it
lines: the console app with its prompt open, or a form that hosts the session itself. Each line runs in the
running app, with its memory, caches and open windows, and one JSON line comes back. The app's side comes
first; [From the terminal: `-r`](#from-the-terminal--r) shows the client.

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

## From the terminal: `-r`

Make the client the first line of `Main`, before anything is built:

```csharp
if (await CommandeerAttach.TryRunClientAsync(args)) return;

var app = CommandeerApp.CreateBuilder(args);
// ... as before
```

With `-r` (`--running`) on the command line it sends the lines to the running instance, sets
`Environment.ExitCode` and returns true, so `Main` returns at once: the app is not built a second time (no
services, no `OnStart`, no required arguments). Without `-r` it returns false and does nothing. In a `Main` that
returns an `int`, as one ending in `return await app.RunOrProcessAsync();` does, write
`if (await CommandeerAttach.TryRunClientAsync(args)) return Environment.ExitCode;`: returning anything else would
replace the client's code. If the running
app gives `EnableAttach` another name, give the client the same one:
`TryRunClientAsync(args, o => o.AppName = "orders")`.

```powershell
app -r "ListOrders(C42)"                          # one line
app -r "Reload()" -r "ListOrders(C42)"            # in order, on one connection
app -r --script checks.cmdr --continue            # a script, every line
app -r "ListOrders(C42)" --pid 4711               # one of several instances
app -r                                            # a prompt in this window (below)
```

* **Output.** Each reply is printed on stdout as it came: one line of the JSON standard per line, so
  `(app -r "ListOrders(C42)" | ConvertFrom-Json).value` works. `--output json` is accepted and changes nothing.
  The client's own messages go to stderr.
* **Lines and scripts** follow the rules of `-p` ([Runs and scripts](runs-and-scripts.md)): they stop at the
  first failure unless `--continue` is given, blank lines and `#` lines in a script are skipped, and `Exit()`
  ends the run without a failure (the running app keeps running).
* **Exit codes** are those of `-p`, read from each reply: 0, 1 (failed result), 2 (parse error, an unmapped
  command included), 70 (unexpected). And:

| Code | Message on stderr |
|---|---|
| 70 | `No running <app> accepts -r. Start it with attach enabled, or use -p to run the line in a new process.` |
| 64 | `<n> instances of <app> are running (pids: …). Choose one with --pid.` Nothing is sent. |
| 70 | `No <app> with pid <pid> accepts -r.` |
| 70 | `The running app closed the connection.` (before a line's reply) |
| 64 | misused switches, nothing connected: a bare `-r` next to `-r "line"` or another `-r`, `--continue` with `-r` alone, a missing script, `--script` not straight after `-r`, `-p` with `-r`, `--output` other than `json`, `--pid` without a number |

An empty line (`-r ""`) is sent, and the running app refuses it as a parse error (2).

The switches are read left to right and the first misuse is reported, so `-p "X()" -r "Y()" --output xml` names
`-p` with `-r`. Only your own instances count: on Linux a socket file left by a process that is gone does not, and on
Windows, where pipe names are seen machine-wide, neither does another user's instance on the same host (its pipe
refuses you, so `--pid` naming it gives the 70 message).

An app without the client line exits 64 on `-r` with a message that names the line to add.

**A WinExe app** (a form, no console) run from a terminal attaches to that terminal's console and prints the
reply there. PowerShell does not wait for a WinExe app; pipe it to make it wait and set `$LASTEXITCODE`:

```powershell
.\WeatherDesktop.exe -r "Help()" | Out-Host; $LASTEXITCODE
```

### The prompt: `-r` alone

`app -r` without a line opens a prompt in this window that drives the running instance:

```text
> app -r
orders[4711]> Help()
{"line":"Help()","kind":"help",...}
orders[4711]> ListOrders(C42)
{"line":"ListOrders(C42)","kind":"result",...}
orders[4711]> Exit()
>
```

* **The prompt** is `<app>[<pid>]> ` on stdout, with the instance's name and process id. Each line typed runs in
  the running instance as with `-r "line"`, and its reply is printed as one line of the JSON standard. The
  running app's own outputs see the line too.
* **`Help()`** lists what the pipe reaches: the mapped commands, then `Help` and `Exit`.
* **A failure does not end it.** A failed result, a parse error or an unexpected error is printed and the prompt
  comes again. Blank lines are not sent; they give the prompt again.
* **`Exit()`** (or `exit`, in any case, sent as `Exit()`) or the end of input (Ctrl+Z then Enter on Windows,
  Ctrl+D on Linux) ends this client with exit code 0, whatever its lines did. The running app keeps running.
* **The instance** is found as for `-r "line"`, before any prompt: the 70 and 64 messages above, `--pid` to choose
  one of several. `--output json` is accepted; `--continue` is misuse (64), there is no first failure to stop at.
* **When the running app closes the connection** while the prompt waits for a line, the next line opens a new
  connection to the same instance without a message. When the app is gone by then, or the connection closes after
  a line was sent, the prompt writes `The running app closed the connection.` on stderr and exits 70.

A WinExe app reads the prompt's lines from the terminal it attached to. Run it with `| Out-Host` so PowerShell
waits for it: `.\WeatherDesktop.exe -r | Out-Host`.

## Not yet

* Caller checks (`Require(...)`, an operators group), size limits and timeouts on the pipe, and the caller in
  the audit come with R8. Until then, mapped requests are reachable by your own account only, and the `-r`
  client has no timeout either: while the running app's session is busy (a modal dialog, a long handler), `-r`
  waits for the reply.
* Generic-host and ASP.NET apps (`AddCommandeer(...).AddAttach()`) and `--watch` come later.

Next: [Hosting the session in your own app](embedding.md).
