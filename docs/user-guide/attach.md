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
app.EnableAttach();                                        // the pipe; nothing is reachable yet
app.MapAttach<ListOrdersQuery>();                          // any identified caller may send this request
app.MapAttach<ReindexCommand>().Require(c => c.IsInRole("ops")); // only callers that pass the check
return await app.RunOrProcessAsync();
```

Attach is off unless your code calls `EnableAttach`. Nothing is reachable until it is mapped:

| Call | Maps |
|---|---|
| `app.MapAttach<T>()` | the request `T`, one of the app's commands |
| `app.MapAttachQueries()` | every query (`IQuery<T>`) of the app |
| `app.MapAttachAll()` | every request of the app, commands included: for local tools where that is the point |

Each call returns an `AttachRequestBuilder`, to which `Require(...)` adds checks of the caller
([Who may run what](#who-may-run-what)). `Help()` and `Exit()` are always reachable and need no check. Mapping a
type that is not one of the app's commands stops the app when it is built (`InvalidOperationException` naming the
type), before any `OnStart` action runs. Mapping without `EnableAttach` opens nothing.

Map and add `Require(...)` checks before the app runs: the mappings are checked and locked when it starts
(`RunAsync`, `RunOrProcessAsync`, `BuildSessionAsync`, a `-p` run). A later `MapAttach<T>()`, `MapAttachQueries()`,
`MapAttachAll()` or `.Require(...)` throws `InvalidOperationException` and adds nothing: "MapAttach must be called
before the app runs: the mappings are checked when RunAsync or RunOrProcessAsync begins (MapAttach<NoteCommand>())."
(for `Require`: "Require must be called ... (MapAttach<CountQuery>().Require)."). A generic host says "before the host
runs" ([hosting](hosting.md)).

The [security page](security.md) has the threat model, the defaults and a production checklist.

## When the pipe is open

The pipe opens when the session is built for the prompt (`RunAsync`, or `RunOrProcessAsync` without `-p`) or
for your own host (`BuildSessionAsync`), and closes when the session does: `Exit()`, the end of input,
`CloseAsync` or disposing it. A `-p` run never opens one.

`Commandeer:Attach:Enabled = false` in `app.Configuration` (for example in `appsettings.json`) switches attach
off for that run. Configuration never switches it on, never maps anything and never changes the options below.

## Who may run what

Every connection's caller is read from the pipe itself; nothing is typed and nothing can be claimed:

| | The caller |
|---|---|
| Windows | the client's `WindowsIdentity`: a `WindowsPrincipal` named `DOMAIN\user`, whose groups are its roles (`IsInRole(@"CONTOSO\ops")`) |
| Linux | the socket peer's uid (`SO_PEERCRED`): a `ClaimsPrincipal` named after the user, the uid as `ClaimTypes.NameIdentifier`, and one `ClaimTypes.Role` claim per group name (`IsInRole("ops")`) |

Only Windows and Linux are targets. On other systems, such as macOS, every caller is anonymous (so every line is
refused) and the `-r` client trusts no socket (exit 70, "nothing was sent").

* **Anonymous callers are refused.** A caller that cannot be identified gets `Forbidden` ("The caller could not
  be identified.", kind `result`, exit 1 in the `-r` client) for every line, `Help()` included. Nothing reaches
  the session; the connection stays open.
* **Checks.** `Require(principal => ...)` adds a check to a mapping; call it again for more, and all must pass.
  A request covered by several mappings (by `MapAttach<T>()` and by `MapAttachAll()`) must pass every check of
  each. A caller that fails one gets `Forbidden` ("Reindex is not allowed for CONTOSO\bob."), and nothing reaches
  the session. A check that throws refuses. `Require(null)` throws `ArgumentNullException`.
* **A check that does not finish in time refuses.** A line's checks share its `LineTimeout`, counted from the
  request's first byte ([Limits](#limits)). A check still running then gets `Forbidden` "The check for Reindex did
  not finish within LineTimeout." (exit 1 in `-r`, audited `Refused`); the connection stays open for the next line.
  The check itself is not cancelled: the line only stops waiting for it.
* **Checks run for each line**, when it arrives, and only the checks of that line's request type: a check that
  changes its mind (a role removed, a time window closed) refuses the connection's next line, and a connection
  that sends only `Note(...)` never runs the checks of other requests. `Help()` and an unknown command's "did
  you mean" run the checks of every mapped request at that line, to list or suggest only what the caller passes.
* **`AttachChecks.SameUser`** admits only the app's own account (its SID on Windows, its uid on Linux):
  `app.MapAttachAll().Require(AttachChecks.SameUser)`, as the booking sample does.
* **`Help()`** lists only what this caller may run, then `Help` and `Exit`. A mapped command the caller may not
  run is refused by name; anything not mapped stays an unknown command.

Handlers see the caller through `ICaller` (`Principal`, `IsRemote`), taken in their constructor like any service:

```csharp
internal sealed class ReindexHandler(ICaller caller, ILogger<ReindexHandler> log) : ICommandHandler<ReindexCommand>
{
    public Task<Result<Unit>> HandleAsync(ReindexCommand request, CancellationToken cancellationToken)
    {
        log.LogInformation("Reindex asked by {Caller}", caller.Principal.Identity?.Name);
        // ...
    }
}
```

A line that came through the pipe gives its caller and `IsRemote` true; a line typed at the prompt, in a form or
run with `-p` gives the process's own user and `IsRemote` false. `ICaller` is registered by `EnableAttach`, the
`MapAttach` calls and `RunOrProcessAsync`. Handlers rarely need it: the checks run before the line is dispatched.

**An operators group.** By default the pipe admits only the app's own account. To let a group in too (people
who operate an IIS app pool or a service account's app, for example), name it:

```csharp
app.EnableAttach(o => o.OperatorsGroup = @"CONTOSO\ops");   // Linux: o.OperatorsGroup = "ops"
```

On Windows the pipe's ACL then also allows that group to read and write (never to create the pipe); on Linux
the socket folder becomes 0750 and the socket 0660, both with that group. Its members are still identified and
checked: map with a check that admits them, such as `Require(c => c.IsInRole(@"CONTOSO\ops"))`. A group the
system does not know stops the app when it is built (`InvalidOperationException` naming
`AttachOptions.OperatorsGroup`), before any `OnStart` action.

The Linux socket folder is shared by all of your apps. An app creates it 0700 (0750 with an operators group); when
it exists already, an app with an operators group gives it that group and widens it to 0750, and an app without one
leaves its mode alone, so starting a second app never locks operators out of the first app's socket. Two apps with
different operators groups share that folder, which keeps the group of the last one started with one.

What the group gets is the right to open the pipe. **The `-r` client trusts only a pipe that your own account
owns** (the check that keeps another user's pipe from receiving your lines, see [Security](security.md)), so a
member of the group who runs `app -r ...` against an app under another account names that account with
`--app-account`:

```powershell
app -r "Cities()" --app-account "IIS AppPool\weather"    # Windows: an IIS pool, or CONTOSO\svc-weather
app -r "Cities()" --app-account weather                  # Linux: the account the app runs as
```

The client then also trusts a pipe owned by that account (on Linux: a socket whose peer runs as it). The pipe's
server process must still be the instance chosen, and a pipe of any third account is still refused. On Linux the
client also looks for instances in `/tmp/commandeer-<uid of that account>/`. An app can set the account in code
instead, `TryRunClientAsync(args, o => o.AppAccount = @"IIS AppPool\weather")`; the switch wins over it, and a
blank option (an empty value bound from configuration) counts as none. The account is one user or service account,
never a group: on Windows a user, LocalSystem, LocalService, NetworkService, a service's virtual account
(`NT SERVICE\<name>`) or an IIS pool. A name the system does not know gives `Unknown account '<name>' given to
--app-account.` (or `... given to AttachOptions.AppAccount.`), a group such as `Administrators` gives `'<name>' given
to --app-account is not a user or service account.`, and `--app-account ""` is a misused switch; each exits with 64
before anything is connected. Without `--app-account` a member is refused as before: on Windows with "The attach pipe
of <app> (pid <pid>) is not owned by that process; nothing was sent." (exit 70), on Linux the app's socket is not even
found (exit 70).

On Linux the socket must also live where the group can reach it: the default `$XDG_RUNTIME_DIR`
(`/run/user/<uid>`, mode 0700) cannot be traversed by anyone else, so an app that admits a group runs without
`XDG_RUNTIME_DIR` (the socket goes to `/tmp/commandeer-<uid>/`, where `--app-account` looks). `--app-account` lists
only `/tmp/commandeer-<uid of that account>/`, never `XDG_RUNTIME_DIR`: an app whose socket is under
`/run/user/<uid>/commandeer/` (a systemd user service gets `XDG_RUNTIME_DIR` set) is never found by
`-r --app-account`, so such an app must run without `XDG_RUNTIME_DIR` (in a systemd unit,
`UnsetEnvironment=XDG_RUNTIME_DIR`).

## Limits

| `AttachOptions` | Default | When it is broken |
|---|---|---|
| `MaxLineLength` | 64 KiB (65536 bytes, without the newline); 1 byte to 16 MiB | `parseError`, code `Validation`, "The request is longer than 65536 bytes."; the connection closes (`-r` exits 2). The server never reads more than that, and a connection's buffer grows only as bytes arrive. |
| `LineTimeout` | 10 s, from a request's first byte until its line starts running | the connection closes without a reply (`-r`: "The running app closed the connection.", exit 70). It covers a client that stops in the middle of a request and a line that waits too long behind a slow typed command, a blocked UI thread or a line still running in an embedded session (a form's async handler); a line that runs is never cut off. A request sent behind another without waiting for its reply is timed from when the server reads on for it. It also bounds the line's own checks: a check still running when it runs out refuses the line with `Forbidden` "The check for Reindex did not finish within LineTimeout." (exit 1, audited `Refused`) and the connection stays open; the rest of it still bounds the wait for the line's turn. And it bounds the checks a `Help()` or an unknown line's "did you mean" waits for, counted from when that listing starts: a check still running then leaves its request out of the answer. |
| `IdleTimeout` | 10 min without a request | the connection closes quietly; the `-r` prompt reconnects on the next line |

Set them in code only, like the name: `app.EnableAttach(o => o.LineTimeout = TimeSpan.FromSeconds(30))`. A
timeout that is not positive stops the app when it is built (`InvalidOperationException`), and so does a
`MaxLineLength` outside 1 byte to 16 MiB (`ArgumentOutOfRangeException` naming `AttachOptions.MaxLineLength`),
before any `OnStart` action.

## Its name

| | Where |
|---|---|
| Windows | the named pipe `commandeer.<app>.<pid>`, owned by your account, which admits only that account (and the operators group, if set) and denies network logons |
| Linux | the socket `$XDG_RUNTIME_DIR/commandeer/<app>.<pid>.sock` (or `/tmp/commandeer-<uid>/` without that variable), in a folder only you can open (0700), the socket itself 0600; 0750 and 0660 with an operators group. A folder that exists already is never tightened. |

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
  runs waits for it, up to `LineTimeout` ([Limits](#limits)); then it is dropped without running. That holds in
  a session hosted in your own app too, behind a line your code is still running.
* **As its caller.** The line runs only when its caller may run it ([Who may run what](#who-may-run-what)), and
  its handlers get that caller through `ICaller`. The caller flows with the line's async context: a task or
  timer a handler starts keeps seeing it after the line ended (on Windows its identity is released when the
  connection closes, and not before a line still running on it ends, also when the app stops).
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
* **A `token` field** (`{"line":"...","token":"..."}`) is reserved for signed-in callers, which come later: the
  request gets a `parseError` with code `Validation` ("Tokens are not supported yet."), does not run, and the
  connection closes.
* **When the session closes** while a remote line waits for its turn or runs, that client gets no reply (its
  connection closes; `-r` exits 70), and the line is still audited.

## The audit

Every request that comes through the pipe is logged through the app's `ILogger`, refused ones included, before
its reply is sent: add a provider to `app.Logging` (for example `app.Logging.AddConsole()`, see
[Logging](getting-started.md#logging)) to receive it. Without a provider, nothing is written. Lines typed into the
session directly are not audited. A connection that sends nothing (closed when idle) writes no event.

| Field | Value |
|---|---|
| category | `Commandeer.Attach` |
| `Caller` | the caller's name, such as `CONTOSO\alice` or `alice`; none for an anonymous caller |
| `Line` | the line, or the raw request when it was not one (cut to `MaxLineLength` when too long) |
| `RequestType` | the request's type name, such as `ListOrdersQuery`; none when the line became no request |
| `Outcome` | see below |
| `DurationMs` | from the request's first byte to answering it |

| `Outcome` | When |
|---|---|
| `Succeeded` | the line ran and succeeded (a remote `Exit()` too, with request type `ExitCommand`) |
| `Failed` | it ran and failed (a failed result, a parse error of a mapped command), or the session closed or the server stopped while it ran |
| `Unmapped` | it named nothing that is mapped |
| `Anonymous` | the caller could not be identified |
| `Refused` | a caller failing a check (with its request type), not a request, a `token` field, an empty line, or the session closed while the line waited |
| `TooLong` | the request was longer than `MaxLineLength` |
| `TimedOut` | the request did not arrive, or its line did not start, within `LineTimeout` |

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
app -r "Rebuild()" --timeout 300                  # wait up to 5 minutes for each reply (0: no limit)
app -r "Cities()" --app-account weather           # an app under another account (operators group, above)
app -r                                            # a prompt in this window (below)
```

* **Output.** Each reply is printed on stdout as it came: one line of the JSON standard per line, so
  `(app -r "ListOrders(C42)" | ConvertFrom-Json).value` works. `--output json` is accepted and changes nothing.
  The client's own messages go to stderr.
* **Lines and scripts** follow the rules of `-p` ([Runs and scripts](runs-and-scripts.md)): they stop at the
  first failure unless `--continue` is given, blank lines and `#` lines in a script are skipped, and `Exit()`
  ends the run without a failure (the running app keeps running). A script is read whole before the first line
  is sent.
* **`--timeout <seconds>`** bounds the wait for each reply: 60 s by default, `0` for no limit (a value above
  4294967, about 49.7 days, also means no limit). When a reply does not come in time the client writes
  `The running app did not reply within <n> s.` on stderr, closes the connection and exits 70. The running app's
  line goes on (cancelling the handler comes later).
* **Ctrl+C** stops the client: it stops waiting, writes nothing more and exits 130. The line it sent runs on to its
  end in the running app, whose outputs and audit still get its outcome; the lines after it are not sent.
* **Exit codes** are those of `-p`, read from each reply: 0, 1 (failed result), 2 (parse error, an unmapped
  command included), 70 (unexpected), 130 (Ctrl+C, above). And:

| Code | Message on stderr |
|---|---|
| 70 | `No running <app> accepts -r. Start it with attach enabled, or use -p to run the line in a new process.` |
| 64 | `<n> instances of <app> are running (pids: …). Choose one with --pid.` Nothing is sent. |
| 64 | `Cannot read script file <path>: <reason>.` (the file exists but cannot be read) Nothing is sent. |
| 70 | `No <app> with pid <pid> accepts -r.` |
| 70 | `<app> (pid <pid>) is running but did not accept the connection within 5 s. Try again.` (Windows: its pipe is listed, but busy with other clients; on Linux a busy socket is not told apart) |
| 70 | `The running app closed the connection.` (before a line's reply; with `--continue` after a failed line, the run keeps that line's code) |
| 70 | `The running app did not reply within <n> s.` (`--timeout`) |
| 70 | `The attach pipe of <app> (pid <pid>) is not owned by that process; nothing was sent.` |
| 70 | `No running <app> found for this user or for <account> (cannot open /tmp/commandeer-<uid>: <reason>).` (Linux, `--app-account`: that account's folder exists but cannot be listed, and no instance was found) |
| 64 | `Unknown account '<name>' given to --app-account.` (or `given to AttachOptions.AppAccount.`) Nothing is connected. |
| 64 | `'<name>' given to --app-account is not a user or service account.` (or `given to AttachOptions.AppAccount.`; Windows, a group such as `Administrators` or `BUILTIN\Users`) Nothing is listed or connected. |
| 64 | misused switches, nothing connected: one of Commandeer's switches written with `=` (`--timeout=5` gives `--timeout takes its value after a space: write '--timeout 5', not '--timeout=5'.`, `--continue=1` gives `--continue takes no value.`), a bare `-r` next to `-r "line"` or another `-r`, `--continue` with `-r` alone, a missing script, `--script` not straight after `-r`, `-p` with `-r`, `--output` other than `json`, `--pid` without a number, `--timeout` without a whole number of seconds (0 or more), `--app-account` without a name (or with an empty or blank one, `--app-account ""`: `--app-account takes an account name: -r "Command(...)" --app-account <name>.`) |

An empty line (`-r ""`) is sent, and the running app refuses it as a parse error (2).

The switches are read left to right and the first misuse is reported, so `-p "X()" -r "Y()" --output xml` names `-p`
with `-r`, and `-r -r "A()" --output xml` names the bare `-r`. Only your own instances count: on Linux a socket file
left by a process that is gone does not, and on Windows, where pipe names are seen machine-wide, neither does another
user's instance on the same host (its pipe refuses you, so `--pid` naming it gives the 70 message). Before it sends
anything, the client checks that the pipe belongs to the instance it chose: on Windows that the pipe's server process
is that pid and the pipe is owned by your account, on Linux that the socket's peer is that pid and runs as you.
Another user could otherwise create a pipe by your app's name and an ACL open to everyone, and read your lines; then
nothing is sent and the client exits 70 with the message above.

An app without the client line exits 64 on `-r` with a message that names the line to add.

**A WinExe app** (a form, no console) run from a terminal attaches to that terminal's console and prints the
reply there, but only for what it is missing: with its output and errors redirected (`> out.txt 2> err.txt`) it
touches no console, and `-r "line"` and `-r --script` never read the console's input. PowerShell does not wait for
a WinExe app; pipe it to make it wait and set `$LASTEXITCODE`:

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
* **Ctrl+C** ends this client at once with exit code 130, while it waits for a reply or for your next line: there is
  no "press again" as at an app's own prompt. A line it sent runs on in the running app.
* **The instance** is found as for `-r "line"`, before any prompt: the 70 and 64 messages above, `--pid` to choose
  one of several. `--output json` is accepted; `--continue` is misuse (64), there is no first failure to stop at.
* **`--timeout <seconds>`** bounds the wait for each line's reply as with `-r "line"` (60 s by default, `0` for no
  limit); the wait for your next line is not bounded. When a reply does not come in time the prompt writes
  `The running app did not reply within <n> s.`, closes the connection and exits 70.
* **`--app-account <name>`** works as with `-r "line"`: `app -r --app-account weather` opens the prompt on an app
  under that account, and its reconnects trust that account too.
* **When the running app closes the connection** while the prompt waits for a line, the next line opens a new
  connection to the same instance without a message. An exit line then ends the prompt at once with exit code 0:
  no new connection, no message, whether the app is still there or not. When the app is gone by then, or the
  connection closes after a line was sent, the prompt writes `The running app closed the connection.` on stderr
  and exits 70.

A WinExe app reads the prompt's lines from the terminal it attached to, so the terminal must wait for it: if it
does not, the terminal and the prompt both read the same console and take turns at your lines. PowerShell does
not wait for a WinExe app: run it with `| Out-Host`, as in `.\WeatherDesktop.exe -r | Out-Host`. cmd.exe does not
wait for a GUI app either: run it with `start /wait`, as in `start /wait WeatherDesktop.exe -r`.

## Handing `args` to a host builder

An app that passes its `args` to another builder, such as a generic host's `Host.CreateApplicationBuilder` or
ASP.NET's `WebApplication.CreateBuilder`, gives it `CommandeerAttach.WithoutOwnArguments(args)` instead:

```csharp
if (await CommandeerAttach.TryRunClientAsync(args)) return;
var builder = WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args));
```

That builder reads its command line into configuration, and it misreads Commandeer's switches: a line with `=`
(`-p "AddReading(city=Oslo)"`) and `--pid 42`, `--timeout`, `--script` or `--output` become stray keys,
`--continue` takes the next argument as its value (so `--continue --city Oslo` loses `city`), and `-p=A()` stops
the app at startup with a `FormatException`. `WithoutOwnArguments` returns a new array without `-p` (`--process`), `-r`
(`--running`), `--script`, `--continue`, `--output`, `--pid`, `--timeout`, `--app-account`, their values and their
forms written with `=`, and keeps the app's own arguments (`--city=Oslo`, `/region North`, `--urls ...`) in order.
`CommandeerApp.CreateBuilder` already leaves out the same switches, so a console app needs nothing.

These names are reserved for Commandeer: an app's own `--timeout 30` or `--output file` is left out with its value
too, so give the app's settings other names. `-p` and `-r` take the next argument as their line only when it does
not start with `-`, so a line such as `-5` stays in the app's arguments.

## Not yet

* Cancelling the handler: when `-r` gives up (`--timeout`, Ctrl+C), the line still runs to its end in the running
  app.
* Signed-in callers with tokens and `--watch` come later. Generic-host and ASP.NET apps
  (`AddCommandeer(...).AddAttach()`), and the app's authorization policies on their mappings
  (`RequireAuthorization("Ops")`), are in [Generic-host and ASP.NET apps](hosting.md#authorization-policies).

Next: [Hosting the session in your own app](embedding.md).
