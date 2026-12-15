# F20 Authorization review leftovers

Status: done
Plan row: | F20 Authorization review leftovers | Findings from the R9 review (2026-12-15), in Asp. `AttachPolicies.CheckAsync` runs once, in `RunOrProcessAsync` and in the hosted service's `StartAsync`: a `RequireAuthorization` call made after that (a mapping declared once the host runs) is never checked, so an unknown policy name shows only per line, as `Forbidden` from a policy lookup that throws, and nothing names the bad declaration; lock `AttachPolicies` after its first check and throw on a later `Add`, or document that mappings come before the run. `RequireAuthorization`'s check blocks on `AuthorizeAsync` with `GetAwaiter().GetResult()`, safe only while host lines run with no `SynchronizationContext`, and a remote `Help()` runs every mapping's policies synchronously on the listener's line, so slow I/O-bound policy handlers can starve the pool: add an internal async check to `AttachRequestBuilder` and await it. `CommandeerHostExtensions.CSharpName` names a nested type by its inner name only (`Outer.Inner` as `Inner`) and ignores a nested generic's arguments, so the startup message can name the mapping wrongly. `HostAuthorizationTests.Declarations_at_the_call` checks the default policy with a synthetic principal from `ReadCaller`: add a test that the real pipe principal (Windows `WindowsPrincipal`, Linux identity with its `AuthenticationType`) passes the default policy. | S | R9 | tests: a `RequireAuthorization` after the startup check fails as decided (or the docs say mappings come first); a slow async policy handler does not block a pool thread for a remote `Help()`; a nested and a nested generic request type are named as written in C#; the real pipe caller passes `RequireAuthorization()` with no name. |

## Goal

A generic-host or ASP.NET app whose attach mappings use `RequireAuthorization` learns at the call when it names a
policy too late to be checked, its policies run asynchronously on remote lines and `Help()` without holding a pool
thread, and the startup message names a nested or nested generic request type as the app wrote it.

## Out of scope

- A `MapAttach<T>()` or `.Require(...)` call made after the host started (it is not seen by the running pipe's map, or
  races with lines): not planned; F20 is about `RequireAuthorization` only. Noted for the review.
- Cmd's own "not a command" message (`AttachMap.Create`, `MapAttach<{unknown.Name}>()`) for nested types: not
  planned; only Asp's `CSharpName` is in the row.
- C# keyword aliases in generic arguments (`Page<int>` stays `Page<Int32>`, as today): see Notes.
- Cancelling a running policy check when the line times out or the server stops: the check runs before the line's
  turn, as `Require(...)`'s does today; no change.
- `MapWatch<TEvent>().RequireAuthorization(...)`: R7. Tokens: R10. `--app-account`: R11.

## Segment and rules

Segment: Asp (`Commandeer.Asp`), with internal changes in Cmd (`AttachRequestBuilder`, `AttachMap`,
`AttachServer`). Cqrs, Abstractions and Console are untouched; no public API changes.

- Asp references Cmd and below only (architecture rows unchanged); no new package (D35).
- Bad declarations fail at startup, not when typed: a `RequireAuthorization` the startup check can no longer see
  fails at the call, naming its mapping.
- Authorization happens before the request is dispatched; a refusal stays D32's `Forbidden` (exit 1, audited
  `Refused`); a check that throws, or whose task faults, refuses (R8, R9).
- Checks run for each line, never cached (D34); `Help()` and "did you mean" evaluate the checks of what they list.
- The framework writes nothing to the console itself; framework tests do not reference `samples/`.
- Every M4 test runs on both CI jobs and in `nightctl gate -Linux` (D35); row 7 runs on both with the platform's
  real principal.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a host with `MapAttach<CountQuery>()`, started (`StartAsync`) | the app calls `RequireAuthorization("Ops")` on that mapping | `InvalidOperationException` "RequireAuthorization must be called before the host runs: its policy names are checked when RunOrProcessAsync or the host's start begins (MapAttach<CountQuery>().RequireAuthorization)."; the mapping gains no check: a remote `Count()` still exits 0 | `HostAuthorizationTests.Late_policy_fails_at_the_call` | [x] |
| 2 | a host with `MapAttachQueries()`, after a `-p "Count()"` run of `RunOrProcessAsync` | the app calls `RequireAuthorization()` (no name) on that mapping | the same exception, naming `(MapAttachQueries().RequireAuthorization)`; the run itself returned 0 | `HostAuthorizationTests.Late_policy_after_p_fails_at_the_call` | [x] |
| 3 | a host whose mappings call `RequireAuthorization("Ops")` before the run (the registered policy) | `RunOrProcessAsync` runs, which checks the policies, then the hosted service's start checks them again | both checks pass and the host runs: the lock refuses new names, not a second check (existing tests stay green) | `HostAuthorizationTests.Policy_that_passes_lets_the_line_run` (unchanged) | [x] |
| 4 | a host with `MapAttach<CountQuery>().RequireAuthorization("Slow")`, whose handler awaits a gate the test holds | the pipe's map is asked what the caller may run (`AttachMap.ForAsync`, the remote `Help()` path) and whether it may run `Count` (`AdmitsAsync`, the line path) | each call returns an incomplete task to the calling thread without blocking it; once the gate opens, `Help` lists `Count` and `AdmitsAsync` is true | `HostAuthorizationTests.Slow_policy_does_not_block_the_caller` | [x] |
| 5 | the same slow policy over the real pipe, the handler finishing after an `await Task.Delay` | a remote `Help()` and a remote `Count()` | `Help()` lists `Count`, `Count()` exits 0: the awaited check gives the same verdicts | `HostAuthorizationTests.Slow_policy_over_the_pipe` | [x] |
| 6 | a console app's mapping with `Require(...)` checks, and a builder with an internal async check whose task faults | a remote line of a type it covers | a sync check keeps its order and verdict; a faulted (or synchronously throwing) async check refuses with `Forbidden`, audited `Refused` | `AttachSecurityTests.Async_check_that_faults_refuses` | [x] |
| 7 | a host with `MapAttach<CountQuery>().RequireAuthorization()` and `ReadCaller` left as is (the real pipe principal: Windows `WindowsPrincipal`, Linux `UnixPeer` identity) | the test user runs `-r "Count()" --pid <own pid>` | exit 0: the real caller is authenticated and passes the default policy | `HostAuthorizationTests.Real_pipe_caller_passes_the_default_policy` | [x] |
| 8 | private test types `Outer.Inner`, `Outer.Inner<Order>`, `Outer<Order>.Inner`, `Page<Outer.Inner>` | `CommandeerHostExtensions.CSharpName` names them (internal, read by the startup message) | `Outer.Inner`, `Outer.Inner<Order>`, `Outer<Order>.Inner`, `Page<Outer.Inner>`; a plain `CountQuery` stays `CountQuery` | `HostAuthorizationTests.Nested_types_are_named_as_written` | [x] |
| 9 | docs | read `docs/user-guide/hosting.md`, "Authorization policies" | a bullet says mappings and their `RequireAuthorization` come before `RunOrProcessAsync` (or the host's start), and a later call throws | by hand | [x] |

## Approach

1. `Commandeer.Asp/AttachPolicies.cs`: a `_checked` flag set under the lock when `CheckAsync` takes its snapshot;
   `Add` throws the row 1 message (with the declaration) once it is set. The flag is set also when nothing is
   required yet (row 2's mapping had no policy before the run). Docs on both.
2. `Commandeer.Asp/AttachAuthorizationExtensions.cs`: `RequireAuthorization` records the names first (so a late call
   throws before any check is added), then adds an async check (`PassesAsync`) through the new internal
   `AttachRequestBuilder.RequireAsync`; delete the blocking `Passes` and its "cannot deadlock" comment.
3. `Commandeer.Cmd/AttachRequestBuilder.cs`: checks held as `Func<ClaimsPrincipal, Task<bool>>`; public `Require`
   wraps the sync check; internal `RequireAsync(Func<ClaimsPrincipal, Task<bool>>)`; `Admits` becomes
   `AdmitsAsync`, in order, a throw or a faulted task refusing. Remove `Checks` if nothing reads it.
4. `Commandeer.Cmd/Attach/AttachMap.cs`: `Admits` and `For` become `AdmitsAsync` and `ForAsync`, awaiting each
   covering mapping in turn.
5. `Commandeer.Cmd/Attach/AttachServer.cs`: await `ForAsync` and `AdmitsAsync` (the unknown-command branch, the line
   check, the `Help` reply).
6. `Commandeer.Asp/CommandeerHostExtensions.cs`: `CSharpName` internal, walking `DeclaringType` and splitting the
   generic arguments by each level's own arity (a nested type of a generic type has no backtick of its own).
7. Tests: rows 1, 2, 4, 5, 7, 8 in `Commandeer.Asp.Tests/HostAuthorizationTests.cs` (a slow-policy handler class
   there, private nested test types for row 8); row 6 in `Commandeer.Cmd.Tests/AttachSecurityTests.cs`.
8. `docs/user-guide/hosting.md`, section "Authorization policies": row 9's bullet.

Nothing is deleted besides `Passes` and, if unused, `AttachRequestBuilder.Checks`.

## Docs

- `docs/user-guide/hosting.md`: row 9.
- `docs/commandeer-framework-design.md`: D35's "(F20 makes it async)" becomes the settled wording (the check awaits
  `AuthorizeAsync`), and the status line's Asp entry gains F20's leftovers (at close).
- `Commandeer.Console/README.md`: status line, at close.
- `docs/commandeer-aspnet.md`: no change expected.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate -Linux`: rows 5 and 7 run with the WSL account's real `UnixPeer` principal.
- The smoke script (plan section 8) is unchanged: `SmokeScriptTests` runs it in the gate; the BookingApp does not use
  Asp.

## Notes

- Decided overnight: lock `AttachPolicies` after its first check and throw on a later `Add` (and say in hosting.md
  that mappings come first), rather than documenting only, because the slice rule "bad declarations fail at startup,
  not when typed" asks for a failure that names the declaration, and a late name can only be named at the call.
- Decided overnight: the late-call message is "RequireAuthorization must be called before the host runs: its policy
  names are checked when RunOrProcessAsync or the host's start begins (<declaration>.RequireAuthorization).", because
  D35 gives the `(<declaration>.RequireAuthorization)` suffix for policy messages and no wording for this case; a
  message is not a public API name.
- Decided overnight: the async check is an internal `RequireAsync` on `AttachRequestBuilder` with `AdmitsAsync`,
  `AttachMap.AdmitsAsync` and `ForAsync`, because the plan row asks for "an internal async check ... and await it"
  and D35 says "F20 makes it async"; the public `Require(Func<ClaimsPrincipal, bool>)` is unchanged.
- Decided overnight: row 4 shows "does not block" as the call returning an incomplete task to its caller while the
  policy waits, because a blocking `GetResult` would hold the calling thread until the gate opens; a test with
  `[CancelAfter]` or `WaitAsync(Wait.Patience)` keeps a regression from hanging the run.
- Decided overnight: generic arguments keep their type names (`Int32`, not `int`), as `CSharpName` does today, because
  the row names nesting only.
- Decided overnight: row 8's types (`Outer`, `Outer<T>`, `Page<T>`, `Order`) are internal types at namespace level in
  `HostAuthorizationTests.cs`, not private types nested in the test class, because a type nested in the test class
  is named `HostAuthorizationTests.Outer.Inner` as written in C#, and the row expects `Outer.Inner`.
- Implementation note: rows 5 and 7 passed before any production change (the blocking check gave the same verdicts,
  and the real pipe principal was already authenticated); they guard that behaviour. Row 4 failed red by timing out
  (the stubbed `ForAsync` blocked its caller until the gate opened); rows 1, 2 and 8 failed on their assertions.
  Row 6 was red as a missing `RequireAsync` and passed with the builder change. `AttachRequestBuilder.Checks` had no
  reader and is deleted.
- Manual check done overnight: `pwsh scripts/night/nightctl.ps1 gate -Linux` is green, so rows 5 and 7 pass with the
  WSL account's real `UnixPeer` principal; the smoke script runs in the gate (`SmokeScriptTests`).
- Review (2026-12-15): rows 1-8 are each covered by a test that checks what the row says; row 4's `ReturnedAsync`
  and incomplete-task asserts would catch a regression back to blocking (it would time out, not hang). Row 6 covers
  sync-before-async order, a faulted task, a synchronous throw and the audit outcomes. Row 9's bullet is in
  hosting.md.
- Review: `AttachPolicies` sets the lock before the snapshot, also when nothing is required yet (row 2 needs it);
  `RequireAuthorization` records the names before `RequireAsync`, so a late call adds no check; names are validated
  before `Add`, so a blank name gives `ArgumentException` even after the lock.
- Fixed at close: the double blank line in `AttachMap.cs` before `IsQuery`.
- Left for later (review): `CSharpName` still names an array or pointer of a nested type by its inner name
  (`Page<Outer.Inner[]>` gives `Inner[]`), because an array type has no `DeclaringType`; a later slice could use
  `HasElementType` and `GetElementType`. Not in the row.
- Left for later (review): a remote `Help()` now awaits every mapping's policies after the line has run, with no
  timeout or stop token, so a policy handler that never completes holds that connection's `Help` reply. Matches the
  out-of-scope item about cancelling a check.
- Left for later (review, out of scope): `MapAttach<T>()` and `.Require(...)` after the host starts still reach a
  builder the running map reads without a lock; Cmd's `AttachMap.Create` message still uses `type.Name` for nested
  types.
- Nit not taken (review): the `AttachRequestBuilder.Require` summary does not say that sync and async checks share
  one ordered list; `RequireAsync`'s docs cover it.
