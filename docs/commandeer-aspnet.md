# Commandeer in an ASP.NET app: investigation

How an ASP.NET app (and any generic-host app, such as a worker service) uses Commandeer, which
options were considered, and what must still be checked. The target design is in
[commandeer-framework-design.md](commandeer-framework-design.md) (6.10, 6.11); the slices are in the
[implementation plan](commandeer-implementation-plan.md) (attach track, R slices).

State as of December 2026: the spike slice R0 answered the open points in section 4 on 2026-12-14, except points
2-4, which are open manual checks for the owner (below); R4 answered points 6 and 7 with its tests and hosts `-p`
and the attach pipe in any generic host (`Commandeer.Asp`).

---

## 1. What the app wants

* Keep its own endpoints, middleware, handlers and mediator. Commandeer is not its main flow.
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
| C | HTTP endpoint taking a line (`POST /commandeer`) | yes | a remote command endpoint: needs authorization, auditing, CSRF care | not in the core; possible add-on later, behind `RequireAuthorization` |
| D | Web terminal page on top of C | yes | as C, plus a UI | later add-on at most |
| E | Each handler as a minimal API endpoint (`MapQuery<T>(...)`) | yes | many endpoints | rejected: makes Commandeer a web framework (design non-goal) |
| F | Runtime diagnostics channel (EventPipe, `dotnet-counters`) | yes | none | rejected: built for runtime metrics, not typed app commands |

**Recommendation: A and B**, packaged in `Commandeer.Asp` (design 2.2), with the same `-r`/`-p` vocabulary as
every other Commandeer app (design D16).

## 3. How A and B fit into ASP.NET

```csharp
if (await CommandeerAttach.TryRunClientAsync(args)) return;      // -r: connect, print, exit; nothing below runs
var builder = WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args));
builder.Services.AddCommandeer(typeof(PendingOrdersQuery).Assembly)   // scans only these assemblies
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
| Startup work `-p` needs | hosted services do not run, so work the commands depend on (cache warm-up) is registered as Commandeer startup work |
| DI scopes | each request gets its own scope from the dispatcher, so scoped services such as a `DbContext` behave as in a web request |
| `HttpContext` | there is none: commands must not depend on `IHttpContextAccessor` |
| Separate from the app's handlers | only the named assemblies are scanned, with Commandeer's own dispatcher; the app's MediatR or its own handlers are not touched |
| What can run | only the requests the app maps, each with its own authorization, like endpoints; the caller is identified and every attempt audited (design 6.13) |
| Output | JSON over the pipe and for `-p` by default; the app's own formatter if it attaches one |
| Exit codes | 0, 1, 2, 70 from the outcome, the same as for console apps |
| Audit | every line received is logged through the app's `ILogger`, with the client's OS user where the platform gives it |

## 4. Open points (spike R0)

| # | Question | Why it matters | Answer |
|---|---|---|---|
| 1 | Does ASP.NET's command-line configuration accept `-r "line"` and `-p "line"`? | a parse error or a stray key would break startup | **Answered (R0), not safely.** The provider `CreateBuilder(args)` adds (no switch mappings) skips `-r`, `-p` and a line without `=`, but a line with `=` becomes a stray key (`AddReading(city` = `Oslo)`), `--pid`, `--timeout`, `--script` and `--output` become stray keys, `--continue` takes the next argument as its value (so `--continue --city Oslo` loses the app's `city`), and `-p=A()` throws `FormatException` at startup. So the app passes `CommandeerAttach.WithoutOwnArguments(args)` to `CreateBuilder` (section 3): it leaves out Commandeer's switches, their values and their forms with `=`, keeps the app's own (`--city=Oslo`, `/region North`) and returns a new array. Tests: `CommandLineConfigurationTests` in `Commandeer.Cmd.Tests`. |
| 2 | IIS in-process hosting: the app runs as the application pool identity | a `CurrentUserOnly` pipe then rejects an administrator's shell | **Open manual check (owner).** Expected: the server admits `AttachOptions.OperatorsGroup` (R1, D30), and the client, which trusts only a pipe of its own account (R8), trusts the pool's with `--app-account "IIS AppPool\<pool>"` (R11, in; tested on Linux with a real second account). |
| 3 | Linux and containers | the pipe is a Unix domain socket file | **Open manual check (owner).** Expected: the client runs inside the container (`docker exec`, `kubectl exec`) as the app's user and finds the socket under `$XDG_RUNTIME_DIR/commandeer/` or `/tmp/commandeer-<uid>/` (D30). |
| 4 | Azure App Service and similar sandboxes | pipes may be blocked between the console and the site process | **Open manual check (owner).** Expected: unknown; until it is checked, the docs say `-p` only for App Service. |
| 5 | Several instances on one machine (several sites, or a web farm node with workers) | the client must pick one | **Answered (R2, F17).** Names carry the app name and process id; without `--pid` several instances give 64, `--pid` of an instance that is not listening gives 70, and `--pid` picks one of two running consoles; no cluster-wide fan-out. Tests: `AttachClientTests.Several_instances_need_pid`, `AttachClientTests.Pid_not_listening_gives_70`, `TwoProcessTests.Pid_chooses_between_two_running_consoles`. |
| 6 | Graceful shutdown | a line running while the app stops | **Answered (R4), as F18 (D34).** The hosted service stops the same attach server: a connection open when it stops is closed at once without a reply (no "stopping" reply, the client gives 70); a line already started keeps its caller's identity until it ends and is audited `Failed`, a waiting one is dropped and audited `Refused`; the host's stop waits for the running line up to its shutdown timeout, then logs a warning (category `Commandeer.Attach`) and returns without an exception, so `RunOrProcessAsync` returns 0 while the line goes on until it ends (F19). Tests: `HostedAttachTests.Line_running_while_the_host_stops_follows_F18`, `Line_outliving_the_shutdown_timeout_does_not_fail_the_stop` and `Run_returns_0_when_a_line_outlives_the_shutdown_timeout` in `Commandeer.Asp.Tests`. |
| 7 | Startup order | the pipe should not take lines before the app is ready | **Answered (R4).** The hosted service checks the mapping in its `StartAsync` and opens the pipe on `ApplicationStarted`, so while another hosted service is still starting no pipe exists and `-r` gives 70. Test: `HostedAttachTests.Pipe_takes_no_line_before_application_started`. |

### Open manual checks (owner)

* **Point 2, IIS:** run the app in-process under an application pool identity with `AttachOptions.OperatorsGroup`
  set; with R11 in, run `app -r "Cities()" --app-account "IIS AppPool\<pool>"` from a shell whose user is in that
  group. Expected: the reply, and exit code 0; without `--app-account`, "... is not owned by that process; nothing
  was sent." and 70.
* **Point 3, containers:** `docker exec <container> <app> -r "Cities()"` as the app's user. Expected: it reaches the
  running instance; the socket is under `$XDG_RUNTIME_DIR/commandeer/` or `/tmp/commandeer-<uid>/`.
* **Point 4, Azure App Service:** run `<app> -r "Cities()"` from the Kudu console. If it does not reach the site
  process, the docs keep saying `-p` only for App Service.

Slice R4 built on these answers and answered points 6 and 7 with its tests (state: `Commandeer.Asp` hosts `-p` and
the attach pipe in any generic host); the weather web sample follows them: `samples/Weather/WeatherWeb` (W1, its
`Program.cs` and the "The web app" section of `samples/Weather/README.md`), with its chart page (done, W2) and its process
tests (done, W3): `WeatherWebProcessTests` starts the built app on a free port and drives it with `-r` (always with
`--pid`) and `-p` from a second process, on both CI jobs.

## 5. What it does not do

* No HTTP endpoint and no remote access from another machine (options C and D are add-ons at most).
* No access to a request's `HttpContext` or user: commands run as the app, not as a web user.
* No cluster-wide commands: `-r` reaches one process on one machine.
