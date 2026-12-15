# F25 Attach policy timing leftovers

Status: done
Plan row: | F25 Attach policy timing leftovers | Findings from the F22 and F23 reviews (2026-12-15), in Cmd, Console and Asp. The check of a remote line's own request type (`AttachMap.AdmitsAsync` on the line path) still waits on the app's policies with no bound, while F23 bounded only `Help()` and "did you mean": bound it by `LineTimeout` too, with a check that has not finished counting as refused (`Forbidden`, audited `Refused`), and say so in attach.md. `AttachMap.ForAsync` starts each request type's checks only when its loop reaches that type, so one bound is spent by checks run one after another and a slow early policy can leave out a later type that would pass: start every type's checks first, then wait for them under the one bound. A console app's `MapAttach<T>()` and `.Require(...)` after `RunAsync` started are still unguarded (F23 sealed only the host's): seal the console session's map at start with the same messages. On a host, `Seal()` runs before `AttachPolicies.CheckAsync` locks the names, so a `RequireAuthorization` made in between (another thread during start) gets the `Require` message and leaves its names registered: lock the names and seal in one step, or check the seal in `AttachPolicies.Add`. With `--pid`, `AttachEndpoint.Chosen`'s lookup by name (F22) skips the `AdmitsUser` check the listing applies, so another user's pipe fails at the connect instead of giving attach.md's "No <app> with pid <pid> accepts -r." (70): apply `AdmitsUser` there too. Docs: F22 deleted the lesson "Screenshots wash out pale chart colours" from `docs/lessons.md` to make room: restore it, and keep the file near its size guide by shortening elsewhere. Nit: `AttachEndpoint.ErrorSemaphoreTimeout` sits between methods instead of beside `PipeFolder`. Decided before the M4 night run (design D36): a line's check still running when `LineTimeout` (from the request's first byte) runs out gives `Forbidden` "The check for <Name> did not finish within LineTimeout." (exit 1, audited `Refused`, connection kept open), and the policy handler is not cancelled; a console app's late `MapAttach<T>()`, `MapAttachQueries()`, `MapAttachAll()` or `.Require(...)` throws "MapAttach must be called before the app runs: the mappings are checked when RunAsync or RunOrProcessAsync begins (MapAttach<NoteCommand>())." ("Require must be called" and "(MapAttach<CountQuery>().Require)" for `Require`); `ForAsync` already starts every type's checks first (F23's close), so that item needs only its test. | S | F22, F23 | tests: a remote line whose policy never completes is refused within `LineTimeout`; a slow policy on an earlier mapping does not leave out a later type that passes in time; a console app's late `MapAttach` or `Require` throws as a host's does; a `RequireAuthorization` racing the start gets the `RequireAuthorization` message and adds no name; `--pid` of another user's instance gives 70 with attach.md's message; the screenshot lesson is back.; the slow-check refusal has D36's message and leaves the connection open for the next line; the console messages are D36's, word for word |

## Goal

An operator whose remote line waits on a slow or hung app policy gets, within `LineTimeout`, a `Forbidden` reply that
says the check did not finish (and can send the next line on the same connection); a console app that maps or adds a
`Require(...)` check after it started is told so at the call, as a host already is; a host's `RequireAuthorization`
that races the start gets its own message and leaves no policy name behind; and `-r --pid` of another user's instance
gives attach.md's "No <app> with pid <pid> accepts -r." without connecting to it.

## Out of scope

- Cancelling the app's policy handler: `IAuthorizationService.AuthorizeAsync` takes no token, so a check that never
  completes keeps running in the background; the line only stops waiting for it (D36).
- Changing `Help()` and "did you mean": F23's rule stays (an unfinished check leaves its request out); `ForAsync`
  already starts every type's checks before waiting (F23's close), so F25 adds only the test (D36).
- The host's late-call messages: they keep F23's "before the host runs" text (D36).
- Caching check verdicts (D34: checks run for each line). `MapWatch<TEvent>()`: R7. Tokens: R10.

## Segment and rules

Segments: Cmd (`Commandeer.Cmd`: `AttachMap`, `AttachServer`, `AttachSetup`, `AttachRequestBuilder`,
`AttachExtensions`, `AttachEndpoint`) and Asp (`Commandeer.Asp`: `AttachAuthorizationExtensions`, `AttachPolicies`,
`AttachServiceCollectionExtensions`). Cqrs, Abstractions and Console are untouched; no public API is added or renamed.

- A check that cannot decide refuses (F20): a line's check still running when `LineTimeout` runs out refuses the line,
  with D36's own message so the reply does not read as a decision.
- `LineTimeout` runs from the request's first byte (D31, D34); the line's check spends part of it, and the rest still
  bounds the wait for the line's turn (`RunAsync`, unchanged).
- A refusal stays D32's `Forbidden` (exit 1), audited `Refused`, connection kept open; a stop ends a connection without a
  reply (F18).
- Bad declarations fail at startup; a declaration the startup check can no longer see fails at the call and adds
  nothing (F20, F23).
- The framework writes nothing to the console itself; framework tests do not reference `samples/`.
- Every M4 test runs on both CI jobs and in `nightctl gate -Linux` (D35); Windows-only pipe tests carry
  `[Platform("Win")]` (D33).

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a console app with attach on, `LineTimeout` 1 s, `MapAttach<NoteCommand>()` with an async check (`RequireAsync`) that never completes, `MapAttach<CountQuery>()` with none | a remote `Note(x)`, then `Count()` on the same connection | the first reply comes within the bound (well before the test's patience): `Forbidden` "The check for Note did not finish within LineTimeout.", exit 1; audited `Refused`; the note never ran; the connection stays open and `Count()` exits 0 | `AttachSecurityTests.Line_check_that_never_completes_is_refused_within_LineTimeout` | [x] |
| 2 | the same app, but the async check completes with true after 100 ms (`LineTimeout` 2 s), and one that completes with false after 100 ms | a remote `Note(a)`, then the failing type's line | `Note(a)` runs (exit 0): a check that finishes in time keeps its verdict; the failing one gives "<Name> is not allowed for <caller>." as before, not the timeout message | `AttachSecurityTests.Line_check_finished_in_time_keeps_its_verdict` | [x] |
| 3 | a host with `MapAttach<NoteCommand>().RequireAuthorization("Never")` whose handler never completes, `MapAttach<CountQuery>()`, `LineTimeout` 1 s | a remote `Note(x)`, then `Count()` on the same connection | as row 1 through the app's own `IAuthorizationService`: D36's message word for word, exit 1, audited `Refused`, the next line exits 0 | `HostAuthorizationTests.Line_policy_that_never_completes_is_refused_within_LineTimeout` | [x] |
| 4 | the host of row 3 with `LineTimeout` 30 s, a remote `Note(x)` waiting on the `Never` policy | the host stops | the connection closes without a reply (`-r`: "The running app closed the connection.", 70), audited `Refused` (the line never ran, as F23's unknown line), and the stop does not wait for the policy | `HostAuthorizationTests.Stop_during_a_line_check_closes_without_reply` | [x] |
| 5 | an attach map whose first mapping's check never completes and whose later mapping's check completes only when the test lets it, a bound of 1 s | `AttachMap.ForAsync` | the later check has started before the bound ran out (while the listing still waits); once let through it is listed, the never-completing one is not | `AttachSecurityTests.Help_checks_start_together` | [x] |
| 6 | a console app that built its session (`BuildSessionAsync`, attach on, own app name, `--pid`) | it calls `MapAttach<NoteCommand>()`, `MapAttachQueries()`, `MapAttachAll()` | `InvalidOperationException` "MapAttach must be called before the app runs: the mappings are checked when RunAsync or RunOrProcessAsync begins (MapAttach<NoteCommand>())." (then "(MapAttachQueries())", "(MapAttachAll())"), word for word; nothing is mapped: a remote `Note(x)` is still `UnknownCommand` | `AttachTests.Late_mapping_fails_at_the_call` | [x] |
| 7 | a console app with `MapAttach<CountQuery>()`, session built | it calls `.Require(_ => false)` on that mapping | `InvalidOperationException` "Require must be called before the app runs: the mappings are checked when RunAsync or RunOrProcessAsync begins (MapAttach<CountQuery>().Require)."; the mapping gains no check: a remote `Count()` still exits 0 | `AttachTests.Late_require_fails_at_the_call` | [x] |
| 8 | a console app that maps and adds checks before it runs; a host's late calls | as today | unchanged: the existing `AttachTests`, `AttachSecurityTests` and F23's `HostMappingTests.Late_*` and `HostAuthorizationTests.Late_policy_*` stay green with their messages | existing tests | [x] |
| 9 | a host with `AddAttach()` and `MapAttach<CountQuery>()`, its setup sealed as the start seals it, `AttachPolicies.CheckAsync` not yet run | the app calls `.RequireAuthorization("Missing")` on that mapping (no such policy) | `InvalidOperationException` with the `RequireAuthorization` message ("RequireAuthorization must be called before the host runs: its policy names are checked when RunOrProcessAsync or the host's start begins (MapAttach<CountQuery>().RequireAuthorization)."), not `Require`'s; no name was added: `AttachPolicies.CheckAsync` then passes; the mapping gains no check | `HostAuthorizationTests.Require_authorization_racing_the_start_adds_no_name` | [x] |
| 10 | a pipe named as an instance of the app with a foreign pid whose ACL denies this user (as `Pipe_of_another_user_is_not_an_instance`) | `AttachEndpoint.Chosen([], app, foreignPid)` (the listing missed it) | null: the lookup by name applies `AdmitsUser` as the listing does; `-r --pid <foreign>` still gives 70 "No <app> with pid <pid> accepts -r." (existing test stays green) | `AttachEndpointTests.Pid_of_another_user_is_not_chosen` (Win) | [x] |
| 11 | docs and nits | read `docs/lessons.md`, `AttachEndpoint.cs`, `docs/user-guide/attach.md`, `docs/user-guide/hosting.md` | the lesson "Screenshots wash out pale chart colours" is back and the file stays near its ~3 KB guide (shortened elsewhere); `ErrorSemaphoreTimeout` sits beside `PipeFolder`; attach.md's `LineTimeout` row says it bounds the line's own checks with D36's reply, and the console mapping section says mappings and `Require(...)` come before the app runs; hosting.md's policy bullets say the same for a host's line | by hand | [x] |

## Approach

1. `Commandeer.Cmd/Attach/AttachMap.cs`: a bounded check for one line's type, beside `ForAsync` and sharing its
   `AdmitsWithinAsync`: given the type, caller, the time left of `LineTimeout` and the stop token, it answers passed,
   failed or unfinished (an internal enum), and throws `OperationCanceledException` at the stop. `AdmitsAsync` is
   replaced by it; `HostAuthorizationTests.Slow_policy_does_not_block_the_caller` calls the new method with an
   unbounded wait and keeps its assertions.
2. `Commandeer.Cmd/Attach/AttachServer.cs` (`AnswerAsync`, line path): pass `LineTimeout - elapsed since started` and
   `stopping`; unfinished refuses with `Forbidden` "The check for <Name> did not finish within LineTimeout." (exit 1,
   `Refused`, keep open); a stop ends the connection without a reply, audited `Refused` as the unknown-line branch
   does. Update the class summary and `LineTimeout`'s doc in `AttachOptions`.
3. `Commandeer.Cmd/Attach/AttachSetup.cs`: the seal message by kind: a host's setup (an internal init flag set by Asp's
   `AddAttach`) keeps F23's text, a console app's gives D36's ("before the app runs ... when RunAsync or
   RunOrProcessAsync begins"). `Check` seals first (a console app's start; a host already sealed). `AddBeforeSeal` can
   take the message of the caller (for row 9). Update `Seal`'s summary ("A console app never seals" goes).
4. `Commandeer.Cmd/AttachExtensions.cs`: the console `MapAttach*` calls build their builder with `Setup` and
   `Declaration` (`MapAttach<{CSharpName.Of(T)}>()`, `MapAttachQueries()`, `MapAttachAll()`) and add through
   `AddBeforeSeal`, so `Require` and `RequireAsync` are guarded too (`AttachRequestBuilder` docs: "On a generic host's
   mapping" becomes any mapping). `Services` stays null, so `RequireAuthorization` still refuses a console mapping.
5. `Commandeer.Asp/AttachAuthorizationExtensions.cs` and `AttachPolicies.cs`: `RequireAuthorization` records the names
   and adds its check in one step under the setup's seal lock, with the `RequireAuthorization` message when sealed;
   `AttachPolicies.Add` keeps its own check for a call after `CheckAsync`. `AttachServiceCollectionExtensions.cs` marks
   its setup as a host's.
6. `Commandeer.Cmd/Attach/AttachEndpoint.cs`: `Chosen`'s lookup by name also requires `AdmitsUser`; move
   `ErrorSemaphoreTimeout` beside `PipeFolder`; `Chosen`'s summary no longer says the connect decides.
7. Tests: rows 1, 2, 5 in `Commandeer.Cmd.Tests/AttachSecurityTests.cs`; 6, 7 in `AttachTests.cs`; 10 in
   `AttachEndpointTests.cs`; 3, 4, 9 in `Commandeer.Asp.Tests/HostAuthorizationTests.cs`.
8. Docs (row 11): `docs/lessons.md`, `docs/user-guide/attach.md`, `docs/user-guide/hosting.md`.

Deletes: `AttachMap.AdmitsAsync` (replaced by the bounded check).

## Docs

- `docs/user-guide/attach.md`: `LineTimeout` row (the line's own checks, D36's reply), the mapping section (before the
  app runs, the late-call message), the errors table if it lists `Forbidden` messages.
- `docs/user-guide/hosting.md`: policy bullets (a line's policy still running at `LineTimeout` is refused with D36's
  message; `Help()` unchanged).
- `Commandeer.Console/README.md` and the design doc: status line for F25 at close (D36 already records the decisions).
- `docs/lessons.md`: the restored lesson.

## Manual check

- `pwsh scripts/night/nightctl.ps1 gate -Linux`: the line path is shared by Windows pipes and Linux sockets.
- The smoke script (plan section 8) piped into the booking sample: unchanged behaviour.

## Notes

- Decided overnight: a stop while a line's own check waits ends the connection without a reply, audited `Refused`, and
  does not wait for the check, because F23 decided the same for "did you mean" (an unknown line that never ran) and F18
  for a line the stop ended before it ran; D36 does not name the stop.
- Decided overnight: a console app seals in `AttachSetup.Check`, which every start runs (prompt, `BuildSessionAsync`,
  `-p`) before `OnStart`, because D36 says "after the app starts running" and an app builds one session only
  (`CommandeerApp.StartAsync` refuses a second build), so F23's note about several sessions no longer applies. The
  message names `RunAsync` and `RunOrProcessAsync` as D36 gives it, also for an embedded app.
- Decided overnight: the seal race is closed by adding `RequireAuthorization`'s names and check in one step under the
  setup's seal lock, because the plan row offers that ("lock the names and seal in one step") and it keeps
  `AttachPolicies.CheckAsync` as it is.
- Decided overnight: `ErrorSemaphoreTimeout` needed no move: it already sits beside `PipeFolder` in `AttachEndpoint.cs`
  (lines 27-30), because an earlier change put it there; row 11's nit is met as the file stands.
- Decided overnight: a console mapping's builder now carries `Setup` and `Declaration` (`Services` stays null), and
  `AttachRequestBuilder.AddUnsealed` lets `RequireAuthorization` add its check inside the one `AddBeforeSeal` step that
  also records its policy names, because Approach 4 and 5 ask for one step under the setup's seal lock.
- Decided overnight: `lessons.md` stays near its guide at about 3.2 KB (it was 3.6 KB before the restored lesson), by
  shortening other lessons, because the plan row asks to keep it near its size guide.
- Review (for the owner): in `AttachTests.Late_mapping_fails_at_the_call` and `Late_require_fails_at_the_call` the
  "nothing was mapped" and "the mapping gained no check" assertions over the pipe probably cannot fail: the running
  `AttachMap` is built once at start (`AttachServer` holds it), so a late addition would not reach the server anyway.
  Only the exception messages show that nothing is added. A stronger check would build a fresh `AttachMap.Create` after
  the late call (as `HostAuthorizationTests.Require_authorization_racing_the_start_adds_no_name` does) or assert on the
  setup's mapped counts.
- Review (for the owner): `HostAuthorizationTests.Require_authorization_racing_the_start_adds_no_name` runs a fixed
  sequence (seal, then `RequireAuthorization`) rather than a real race; it still fails on the old code (message and
  `CheckAsync`), so it stays as it is.
- Review (for the owner): `AttachEndpoint.Chosen` now probes a pipe found by name with `AdmitsUser`, the same probe the
  listing makes; a busy or vanished pipe still counts as admitted, so F22's busy-pipe lookup keeps working.
- Review (for the owner): when the line's bound is already spent, a `Require` check that completed synchronously keeps
  its verdict (`Task.WaitAsync` returns a completed task without looking at the token), which matches "a verdict
  already in is kept".
- Review (for the owner): attach.md's late-mapping paragraph names `BuildSessionAsync` and a `-p` run as starts too,
  while D36's message names only `RunAsync` and `RunOrProcessAsync`; accurate and intended (see the note on sealing in
  `Check` above).
- Closed overnight: the gate (`nightctl gate -Linux`) was green with 0 warnings (Cmd 295, Asp 52, Console 151 tests,
  all projects passing) and the smoke script exits 2 as expected. The reviewers' nit on the wrapped line in
  `AttachMap`'s class summary was fixed at close.
