# F26 Logging review leftovers

Status: done
Plan row: | F26 Logging review leftovers | Findings from the C5 review (2026-12-16), in Cqrs. `LoggingBehavior` writes the success line inside its `try`, so a logging provider that throws (Microsoft's `Logger` rethrows provider failures as an `AggregateException`) makes the `catch (Exception)` write a second line with `Unexpected` and rethrow, and `ExceptionBehavior` turns a request that succeeded into an `Unexpected` reply: work out the outcome inside the `try` and write the one line after it (`ExceptionBehavior`'s own log call has the same exposure; decide there too). The scope's state is a bare `KeyValuePair<string, object?>[]`, which the simple console formatter with `IncludeScopes` prints as the array's type name: a small sealed state type implementing `IReadOnlyList<KeyValuePair<string, object?>>` whose `ToString()` reads "BookRoom NotFound 3 ms". Docs: dispatcher-only.md and hosting.md suggest raising `Commandeer.Cqrs` to Warning to quieten the line, which also hides any later Information entries of other `Commandeer.Cqrs.*` categories; name `Commandeer.Cqrs.LoggingBehavior` instead. | S | C5 | tests: a provider that throws on the success line still gives the success reply and writes no `Unexpected` line; the scope's text with the simple console formatter names the request, outcome and duration; the docs name the precise category. |

## Goal

An app whose logging provider throws still gets the reply its handler produced (success, expected failure,
`Unexpected` with its id, or `Cancelled`), each request still gives exactly one line, and an app using the
console logger with `IncludeScopes` sees "=> BookRoom NotFound 3 ms" instead of an array's type name.

## Out of scope

- `EventBehavior`'s unguarded `Report` (a throwing provider on the event-handler failure entry), the
  events' rollback and the app's own `IEventCollector`: F27 (it takes this slice's decision below).
- Logging levels from configuration, numeric levels: F30.
- Reporting a provider's failure anywhere: there is no other channel; the failure is swallowed (below).
- Any change to the line's text, levels, category or the scope's three keys (D41 stays).

## Segment and rules

Segment cqrs (`Commandeer.Cqrs`), plus the user guide. Rules: handlers return expected failures as a failed
`Result` and faults throw (D12); the exception behaviour makes every fault `Unexpected` with an id (D37, D39);
one line per request (D37 C5, D41); internal types stay internal and sealed, with `///` docs; framework tests do
not reference `samples/`. cqrs does not reference params or console.

## Examples

Tests use a real `LoggerFactory` with two providers, one that throws from `Log` (and, where said, from
`BeginScope`) at a chosen category and level, and one that records, so Microsoft's `AggregateException`
wrapping is what the pipeline meets.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a provider that throws on every `Commandeer.Cqrs.LoggingBehavior` entry | `OkQuery` and `OkCommand` are sent | both replies are successes; the recording provider holds exactly one line per request, "OkQuery ended with Succeeded in n ms.", and no `Unexpected` line; `ExceptionBehavior` logged nothing | `LoggingBehaviorTests.Throwing_provider_on_the_success_line_keeps_the_success_reply` | [x] |
| 2 | the same provider | a query returning `NotFound` is sent | the reply is that `NotFound` failure with its message; one Warning line, outcome `NotFound` | `LoggingBehaviorTests.Throwing_provider_on_a_failure_line_keeps_the_failure_reply` | [x] |
| 3 | the same provider | a handler throws | the reply is `Unexpected` "An unexpected error occurred (id xxxxxxxx)."; one Error line, outcome `Unexpected`; `ExceptionBehavior`'s entry carries the handler's exception (not the provider's) and the same id | `LoggingBehaviorTests.Throwing_provider_on_a_fault_line_keeps_the_unexpected_reply` | [x] |
| 4 | the same provider, a handler that honours its token | the caller cancels | the reply is `Cancelled` "SlowQuery was cancelled."; one Warning line, outcome `Cancelled` | `LoggingBehaviorTests.Throwing_provider_on_a_cancelled_line_keeps_the_cancelled_reply` | [x] |
| 5 | a provider whose `BeginScope` throws for that category | `OkQuery` is sent | the reply is a success; no `Unexpected` line | `LoggingBehaviorTests.Throwing_scope_keeps_the_reply` | [x] |
| 6 | a provider that throws on every `Commandeer.Cqrs.ExceptionBehavior` entry | a handler throws | the call returns (no exception reaches the caller) an `Unexpected` failure matching "An unexpected error occurred (id [0-9a-f]{8})." | `ExceptionBehaviorTests.Throwing_provider_on_the_fault_entry_keeps_the_unexpected_reply` | [x] |
| 7 | the scope of a line | its `ToString()` is read | "NotFoundQuery NotFound 3 ms" (name, outcome, whole milliseconds, single spaces); it is still an `IReadOnlyList<KeyValuePair<string, object?>>` with `RequestName`, `Outcome`, `DurationMs` in that order, so the existing `Line_carries_the_duration_inside_a_scope` stays green | `LoggingBehaviorTests.Scope_reads_as_request_outcome_and_duration` | [x] |
| 8 | `Microsoft.Extensions.Logging.Console`'s simple formatter with `IncludeScopes = true`, `System.Console.Out` redirected | a `NotFound` query is sent and the factory disposed (flushes) | the written text matches `=> NotFoundQuery NotFound \d+ ms` and does not contain "KeyValuePair" | `LoggingBehaviorTests.Simple_console_formatter_prints_the_scope_as_text` (`[NonParallelizable]`) | [x] |
| 9 | the user guide | dispatcher-only.md and hosting.md tell how to quieten the line | both name `Commandeer.Cqrs.LoggingBehavior`, not `Commandeer.Cqrs` | by hand (grep) | [x] |

## Approach

1. `Commandeer.Cqrs/LoggingBehavior.cs`: run `next()` in the `try` and only record the outcome code there (the
   success path keeps the result; the two catches keep `throw;`); write the line once, after the `try` for a
   result and before `throw;` in the catches, through a guarded `TryWrite` that wraps `BeginScope` and the log
   call in `try { } catch (Exception) { }`. Replace the `KeyValuePair` array with the new scope type.
2. New `Commandeer.Cqrs/RequestLogScope.cs` (internal sealed): holds name, outcome and duration, implements
   `IReadOnlyList<KeyValuePair<string, object?>>` (`Count` 3, indexer, enumerator in the order `RequestName`,
   `Outcome`, `DurationMs`), `ToString()` "{name} {outcome} {durationMs} ms". `///` docs on every member.
3. `Commandeer.Cqrs/ExceptionBehavior.cs`: wrap `_logger?.LogError(...)` in the same swallow guard; the reply
   with the id is returned either way. Update both classes' remarks.
4. `Commandeer.Console.Tests/Commandeer.Console.Tests.csproj`: add `Microsoft.Extensions.Logging.Console`
   9.0.0 (test project only; the sample already uses this Microsoft MIT package at the same version) for row 8.
5. Tests in `LoggingBehaviorTests` and `ExceptionBehaviorTests` (a small throwing `ILoggerProvider` and a
   recording one, private to each test class or shared in the test project).
6. Docs: `docs/user-guide/dispatcher-only.md` (line ~74: "set the `Commandeer.Cqrs.LoggingBehavior` category to
   Warning"; add that a logging provider that throws never changes a request's reply) and
   `docs/user-guide/hosting.md` (line ~169: `"Commandeer.Cqrs.LoggingBehavior": "Warning"`).

Nothing is deleted except the array literal in `LoggingBehavior.Write`.

## Docs

- User guide: dispatcher-only.md, hosting.md (above).
- Design doc: a D46 row for F26's details (the guard, the scope type) at close; D41's text stays.
- `Commandeer.Console/README.md`: only if it names the `Commandeer.Cqrs` category (it does not today).
- `docs/commandeer-cqrs.md`: status line for F26 at close.

## Manual check

- Smoke script (plan section 8) piped into the booking sample: every reply as before.
- Optional: run the booking sample with `Logging:LogLevel:Commandeer.Cqrs.LoggingBehavior` Information and
  `IncludeScopes` on the console logger and see "=> BookRoom Succeeded n ms" on stderr (covered by row 8).

## Notes

- Decided overnight: a logging provider's exception is swallowed by `LoggingBehavior` and `ExceptionBehavior`
  (no retry, no fallback entry), and the request's reply is what the pipeline produced without it, because the
  plan row requires "a provider that throws on the success line still gives the success reply" and C3/D37 make
  a fault's reply `Unexpected` with an id, which an exception escaping `ExceptionBehavior`'s catch would break;
  there is no other channel to report a broken logger to. F27 applies the same rule to `EventBehavior.Report`.
- Decided overnight: the scope type is internal `RequestLogScope` and `ToString()` is "BookRoom NotFound 3 ms"
  exactly, because the plan row gives that text and nothing public is needed.
- Decided overnight: `Microsoft.Extensions.Logging.Console` 9.0.0 goes into `Commandeer.Console.Tests` only,
  because the plan row's test names the simple console formatter and D37 already took that package (MIT, same
  version) for the booking sample; no framework project gains a dependency.
- Implemented overnight: `TryWrite` guards the scope, the line and the scope's disposal separately, so a provider
  whose `BeginScope` throws still gets the line written (row 5). Smoke script run with `-p --script smoke.cmdr
  --continue`: exit 2 and the expected output, apart from the `Search` dates (the expected file uses the test's
  fixed clock); stderr shows the new Warning line for the `NotFound` search.
- Open manual check (overnight): optional, run the booking sample with
  `Logging:LogLevel:Commandeer.Cqrs.LoggingBehavior` Information and `IncludeScopes` on its console logger and see
  "=> BookRoom Succeeded n ms" on stderr (row 8 covers this in a test).
- Review fixes at close (night run, 2026-12-16): row 5's test now also checks that exactly one Succeeded line
  reached the recording provider, so `TryWrite`'s separate scope guard is covered; row 6's test now reads its
  recording provider and checks that `LoggingBehavior`'s single Error line (outcome `Unexpected`) was still
  written; row 8's test disposes the console `LoggerFactory` in the `finally`, before `System.Console.Out` is
  restored, so a throwing query leaves no console logger on the swapped writer.
- Known, outside Commandeer: Microsoft's `Logger.BeginScope` leaks the scopes it already opened on other providers
  when one provider throws (noted in D46).
- For whoever commits: the working tree also holds an F30 row edit in `docs/commandeer-implementation-plan.md`
  (the owner's 2026-12-16 decision to keep level names only) that is not part of F26; it looks like a recorded
  night-prep decision, so check it is meant to go in with this commit.
- Verified at close: `nightctl gate` green, 0 warnings (Commandeer.Console.Tests 249, Commandeer.Cmd.Tests 300,
  ConsoleBookingAppTest 89, Commandeer.Asp.Tests 54, WeatherWebTest 33, WeatherSampleTest 31,
  Commandeer.Cqrs.Abstractions.Tests 28, Commandeer.Architecture.Tests 22, WeatherDesktopTest 20,
  BookingAppTest 4); the smoke script through `SmokeScriptTests`.
