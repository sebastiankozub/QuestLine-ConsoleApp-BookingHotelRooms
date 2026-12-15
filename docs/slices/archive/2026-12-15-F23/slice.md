# F23 Authorization naming and Help leftovers

Status: done
Plan row: | F23 Authorization naming and Help leftovers | Findings from the F20 review (2026-12-15), in Asp and Cmd. `CommandeerHostExtensions.CSharpName` names an array or pointer of a nested type by its inner name (`Page<Outer.Inner[]>` as `Page<Inner[]>`), because an array type has no `DeclaringType`: name the element type with `HasElementType` and `GetElementType`. Cmd's `AttachMap.Create` message uses `type.Name`, so a nested or generic request type is named wrongly there too: share one C# naming helper between the two. A remote `Help()` awaits every mapping's policies with no timeout or stop token, so a policy handler that never completes holds the connection and that client's reply: bound it by the line timeout (or the server's stop) and say what the client then gets. `MapAttach<T>()` and `.Require(...)` called after the host starts reach a builder the running map reads without a lock: throw as `RequireAuthorization` does after the check (F20), or document it. Nits: a double blank line after `AttachMap.AdmitsAllAsync`; `AttachRequestBuilder.Require`'s summary does not say that sync and async checks share one ordered list. | S | F20 | tests: `Page<Outer.Inner[]>` and a nested type in `AttachMap.Create`'s message are named as written in C#; a remote `Help()` with a policy that never completes ends as decided; a `MapAttach` or `Require` after start fails or is documented, as decided; the nits fixed. |

## Goal

A developer whose attach mapping names a nested, generic or array request type sees it named as written in C# in
both startup messages (Asp and Cmd); a remote `Help()` (and an unknown line's "did you mean") answers within the
line timeout even when one of the app's policies never completes, leaving that request out; and a host app that maps
or adds a `Require(...)` check after the host started is told so at the call instead of racing the running pipe.

## Out of scope

- Bounding the check of a line's own request type (`AttachMap.AdmitsAsync` on the line path): F20 left it out ("the
  check runs before the line's turn, as `Require(...)`'s does today") and the row names `Help()` only. Noted for the
  review.
- Cancelling the app's policy handler itself: `IAuthorizationService.AuthorizeAsync` takes no token, so a check that
  never completes keeps running in the background; the listing only stops waiting for it.
- A console app's `app.MapAttach<T>()` or `.Require(...)` after its session was built: the row names the host; a
  console app may build several sessions from one app, and its mapping is read again at each start. Noted for the
  review.
- C# keyword aliases in generic arguments (`Page<int>` stays `Page<Int32>`), as F20 decided.
- `MapWatch<TEvent>()`: R7. Tokens: R10.

## Segment and rules

Segments: Cmd (`Commandeer.Cmd`: `AttachMap`, `AttachServer`, `AttachRequestBuilder`, `AttachSetup`, a new internal
C# naming helper) and Asp (`Commandeer.Asp`: `CommandeerHostExtensions`, `AttachHostedService`). Cqrs, Abstractions
and Console are untouched; no public API is added or renamed.

- Asp references Cmd and below only; the shared helper lives in Cmd (Asp already sees Cmd's internals).
- Bad declarations fail at startup, not when typed; a declaration the startup check can no longer see fails at the
  call, naming its mapping (F20's rule for `RequireAuthorization`).
- A check that cannot decide refuses (`AttachRequestBuilder.AdmitsAsync`: a faulted or cancelled check refuses), so a
  check that has not completed within the bound counts as not passed for the listing.
- Checks run for each line, never cached (D34); `Help()` and "did you mean" evaluate the checks of what they list.
- A refusal stays D32's `Forbidden`; audit outcomes are D32's.
- The framework writes nothing to the console itself; framework tests do not reference `samples/`.
- Every M4 test runs on both CI jobs and in `nightctl gate -Linux` (D35).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | internal namespace-level test types `Outer.Inner`, `Page<T>` | the shared helper names `Outer.Inner[]`, `Outer.Inner[,]`, `Outer.Inner[][]`, `Page<Outer.Inner[]>`, `Outer.Inner*` (`MakePointerType`) | `Outer.Inner[]`, `Outer.Inner[,]`, `Outer.Inner[][]`, `Page<Outer.Inner[]>`, `Outer.Inner*`; F20's cases (`Outer.Inner`, `Outer.Inner<Order>`, `Outer<Order>.Inner`, `Page<Outer.Inner>`, `CountQuery`) keep their names | `CSharpNameTests.Element_types_are_named_as_written` (Cmd.Tests); `HostAuthorizationTests.Nested_types_are_named_as_written` (unchanged assertions, now calling the shared helper) | [x] |
| 2 | a console app with `MapAttach<Outer.NotScanned>()`, an internal nested type that is not one of its commands | the app builds its session | `InvalidOperationException` whose message starts "MapAttach<Outer.NotScanned>(): " and names the type's full name, as today; no `OnStart` ran | `AttachTests.Mapping_a_nested_unknown_type_names_it_as_written` | [x] |
| 3 | a host with `MapAttach<CountQuery>()` (no check), `MapAttach<NoteCommand>().RequireAuthorization("Never")` whose handler never completes, and `LineTimeout` 1 s | a remote `Help()` | a reply within the bound (well before the client's own timeout): kind `help`, listing `Count`, `Help`, `Exit` and not `Note`; `-r` exits 0; audited `Succeeded` | `HostAuthorizationTests.Help_leaves_out_a_policy_that_never_completes` | [x] |
| 4 | the same host | a remote unknown line `Nte()` | a `parseError` `UnknownCommand` within the bound, without suggesting `Note`; the connection stays usable: a following `Count()` exits 0 | `HostAuthorizationTests.Did_you_mean_leaves_out_a_policy_that_never_completes` | [x] |
| 5 | an attach map with one mapping whose async check never completes and others with synchronous `Require(...)` checks (one passing, one failing) | `AttachMap.ForAsync` with a bound that has already run out | the sync-checked mappings keep their verdicts (the passing one is listed, the failing one is not); the never-completing one is left out; the call returns without waiting | `AttachSecurityTests.Help_bound_leaves_out_only_unfinished_checks` | [x] |
| 6 | the host of row 3 with `LineTimeout` long (30 s), a remote `Help()` waiting on the `Never` policy | the attach server stops (the host stops) | the connection closes without a reply (`-r`: "The running app closed the connection.", 70), audited `Failed` as a line the stop ended (F18), and the stop does not wait for the policy | `HostAuthorizationTests.Stop_during_Help_closes_without_reply` | [x] |
| 7 | a host with `AddAttach()`, started (`StartAsync`) | the app calls `MapAttach<NoteCommand>()`, then `MapAttachQueries()` on a second host after a `-p "Count()"` run | `InvalidOperationException` "MapAttach must be called before the host runs: the mappings are checked when RunOrProcessAsync or the host's start begins (MapAttach<NoteCommand>())." (second: "(MapAttachQueries())"); nothing is mapped: a remote `Note(x)` is still `UnknownCommand` | `HostMappingTests.Late_mapping_fails_at_the_call` | [x] |
| 8 | a host with `MapAttach<CountQuery>()`, started | the app calls `.Require(_ => false)` on that mapping | `InvalidOperationException` "Require must be called before the host runs: the mappings are checked when RunOrProcessAsync or the host's start begins (MapAttach<CountQuery>().Require)."; the mapping gains no check: a remote `Count()` still exits 0. F20's `Late_policy_fails_at_the_call` and `Late_policy_after_p_fails_at_the_call` stay green with their message | `HostMappingTests.Late_require_fails_at_the_call` | [x] |
| 9 | a console app (no host) | it maps and adds `Require(...)` before building, as today | unchanged: existing `AttachTests` and `AttachSecurityTests` stay green | existing tests | [x] |
| 10 | docs and nits | read `AttachRequestBuilder.Require`'s summary, `AttachMap.cs`, `docs/user-guide/hosting.md` and `docs/user-guide/attach.md` | `Require` says its checks and the internal async ones share one list, run in the order added; no double blank line in `AttachMap.cs`; hosting.md says mappings and `Require(...)` come first like `RequireAuthorization`; attach.md (or hosting.md's policy bullets) says a check still running after `LineTimeout` leaves its request out of `Help()` and "did you mean" | by hand | [x] |

## Approach

1. `Commandeer.Cmd/Attach/CSharpName.cs` (new, internal static): `CSharpName.Of(Type)`, moved from
   `CommandeerHostExtensions.CSharpName` and its `Arity` helper, plus element types: an array as its element's name
   with `[]` or `[,...]` by rank, a pointer with `*`, a by-ref with `&`, through `HasElementType` and
   `GetElementType`. Delete `CommandeerHostExtensions.CSharpName` and `Arity`; Asp's three `MapAttach*` declarations
   use the shared helper; `HostAuthorizationTests.Nested_types_are_named_as_written` calls it.
2. `Commandeer.Cmd/Attach/AttachMap.cs`: `Create`'s message uses `CSharpName.Of(unknown)`. `ForAsync(caller, bound)`
   takes the line timeout and the server's stop token: each covering check is awaited with `WaitAsync` on a token that
   cancels after the bound or at the stop; a check not done when the bound runs out counts as not passed, a check
   already complete (every synchronous `Require`) keeps its verdict. Stop is told apart from the bound so the server
   can drop the reply.
3. `Commandeer.Cmd/Attach/AttachServer.cs`: both `ForAsync` calls (the unknown-command branch and the `Help` reply)
   pass `_options.LineTimeout` from the start of the listing and the `stopping` token; when the server stops during
   the listing, the connection ends without a reply, audited as F18 audits a line the stop ended (`Failed` for the
   `Help` reply, whose line ran; `Refused` for the unknown line, which never ran).
4. `Commandeer.Cmd/Attach/AttachSetup.cs`: an internal lock (`Seal()`) that the host's two check sites call; once
   sealed, adding a mapping throws row 7's message. `Commandeer.Cmd/AttachRequestBuilder.cs`: an internal reference to
   its sealing setup (set by Asp's `MapAttach*` only), so `Require` and `RequireAsync` throw row 8's message after the
   seal and the running map reads checks that no longer change. The `Require` summary gains the shared-list sentence.
5. `Commandeer.Asp/CommandeerHostExtensions.cs` (`RunOrProcessAsync`, `MapAttach*`) and
   `Commandeer.Asp/AttachHostedService.cs` (`StartAsync`): seal the setup at the check; keep F20's order so a late
   `RequireAuthorization` still throws its own message first (`AttachPolicies.Add` before `RequireAsync`).
6. Tests: rows 1 and 5 in `Commandeer.Cmd.Tests` (`CSharpNameTests`, `AttachSecurityTests`), row 2 in `AttachTests`,
   rows 3, 4 and 6 in `Commandeer.Asp.Tests/HostAuthorizationTests.cs` (a never-completing policy handler there),
   rows 7 and 8 in `Commandeer.Asp.Tests/HostMappingTests.cs`.
7. Docs: row 10.

Deleted: `CommandeerHostExtensions.CSharpName` and `Arity` (moved to Cmd).

## Docs

- `docs/user-guide/hosting.md`: "Authorization policies" (or "The attach pipe in a host"): mappings and `Require(...)`
  come first, a later call throws; a policy still running after `LineTimeout` leaves its request out of `Help()`.
- `docs/user-guide/attach.md`: the `LineTimeout` row of "Limits" also bounds the checks a `Help()` or "did you mean"
  evaluates.
- `docs/commandeer-framework-design.md`: D35's F20 sentence gains F23 (at close); status line's Asp entry.
- `Commandeer.Console/README.md`: status line, at close.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate -Linux`: rows 3, 4 and 6 run over the real pipe on Windows and in WSL.
- The smoke script (plan section 8) is unchanged: `SmokeScriptTests` runs it in the gate; the BookingApp does not use
  Asp.

## Notes

- Decided overnight: a remote `Help()` (and "did you mean") waits for the checks it evaluates at most `LineTimeout`,
  counted from the start of the listing, and a check not done by then counts as not passed, so the reply lists only
  what passed in time; because the plan row says "bound it by the line timeout", `AttachRequestBuilder.AdmitsAsync`
  already refuses on a cancelled check ("a check that cannot decide refuses", F20), and D31's `LineTimeout` is the
  only per-line bound the docs give. A fresh window rather than the time left since the line's first byte, because
  the `Help` line has already run when its listing starts and D31's window ends when a line starts.
- Decided overnight: when the server stops during the listing, the connection closes without a reply and is audited
  as F18 audits a line the stop ended, because D34 (F18) settles what a client gets when the server stops while its
  line is being answered.
- Decided overnight: `MapAttach*()` and `.Require(...)` on a host's mapping after the startup check throw at the call
  (rows 7, 8) rather than being documented only, because F20 settled the same choice for `RequireAuthorization` (D35:
  "a later call throws `InvalidOperationException` naming its mapping") and the slice rule asks that a bad
  declaration fail where it can be named. The messages follow F20's wording; a message is not a public API name.
- Decided overnight: the lock covers a host's mappings only, because the row names "after the host starts" and a
  console app reads its mapping again for each session it builds.
- The double blank line the row names was removed at F20's close (`AttachMap.cs` has none today); row 10 only checks
  it stays so.
- Implemented overnight: `CSharpName.Of` (Cmd) names array, pointer and by-ref types through their element type and is
  used by `AttachMap.Create` and Asp's three `MapAttach*`; row 1's test passed at its first run because the helper was
  written with the element types while moving it (rows 2-8 failed first, rows 3, 4 and 6 also with the bound switched
  off). F20's `Slow_policy_does_not_block_the_caller` now calls `ForAsync(caller, Wait.Patience, None)`: the new
  signature only, its assertions unchanged. `Commandeer.Asp.Tests` gained a `NoteCommand` (`Note(text)`) with a handler.
- Implemented overnight: `ForAsync` starts every type's checks before it waits for any (fixed at close, see the review
  notes) and waits for each with a token that the bound or the stop cancels; a check already done keeps its verdict, a check not done counts as not passed. The stop ends the
  listing at once (`OperationCanceledException`), and `AttachServer` then closes without a reply: `Failed` for a
  `Help()` (its line ran), `Refused` for an unknown line (it never ran).
- Implemented overnight: `AttachSetup.Seal()` and `AddBeforeSeal` share one lock; Asp's `RunOrProcessAsync` and
  `AttachHostedService.StartAsync` seal before `Check`, so policies are still checked after the seal and a late
  `RequireAuthorization` keeps throwing its own message first (`AttachPolicies.Add` runs before `RequireAsync`).
- Manual check done overnight: `pwsh scripts/night/nightctl.ps1 gate -Linux` is green (rows 3, 4 and 6 also over the
  Unix socket in WSL). Its first run caught row 5 racing on both systems: `CancelAfter(TimeSpan.Zero)` cancels on a
  timer, so `ForAsync` now cancels at once when the bound has already run out. The smoke script runs in the gate
  (`SmokeScriptTests`), unchanged.
- Review (fixed at close): `ForAsync` started each type's checks only when its loop reached that type, so one bound
  was shared by checks run one after another, and a slow but finite policy on an earlier mapping could use it up and
  leave out a later type whose policy would have passed in time. It now starts every type's checks first, then waits;
  the gate (`-Linux`) is green with the change.
- Review: `ForAsync`'s `bound` doc says `Timeout.InfiniteTimeSpan` waits for every check. True of `ForAsync`, but
  `AttachSetup` rejects a `LineTimeout` <= 0, so only tests pass it. Harmless.
- Review (noted only): Asp seals in `AttachHostedService.StartAsync` and `RunOrProcessAsync` before
  `AttachPolicies.CheckAsync`. A `RequireAuthorization` that runs concurrently inside that window passes
  `AttachPolicies.Add`, then throws from `RequireAsync` with the "Require must be called" message instead of its own,
  and leaves its policy names registered for a mapping that gained no check. Needs a concurrent call during startup.
- Review: in row 5's test the failing sync check (`FailCommand`) would also be absent if it were wrongly dropped as
  unfinished, so only the passing `Count` shows that sync verdicts are kept; enough for the row as written. Row 4
  checks only that `Note` is not suggested; the positive control (`Nte` suggests `Note` when admitted) is
  `AttachTests.cs:169`.
- Review: `MapAttachQueries()` and `MapAttachAll()` pass "MapAttach" as the method of their late-call message, so it
  starts "MapAttach must be called ..." while naming `(MapAttachQueries())`; accepted, a message is not a public API
  name.
- For the owner: the out-of-scope items stay open and are not filed as slices: an unbounded `AttachMap.AdmitsAsync` on
  the line path (a line's own policy that never completes), and a console app's late `MapAttach`/`Require`.
- Closed overnight (2026-12-15): `nightctl gate -Linux` green, 0 warnings. Windows: Cmd.Tests 289, Asp.Tests 49,
  Console.Tests 151, Architecture 21, Cqrs.Abstractions 25, ConsoleBookingAppTest 87, BookingAppTest 4,
  WeatherSampleTest 29, WeatherDesktopTest 20, WeatherWebTest 33. Linux: Cmd.Tests 288, Asp.Tests 50, the others
  the same (no WeatherDesktopTest).
