# R9 ASP.NET authorization for attach

Status: done
Plan row: | R9 ASP.NET authorization for attach | In Asp: `MapAttach<T>().RequireAuthorization("Policy")` and `MapWatch<TEvent>().RequireAuthorization(...)` run the app's named policies through `IAuthorizationService` (the `Microsoft.AspNetCore.Authorization` package, no ASP.NET Core framework reference), with the caller's `ClaimsPrincipal` from R8; `MapAttach` is an extension on `IHost`, so it reads the same on a `WebApplication`. Decided before the M4 night run (design D35): `RequireAuthorization(params string[] policyNames)` on `AttachRequestBuilder`, every policy must pass, a refusal is `Forbidden` (exit 1, audited `Refused`); `AddAttach()` calls `AddAuthorizationCore()`; an unknown policy name throws `InvalidOperationException` "No authorization policy named '<name>' is registered (MapAttach<<Type>>().RequireAuthorization)." in `RunOrProcessAsync` (both branches) and before the attach service listens; package `Microsoft.AspNetCore.Authorization` 8.0.0. `MapWatch<TEvent>().RequireAuthorization(...)` moves to R7. | S | R8, R4 | tests on a generic host: a policy allows and refuses; the same named policy guards an endpoint and an attach request; the weather web sample (W1) maps `Forecast` openly and `AddReading` behind an `Ops` policy; two policies must both pass; an unknown policy fails `-p` and the host's start with that message. |

## Goal

A generic-host or ASP.NET app guards what its attach pipe reaches with the same named authorization policies its
endpoints use: `host.MapAttach<T>().RequireAuthorization("Ops")`, so a caller who fails a policy gets `Forbidden` and
is audited as refused, and a policy name nobody registered stops the app at startup.

## Out of scope

- `MapWatch<TEvent>().RequireAuthorization(...)`: R7 (M9), with events (C6), design D35.
- The weather web sample and its `Ops` policy on `AddReading`: W1 builds the sample (see Notes); a real HTTP endpoint
  and an attach request behind one policy in a running web app: W1 and W3.
- Signed-in callers with tokens (`-r --login`, `COMMANDEER_TOKEN`, `Microsoft.IdentityModel`): R10.
- `-r` against an app under another account: R11.
- `RequireAuthorization` on a console or desktop app's mapping (`CommandeerApp.MapAttach<T>()`): such an app has
  `.Require(...)`; the Asp extension refuses those mappings (row 9).
- An HTTP endpoint taking lines (ASP.NET doc, option C): not planned in the core.

## Segment and rules

Segment: Asp (`Commandeer.Asp`), with an internal addition to Cmd's `AttachRequestBuilder`. Cqrs, Abstractions and
Console are untouched.

- Asp references Cmd and below only (architecture test row unchanged); the new package is
  `Microsoft.AspNetCore.Authorization` 8.0.0, no `FrameworkReference` to `Microsoft.AspNetCore.App` (D35).
- Bad declarations fail at startup, not when typed: an unknown policy name throws in `RunOrProcessAsync` before either
  branch and in the hosted service's `StartAsync`, before the pipe listens.
- Authorization happens before the request is dispatched; handlers are unchanged (design 6.13).
- A refusal is D32's: code `Forbidden`, kind result, exit 1, one audit event with `Outcome = Refused` and the request
  type; a remote `Help()` lists only what the caller passes (D31, D34).
- A check that throws refuses (as `Require`'s, R8).
- The framework writes nothing to the console itself; framework tests do not reference `samples/`.
- Every M4 test runs on both CI jobs and in `nightctl gate -Linux` (D35); no row here is platform-specific.

## Examples

Tests are in `Commandeer.Asp.Tests`, new class `HostAuthorizationTests`, over the real pipe of the test process (the
caller is the test user) as `HostedAttachTests` does, or with `AttachSetup.ReadCaller` replaced where a row needs a
principal with or without a given role.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a host with policy `Ops` (`RequireAssertion`: authenticated) via `AddAuthorization`, `MapAttach<CountQuery>().RequireAuthorization("Ops")`, started | `-r "Count()" --pid <self>` | 0, the value on stdout, one audit event `Succeeded` | `HostAuthorizationTests.Policy_that_passes_lets_the_line_run` | [x] |
| 2 | as 1, but `Ops` is `RequireRole("<a role nobody has>")` | `-r "Count()"` | 1, stdout's JSON has code `Forbidden` and "Count is not allowed for <caller>.", the handler did not run, one audit event `Refused` with `RequestType` `CountQuery` | `HostAuthorizationTests.Policy_that_fails_refuses_with_forbidden` | [x] |
| 3 | `RequireAuthorization("Ops", "Audit")`, `Ops` passes; `Audit` fails, then (second host) passes; a third mapping with `.Require(_ => false).RequireAuthorization("Ops")` | `-r "Count()"` against each | refused with `Forbidden`/1 when either policy or the `Require` check fails; 0 when all pass | `HostAuthorizationTests.Every_policy_and_check_must_pass` | [x] |
| 4 | policy `Ops` = `RequireRole("ops")` registered once; two callers given through `ReadCaller`, one with role `ops`, one without | the app's own code calls `IAuthorizationService.AuthorizeAsync(principal, "Ops")` (as an endpoint's authorization does), and each caller sends `Count()` | the same verdict both ways: the `ops` caller passes both and gets 0, the other fails both and gets `Forbidden`/1 | `HostAuthorizationTests.Same_policy_guards_app_code_and_attach` | [x] |
| 5 | `MapAttach<CountQuery>()` open and another mapped request behind a failing policy | remote `Help()` | lists `Count` (and `Help`, `Exit`), not the guarded one; the guarded one sent by name is refused with `Forbidden`, not "unknown" | `HostAuthorizationTests.Help_lists_only_what_the_caller_passes` | [x] |
| 6 | policy `Boom` whose requirement handler throws | `-r "Count()"` | refused with `Forbidden`/1, audited `Refused`; the host keeps running and a following open line succeeds | `HostAuthorizationTests.Policy_that_throws_refuses` | [x] |
| 7 | `MapAttach<CountQuery>().RequireAuthorization("Nope")`, no `Nope` registered | `RunOrProcessAsync(["-p", "Count()"])`; `RunOrProcessAsync([])`; `host.StartAsync()` | each throws `InvalidOperationException` "No authorization policy named 'Nope' is registered (MapAttach<CountQuery>().RequireAuthorization)."; no line ran, no hosted service started for the first two, no pipe exists | `HostAuthorizationTests.Unknown_policy_fails_p_run_and_start` | [x] |
| 8 | `MapAttachQueries().RequireAuthorization("Nope")`; `MapAttachAll().RequireAuthorization("Nope")` | `RunOrProcessAsync(["-p", "Count()"])` | the message names the mapping: "(MapAttachQueries().RequireAuthorization)", "(MapAttachAll().RequireAuthorization)" | `HostAuthorizationTests.Unknown_policy_names_its_mapping` | [x] |
| 9 | `AddAttach()` only (no `AddAuthorization`), and a second host with `AddAuthorization(o => o.AddPolicy("Ops", ...))` before `AddAttach()` | resolve `IAuthorizationService`; `RequireAuthorization()` with no name; with a null or blank name; on a builder from `CommandeerApp.MapAttach<T>()` | the service resolves on both hosts and the second keeps `Ops`; no name means the default policy (an authenticated caller passes, as ASP.NET's `RequireAuthorization()`); a null or blank name throws `ArgumentException`; a console app's mapping throws `InvalidOperationException` saying `RequireAuthorization` needs a host mapping (`AddAttach()`, `host.MapAttach<T>()`) and that `.Require(...)` is the console app's way | `HostAuthorizationTests.Declarations_at_the_call` | [x] |
| 10 | by hand | read `Commandeer.Asp.csproj` and `dotnet list Commandeer.Asp package` | `Microsoft.AspNetCore.Authorization` 8.0.0 added, no `FrameworkReference`; the architecture test still green | (by hand) | [x] |

## Approach

1. `Commandeer.Asp/Commandeer.Asp.csproj`: add `Microsoft.AspNetCore.Authorization` 8.0.0.
2. `Commandeer.Cmd/AttachRequestBuilder.cs`: internal, init-only `Services` (`IServiceProvider?`, the host's root
   services) and `Declaration` (`"MapAttach<CountQuery>()"`, `"MapAttachQueries()"`, `"MapAttachAll()"`), set by Asp's
   map methods; null for a console app's mapping. Public surface unchanged.
3. `Commandeer.Asp/CommandeerHostExtensions.cs`: the three `MapAttach*` set `Services` and `Declaration`; a policy check
   (`AttachPolicies.CheckAsync`) runs in `RunOrProcessAsync` right after `setup.Check(commands)`, before either branch.
4. New `Commandeer.Asp/AttachPolicies.cs` (internal sealed, a singleton registered by `AddAttach()`): records each
   mapping's declaration and policy names; `CheckAsync` asks `IAuthorizationPolicyProvider.GetPolicyAsync` for each
   name and throws the D35 message for the first unknown one.
5. New `Commandeer.Asp/AttachAuthorizationExtensions.cs` (public static): `RequireAuthorization(this
   AttachRequestBuilder builder, params string[] policyNames)`. Validates the names and that the builder has
   `Services`, records the names in `AttachPolicies`, and adds one `Require` check that runs
   `IAuthorizationService.AuthorizeAsync(principal, resource: null, policyName)` for each name (no names: the default
   policy from the provider) and passes only when all succeed. Builder chaining returns the same builder.
6. `Commandeer.Asp/AttachServiceCollectionExtensions.cs`: `AddAttach()` calls `services.AddAuthorizationCore()` and
   registers `AttachPolicies`.
7. `Commandeer.Asp/AttachHostedService.cs`: `StartAsync` runs the policy check after `setup.Check(commands)`, before
   registering on `ApplicationStarted` (it becomes `async`).
8. Tests: `Commandeer.Asp.Tests/HostAuthorizationTests.cs`; `HostTestApp.Build` gains a way to add authorization and a
   second mapped request if rows 3 and 5 need one (a `public` request type only if the host test app's commands need
   it; lessons, "Test assemblies are scanned as apps").
9. Nothing is deleted. Remove the "come later" lines about `RequireAuthorization` in the user guide (Docs).

## Docs

- `docs/user-guide/hosting.md`: a section "Authorization policies" (`AddAuthorization` + `RequireAuthorization`,
  every policy must pass, `Forbidden`/1 and the `Refused` audit, the startup failure for an unknown name, no names = the
  default policy, combined with `.Require(...)`); drop lines 111-112's "come later".
- `docs/user-guide/attach.md` line 362: policies are no longer "later"; point to hosting.md.
- `docs/user-guide/security.md`: the guarantees table gets the policy rows with their tests.
- `Commandeer.Console/README.md` line 49: Asp's row says R9 is in.
- Design doc: 6.13 "Packages" already says Asp adds `RequireAuthorization`; add to D35's R9 the overnight decisions
  below once confirmed (slice-close).
- `docs/commandeer-aspnet.md`: unchanged (line 46 already shows the call).
- `docs/commandeer-cqrs.md`: unchanged.

## Manual check

- Smoke script (plan section 8): unchanged output, run through `SmokeScriptTests` in `dotnet test`.
- `pwsh scripts/night/nightctl.ps1 gate -Linux`: every row above runs in WSL too.
- Row 10 by hand.

## Notes

- Decided overnight: the "done when" point "the weather web sample (W1) maps `Forecast` openly and `AddReading` behind
  an `Ops` policy" is checked in W1, which builds the sample after R9 (plan section 4 order: R9, R11, W1), because
  D35 already gives W1 the `Ops` policy (`RequireRole(WeatherOptions.OpsRole)`) and MVP samples 4 maps
  `AddReadingCommand` with `RequireAuthorization("Ops")`. slice-close adds the point to W1's "done when".
- Decided overnight: "the same named policy guards an endpoint and an attach request" is tested on a generic host as
  the app's own `IAuthorizationService.AuthorizeAsync(principal, "Ops")` (what endpoint authorization calls) and an
  attach line giving the same verdict for the same principals (row 4), because the tests run without the ASP.NET Core
  framework (D35: no framework reference); the real endpoint is W1's and W3's.
- Decided overnight: for `MapAttachQueries()` and `MapAttachAll()` the D35 message names the mapping as
  "(MapAttachQueries().RequireAuthorization)" and "(MapAttachAll().RequireAuthorization)", and `<Type>` is the type's
  C# name without namespace (`MapAttach<CountQuery>()`), because D35 gives the message for `MapAttach<T>` only and the
  message should name what the app wrote.
- Decided overnight: `RequireAuthorization()` with no name runs the default policy (an authenticated caller), as
  ASP.NET's `RouteHandlerBuilder.RequireAuthorization()` does, because D32 models `AttachRequestBuilder` on
  `RouteHandlerBuilder`; a null or blank name throws `ArgumentException` at the call (a bad declaration).
- Decided overnight: `RequireAuthorization` on a console app's mapping throws `InvalidOperationException` at the call,
  because the plan row puts it in Asp for hosts (`MapAttach` on `IHost`) and a console app has no container policies
  are registered in; `.Require(...)` stays the console app's way.
- Decided overnight: the policy check runs inside `Require`'s synchronous check by waiting on `AuthorizeAsync`, because
  `Require` takes a `Func<ClaimsPrincipal, bool>` (D32, public in Cmd, unchanged here) and a host's lines run on the
  pool with no `SynchronizationContext` (`HostedSession` with `Context: null`), so the wait cannot deadlock. A policy
  that throws refuses, as a throwing `Require` check does.
- Decided overnight: the tests register policies with `AddAuthorizationCore(o => o.AddPolicy(...))`, not
  `AddAuthorization(...)`, because `AddAuthorization` lives in the ASP.NET Core framework's
  `Microsoft.AspNetCore.Authorization.Policy`, which D35 keeps out of Asp and its tests;
  `Microsoft.AspNetCore.Authorization` 8.0.0 has only `AddAuthorizationCore`, which ASP.NET's `AddAuthorization` calls.
  hosting.md shows `AddAuthorization` for a web app and names `AddAuthorizationCore` for a worker.
- Example list approved overnight (night run, `.claude/autonomous.md`).
- Gate fix (outside the slice's rows): `CommandSessionTests.WaitingLines_CancelOrClosed` failed once in WSL because
  `SemaphoreSlim.WaitAsync(token)` removes a cancelled waiter only after a hop to the thread pool, so a `Release()` in
  between handed the gate to the cancelled `Note(a)` and it ran. `CommandSession.ExecuteAsync` now checks both tokens
  once it holds the gate and lets the line go without running, as its docs already promise.
- Decided overnight: `-p` lines are not checked against `RequireAuthorization` (as with `.Require(...)`, only remote
  lines are; D32 gives `-p` lines the process's own user), and hosting.md says so, because policies guard the pipe
  like an endpoint and `-p` runs as whoever can already start the app. Recorded in D35 at the close.
- Review notes for the owner (night run, still true at the close; filed as F20 unless said otherwise):
  - A `RequireAuthorization` call made after `RunOrProcessAsync` or `StartAsync` has already run
    `AttachPolicies.CheckAsync` is never checked at startup: an unknown name then only shows per line (the policy
    lookup throws, the check refuses with `Forbidden`) and nothing names the bad declaration. Lock `AttachPolicies`
    after its first check and throw on a later `Add`, or document that mappings come before the run.
  - `RequireAuthorization`'s check blocks on `AuthorizeAsync` (`GetAwaiter().GetResult()`), safe while host lines
    run with no `SynchronizationContext`; a remote `Help()` runs every mapping's policies synchronously on the
    listener's line, so slow I/O-bound policy handlers could starve the pool. An internal async check on
    `AttachRequestBuilder` would remove the sync-over-async.
  - `CommandeerHostExtensions.CSharpName` gives only the inner name of a nested type (`Outer.Inner` shows as
    `Inner`) and does not handle a nested generic's arguments; only the error message's wording is affected.
  - Row 9's default-policy test replaces `ReadCaller` with a synthetic authenticated principal, so no test shows that
    the real pipe principal (`WindowsPrincipal`, or the Linux identity with its `AuthenticationType`) passes the
    default policy; row 1 covers it indirectly over the real pipe.
  - Row 7 checks "no pipe exists" once after all three cases and "no hosted service started" only for
    `RunOrProcessAsync([])`; enough, because the `-p` branch never starts hosted services (no follow-up).
  - security.md's guarantees table said each guarantee is a test in `Commandeer.Cmd.Tests` while the policy rows
    name `HostAuthorizationTests` in `Commandeer.Asp.Tests`: the intro now names both (fixed at the close).
  - `Commandeer.Console/Core/CommandSession.cs` changed outside the slice's segment (the gate fix above); the
    commit message says so.
