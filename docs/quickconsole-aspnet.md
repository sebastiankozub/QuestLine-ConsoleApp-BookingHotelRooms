# QuickConsole in an ASP.NET app: investigation

How an ASP.NET app (and any generic-host app, such as a worker service) uses QuickConsole, which
options were considered, and what must still be checked. The target design is in
[quickconsole-framework-design.md](quickconsole-framework-design.md) (6.10, 6.11); the slices are in the
[implementation plan](quickconsole-implementation-plan.md) (attach track, R slices).

State as of December 2026: investigated on paper; the open points in section 4 are checked by the spike
slice R0 before anything is built.

---

## 1. What the app wants

* Keep its own endpoints, middleware, handlers and mediator. QuickConsole is not its main flow.
* Add a few text commands, mostly queries that investigate the app: configuration as the app sees it,
  what is cached, pending work, a customer's state.
* Run them from a terminal on the server: against the **running instance** (live memory), or, when the
  app is down, in a **new process** with the same configuration.
* Read the results as JSON (scripts, `jq`), or as the app's own text.
* Never start a second web server, and never open a new network port.

## 2. Options considered

| # | Option | Sees live memory | New exposure | Verdict |
|---|---|---|---|---|
| A | **Attach pipe** (`-r`): a hosted service listens on a local named pipe; a thin client sends lines | yes | local only, the app's own account | **chosen**, main mode |
| B | **New process** (`-p`): build the app's services, do not start the host, run the line, exit | no | none | **chosen**, for when the app is down |
| C | HTTP endpoint taking a line (`POST /quickconsole`) | yes | a remote command endpoint: needs authorization, auditing, CSRF care | not in the core; possible add-on later, behind `RequireAuthorization` |
| D | Web terminal page on top of C | yes | as C, plus a UI | later add-on at most |
| E | Each handler as a minimal API endpoint (`MapQuery<T>(...)`) | yes | many endpoints | rejected: makes QuickConsole a web framework (design non-goal) |
| F | Runtime diagnostics channel (EventPipe, `dotnet-counters`) | yes | none | rejected: built for runtime metrics, not typed app commands |

**Recommendation: A and B**, packaged in `Quick.Asp` (design 2.2), with the same `-r`/`-p` vocabulary as
every other QuickConsole app (design D16).

## 3. How A and B fit into ASP.NET

```csharp
if (await QuickAttach.TryRunClientAsync(args)) return;      // -r: connect, print, exit; nothing below runs
var builder = WebApplication.CreateBuilder(QuickAttach.WithoutOwnArguments(args));
builder.Services.AddQuickConsole(typeof(PendingOrdersQuery).Assembly)   // scans only these assemblies
                .AddAttach();                                        // pipe server as a hosted service
var app = builder.Build();
app.MapAttach<PendingOrdersQuery>().RequireAuthorization("Support");  // mapped like an endpoint (design 6.13)
app.MapGet("/orders", ...);                                          // the app's own flow, untouched
await app.RunOrProcessAsync(args);                                   // -p: run here and exit; else app.RunAsync()
```

| Concern | How it is handled |
|---|---|
| Startup cost of `-r` | the client check is the first line of `Program.cs`, so no builder, DI or Kestrel is created |
| `-p` and the host | `builder.Build()` creates services and configuration; the host is not started, so no Kestrel and no hosted services |
| Code before `RunOrProcessAsync` | runs under `-p` too (for example migrations in `Program.cs`); the docs say to keep such code after it or guard it |
| Startup work `-p` needs | hosted services do not run, so work the commands depend on (cache warm-up) is registered as QuickConsole startup work |
| DI scopes | each request gets its own scope from the dispatcher, so scoped services such as a `DbContext` behave as in a web request |
| `HttpContext` | there is none: commands must not depend on `IHttpContextAccessor` |
| Separate from the app's handlers | only the named assemblies are scanned, with QuickConsole's own dispatcher; the app's MediatR or its own handlers are not touched |
| What can run | only the requests the app maps, each with its own authorization, like endpoints; the caller is identified and every attempt audited (design 6.13) |
| Output | JSON over the pipe and for `-p` by default; the app's own formatter if it attaches one |
| Exit codes | 0, 1, 2, 70 from the outcome, the same as for console apps |
| Audit | every line received is logged through the app's `ILogger`, with the client's OS user where the platform gives it |

## 4. Open points (spike R0)

| # | Question | Why it matters | Expected answer, to confirm |
|---|---|---|---|
| 1 | Does ASP.NET's command-line configuration accept `-r "line"` and `-p "line"`? | a parse error or a stray key would break startup | single-dash keys without a switch mapping are ignored, but the safe route is to strip QuickConsole's own arguments before `CreateBuilder` (`WithoutOwnArguments`) |
| 2 | IIS in-process hosting: the app runs as the application pool identity | a `CurrentUserOnly` pipe then rejects an administrator's shell | allow an extra Windows group (for example local Administrators) through a pipe ACL, as an option |
| 3 | Linux and containers | the pipe is a Unix domain socket file | the client runs inside the container (`docker exec`, `kubectl exec`) as the same user; the socket lives in the temp folder |
| 4 | Azure App Service and similar sandboxes | pipes may be blocked between the console and the site process | if blocked, document `-p` only for that platform |
| 5 | Several instances on one machine (several sites, or a web farm node with workers) | the client must pick one | names carry the app name and process id; `--pid` picks one; no cluster-wide fan-out |
| 6 | Graceful shutdown | a line running while the app stops | the hosted service stops accepting lines, cancels running ones with the host's token, and replies "stopping" |
| 7 | Startup order | the pipe should not take lines before the app is ready | the hosted service starts listening after `ApplicationStarted` |

The spike answers each point with a small test or a manual run and records the answers here; slice R4
and the weather web sample (W1–W3) are adjusted to them.

## 5. What it does not do

* No HTTP endpoint and no remote access from another machine (options C and D are add-ons at most).
* No access to a request's `HttpContext` or user: commands run as the app, not as a web user.
* No cluster-wide commands: `-r` reaches one process on one machine.
