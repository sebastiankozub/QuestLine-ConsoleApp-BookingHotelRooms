# Generic-host and ASP.NET apps

A worker service or an ASP.NET app keeps its own container, configuration, hosted services and endpoints. It adds
Commandeer to that container, and then `-p` runs lines with the app's services without starting the app, and `-r`
reaches the running app over its attach pipe. All of this is in the `Commandeer.Asp` package. It adds only
`Microsoft.Extensions.Hosting` and `Microsoft.AspNetCore.Authorization` (a plain package, not the ASP.NET Core
framework), so a worker can use it without ASP.NET Core.

## Turn it on

```csharp
using Commandeer.Asp;
using Commandeer.Cmd;
using Commandeer.Console;

if (await CommandeerAttach.TryRunClientAsync(args)) return;              // -r: thin client, nothing built
var builder = Host.CreateApplicationBuilder(CommandeerAttach.WithoutOwnArguments(args));
builder.Services.AddMyAppServices();
builder.Services.AddCommandeer(typeof(PendingOrdersQuery).Assembly)      // only these assemblies
                .AddAttach();                                            // the pipe as a hosted service

var host = builder.Build();
host.MapAttach<PendingOrdersQuery>();                                    // what -r may reach
await host.RunOrProcessAsync(args);                                      // -p: run here, then exit; else run the host
```

`WebApplication.CreateBuilder(...)` and a `WebApplication` work the same way: the extensions are on
`IServiceCollection` and `IHost`.

* **`WithoutOwnArguments(args)`** gives the builder the app's own arguments only. The host's command-line
  configuration would otherwise read Commandeer's switches as keys of its own (`--pid 42`), let `--continue`
  take the next argument as its value, and fail at startup on `-p=A()`. `--city Oslo` still reaches
  `IConfiguration["city"]`.
* **`AddCommandeer(assemblies)`** registers the requests, handlers and validators found in those assemblies only,
  with Commandeer's own dispatcher, as in [Hosting the session in your own app](embedding.md). Your app's other
  handlers and mediator are not touched. `AddCommandeer(aliases, assemblies)` takes aliases too, as
  `app.Aliases` does for a console app.
* **`AddAttach(o => ...)`** registers the attach pipe as a hosted service and `ICaller`. It takes the same
  `AttachOptions` as `app.EnableAttach(...)`: the app's name, the operators group and the limits. A host without
  `AddAttach()` has no `ICaller`, for `-p` too: a handler that takes one cannot be created and its line gives 70. An
  app that wants `ICaller` but no pipe calls `AddAttach()` and sets `Commandeer:Attach:Enabled = false`.
* **`host.MapAttach<T>()`**, `host.MapAttachQueries()` and `host.MapAttachAll()` choose what the pipe may reach,
  with `.Require(...)` checks, as in [Attaching from another window](attach.md), and the app's authorization
  policies (`.RequireAuthorization("Ops")`, below). Calling them on a host without `AddAttach()` throws.

## `RunOrProcessAsync(args)`

| Command line | What happens | Returns |
|---|---|---|
| `app -p "PendingOrders()"` | the line runs with the host's container and configuration; the host is **not** started | 0, 1, 2 or 70 |
| `app -p --script s.cmdr --continue` | the lines of the file, as in [Runs and scripts](runs-and-scripts.md) | the first failure's code |
| `app -p=X()` | nothing runs; the hint goes to stderr | 64 |
| Ctrl+C during `app -p ...` | the running line's token is cancelled and no further line runs, even with `--continue` | 130 |
| `app` | `host.RunAsync()`: the host runs until it stops (Ctrl+C, `StopApplication()`) | 0, or throws the pipe's `IOException` when it could not listen |

The codes are a console app's (see [Runs and scripts](runs-and-scripts.md)). For `-p` and for misuse,
`RunOrProcessAsync` also sets `Environment.ExitCode`, so a top-level `await host.RunOrProcessAsync(args);` that
returns nothing still exits with the line's code.

What a `-p` run does not start: no hosted service (the attach pipe included), no Kestrel, no
`ApplicationStarted`. Code you put before `RunOrProcessAsync` runs for `-p` too, such as a cache warm-up you
await there. The host is yours: `RunOrProcessAsync` does not dispose it after a `-p` run.

Bad declarations stop the app at once: a mapped type that is not one of the app's commands, or a policy name no
policy is registered under, throws `InvalidOperationException` in `RunOrProcessAsync` before either branch, so `-p`
fails as fast as the host would, and in the pipe's hosted service when the host starts.

## Outputs come from the container

Each `IOutputSink` registered in the container is an output, in the order registered:

```csharp
builder.Services.AddSingleton<IOutputSink>(new TextSink(Console.Out, new MyFormatter()));
```

* In a `-p` run they get every outcome and the exit outcome. With none registered, each outcome is one JSON line on
  stdout and the exit outcome is left out. With `--output json`, a `TextSink` on `Console.Out` is replaced by that
  JSON line and the other outputs still run.
* The attach pipe's lines run in a session of their own, whose outputs are the same registered sinks. With none, the
  reply over the pipe is the only output. When the host stops, that session is disposed: its outputs get no exit
  outcome (unlike a console app at the end of its input).

## The attach pipe in a host

* **It listens once the host has started.** The hosted service waits for `IHostApplicationLifetime.ApplicationStarted`
  before it opens the pipe, so no line is taken while hosted services are still starting.
* **A pipe that cannot open stops the host.** When the pipe exists already or, on Linux, its socket path is too long,
  the `IOException` is logged as an error (category `Commandeer.Attach`) and the hosted service calls
  `StopApplication()`, so the host does not run on without its pipe. `RunOrProcessAsync` then throws that
  `IOException` once the host has stopped, as a console app fails at start; a host run with `RunAsync()` only stops.
  Any other exception that keeps the pipe from listening (for example `UnauthorizedAccessException`) is handled the
  same way.
* **It stops with the host.** When the host stops, a client waiting for a reply sees the connection close without one
  (`-r` gives "The running app closed the connection." and 70). A line already running ends with its caller and is
  audited `Failed`, and a line still waiting for its turn is dropped and audited `Refused`. The host's stop waits for
  the running line up to its shutdown timeout (`HostOptions.ShutdownTimeout`). Then it logs a warning (category
  `Commandeer.Attach`) and returns, so `RunOrProcessAsync` still returns 0; the line goes on until it ends.
* **Configuration switches it off.** `Commandeer:Attach:Enabled = false` in the host's configuration (appsettings,
  environment, command line) leaves the pipe closed and creates no session for it; `-p` still works. Configuration
  never switches it on.
* **Lines run on the thread pool**, one at a time, with the host's root services. The audit goes through the host's
  `ILoggerFactory` (category `Commandeer.Attach`).
* **There is no `HttpContext`** in a handler a line reaches: a line from `-r` or `-p` is not an HTTP request. A
  handler that needs the caller takes `ICaller`, which `AddAttach()` registers.

## Authorization policies

The pipe can be guarded by the same named policies the app's endpoints use. Register them as usual, then name them on
a mapping:

```csharp
// a worker without ASP.NET Core calls AddAuthorizationCore(...) instead
builder.Services.AddAuthorization(o => o.AddPolicy("Ops", p => p.RequireRole("ops")));
builder.Services.AddCommandeer(typeof(ForecastQuery).Assembly).AddAttach();

var app = builder.Build();
app.MapAttach<ForecastQuery>();                                  // open to every identified caller
app.MapAttach<AddReadingCommand>().RequireAuthorization("Ops");  // only callers who pass Ops
await app.RunOrProcessAsync(args);
```

* **The policies are the app's own.** They run through the container's `IAuthorizationService` with the caller's
  `ClaimsPrincipal` (the one `ICaller.Principal` gives a handler). `AddAttach()` calls `AddAuthorizationCore()`, which
  keeps the policies the app registers before or after it.
* **Every policy must pass.** `RequireAuthorization("Ops", "Audit")` needs both, and it combines with `.Require(...)`
  checks on the same mapping and with every other mapping that covers the request. With no name,
  `RequireAuthorization()` runs the default policy: an authenticated caller passes, as in ASP.NET.
* **A caller who fails is refused**, before the request reaches a handler: the reply is `Forbidden` ("Count is not
  allowed for alice."), `-r` exits 1, and the attempt is audited `Refused` with its request type. A policy that throws
  refuses too. A remote `Help()` lists only what the caller passes. The policies are awaited, so a policy handler that
  waits for I/O holds no thread meanwhile.
* **A line's policy still running when `LineTimeout` runs out refuses it**: the line's own policies share its
  `LineTimeout`, counted from the request's first byte, and one not done by then gives `Forbidden` "The check for
  Count did not finish within LineTimeout." (`-r` exits 1, audited `Refused`), not the "not allowed" reply of a
  policy that decided. The connection stays open for the next line, and the policy handler is not cancelled. When the
  host stops while a line waits for its policy, the connection closes without a reply, audited `Refused`.
* **A policy still running after `LineTimeout` leaves its request out** of a remote `Help()` and of an unknown line's
  "did you mean": they wait for the policies of what they list at most `LineTimeout` ([Limits](attach.md#limits)),
  counted from when the listing starts, and answer with what passed by then. The policy handler itself is not
  cancelled. When the host stops while such a listing waits, the connection closes without a reply.
* **An unknown policy name stops the app at startup**: `RunOrProcessAsync` (both branches) and the host's start throw
  `InvalidOperationException` "No authorization policy named 'Nope' is registered
  (MapAttach<CountQuery>().RequireAuthorization)." before any line runs or the pipe listens.
* **Mappings, their `Require(...)` and their `RequireAuthorization` come first**, before `RunOrProcessAsync` (or the
  host's start), since that is when the mappings and the policy names are checked. A later `RequireAuthorization`,
  also one racing the start on another thread, throws `InvalidOperationException` "RequireAuthorization must be
  called before the host runs: its policy names are checked when RunOrProcessAsync or the host's start begins
  (MapAttach<CountQuery>().RequireAuthorization)." and the mapping gains neither the check nor its policy names. A
  later `MapAttach<T>()`, `MapAttachQueries()` or `MapAttachAll()` throws "MapAttach must be called before the host
  runs: the mappings are checked when RunOrProcessAsync or the host's start begins (MapAttach<NoteCommand>())." and
  maps nothing; a later `.Require(...)` throws the same with "Require must be called" and
  "(MapAttach<CountQuery>().Require)", and the mapping gains no check.
* **Only a host's mapping takes it.** A console app's `app.MapAttach<T>()` has no container to hold policies, so
  `RequireAuthorization` throws there; such an app uses `.Require(...)`.
* **`-p` is not checked.** Lines run with `-p` are the app's own run, like a console app's; policies guard the pipe.

## Logging in a `-p` run

The generic host's default console logger writes to stdout. Commandeer itself logs one Information line per request
("CountQuery ended with Succeeded in 2 ms.", see [dispatcher-only.md](dispatcher-only.md)), and a handler that logs
adds its own, so during a `-p` run these lines land between the JSON lines. If a script parses stdout, send the
console logger to stderr:

```csharp
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);   // every level to stderr
```

or in appsettings.json `"Logging": { "Console": { "LogToStandardErrorThreshold": "Trace" } }`. To drop only
Commandeer's per-request lines instead, raise their category:
`"Logging": { "LogLevel": { "Commandeer.Cqrs.LoggingBehavior": "Warning" } }`.

## Not yet

* Signed-in callers with tokens come later; a caller is the operating-system user of the pipe.
* `RunMode` is not registered in a host's container.

Next: [Using the CQRS core without a console](dispatcher-only.md).
