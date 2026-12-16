# C5 Logging behaviour

Status: done
Plan row: | C5 Logging behaviour | `ILogger` scope with request name, outcome code and duration. Decided before the M5 night run (design D37): Information on success; Warning for Validation, NotFound, Conflict, Forbidden, Parse and Cancelled; Error for Unexpected (the exception is `ExceptionBehavior`'s entry); the scope holds request name, outcome code and duration, never the request's fields. | S | C2 | tests with a fake logger; each outcome at its level; no request field appears in a log entry. |

## Goal

An app that registers an `ILoggerFactory` gets one log line per request from a built-in `LoggingBehavior` at
`Order` -300: "BookRoom ended with NotFound in 3 ms.", at Information on success, Warning for an expected failure
and Error for `Unexpected`, carrying the request name, outcome code and duration (and never the request's fields),
without writing any logging code of its own.

## Out of scope

- `app.Logging`, the booking sample's console provider on stderr and its config.json level: A5. Until then the
  booking console registers no `ILoggerFactory`, so C5 logs nothing there and the smoke script does not change.
- A slow-request warning threshold: C7.
- Logging events: C6. Nested requests (each nested send gets its own line through the same pipeline once C8
  lets a handler send one): C8.
- A scope around the handler's own log entries (so a handler's `ILogger<T>` lines carry the request name): not in
  the plan row; D37's scope is the per-request entry's.
- Moving a host's console logger to stderr inside the framework (for example in `RunOrProcessAsync` for `-p`):
  not in any plan row; hosting.md keeps telling apps to do it in their own logging setup (see Notes).
- The attach audit (`Commandeer.Attach`, D32) stays as it is: it is per pipe line, C5 is per request.
- A parse error of a typed line (`Error.Parse` from the console's binder) never reaches the dispatcher, so it is
  not logged by C5; only a request whose pipeline returns `Parse` is. "X is not a request." from the untyped
  `SendAsync(object)` is returned before the pipeline and is not logged either.

## Segment and rules

Segment: cqrs (`Commandeer.Cqrs`: the new behaviour and its registration). `Commandeer.Asp.TestHost` (a test
app) gets its console logger on stderr; docs in the user guide, README, CQRS doc and design doc.

- params and cqrs never reference each other. Cqrs already takes `Microsoft.Extensions.Logging.Abstractions`
  9.0.0 (C3); no new package and no new project reference, so `Commandeer.Architecture.Tests` needs no change.
- The core stays small (D1, D18): `LoggingBehavior` is internal; nothing public is added.
- The framework never writes to the console: the line goes to `ILogger` only.
- Lesson "Read the layer below before adding a guard": `ExceptionBehavior` (-400) is outside `LoggingBehavior`
  (-300), so a fault and the caller's cancellation reach `LoggingBehavior` as exceptions. It logs them with the
  same filter as `ExceptionBehavior` (`OperationCanceledException` while the caller's token is cancelled is
  `Cancelled`, anything else `Unexpected`) and rethrows with `throw;`, so `ExceptionBehavior` still turns them
  into the reply and logs the exception itself.
- Handlers return expected failures as a failed `Result` (D12): every failed `Result` other than `Unexpected` is
  an expected failure and logs at Warning.
- Framework tests do not reference `samples/`; test request types stay private (lesson "Test assemblies are
  scanned as apps").

## Examples

Tests are in `Commandeer.Console.Tests` (where the cqrs tests live), new class `LoggingBehaviorTests`. Each row
builds a `ServiceCollection` with `AddCommandeerCqrs(typeof(LoggingBehaviorTests).Assembly)` and, unless the row
says otherwise, a recording `ILoggerFactory` (Logging Abstractions only) that records each entry's category,
level, formatted message, state pairs, exception and the state pairs of every scope open when it was written.
"The line" means the entries of category `Commandeer.Cqrs.LoggingBehavior`.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | handlers that succeed for a query, a command and a command with a value | each is sent through its typed dispatcher, and the query once more through `IDispatcher.SendAsync(object)` | one line per send, at Information, message matching `^<TypeName> ended with Succeeded in \d+ ms\.$`, state `RequestName` = the request type's name, `Outcome` = "Succeeded", `DurationMs` a `long` ≥ 0 | `LoggingBehaviorTests.Success_is_one_information_line` | [x] |
| 2 | a handler returning, per case, `Error.Validation`, `NotFound`, `Conflict`, `Forbidden`, `Parse`, `Cancelled` and an app's own code `new Error("PaymentDeclined", ...)`, each with the message "detail-message" | the query is sent | one line at Warning with `Outcome` = the code; the message does not contain "detail-message" | `LoggingBehaviorTests.Expected_failure_is_one_warning_line` (`[TestCase]` per code) | [x] |
| 3 | a FluentValidation validator that fails the request | it is sent | the reply is the `Validation` failure, the handler was not called, and one line at Warning with `Outcome` "Validation": validation runs inside logging | `LoggingBehaviorTests.Failed_validation_is_logged_as_a_warning` | [x] |
| 4 | a handler returning `Error.Unexpected("handler said so")`; a query with no handler registered | each is sent | one line each at Error with `Outcome` "Unexpected" and no exception attached | `LoggingBehaviorTests.Unexpected_result_is_an_error_line` | [x] |
| 5 | a handler that throws `InvalidOperationException("secret detail")` | it is sent | the reply is `Unexpected` with an id; exactly one line at Error, `Outcome` "Unexpected", no exception attached, message without "secret detail"; exactly one `Commandeer.Cqrs.ExceptionBehavior` entry, carrying the exception | `LoggingBehaviorTests.Fault_is_an_error_line_and_the_exception_stays_with_the_exception_behaviour` | [x] |
| 6 | a handler that waits on its token, cancelled by the caller while it waits; a handler that throws `TaskCanceledException` with the caller's token untouched | each is sent | the first: reply `Cancelled`, one line at Warning with `Outcome` "Cancelled"; the second: reply `Unexpected`, one line at Error with `Outcome` "Unexpected" | `LoggingBehaviorTests.Only_the_callers_cancellation_is_a_cancelled_warning` | [x] |
| 7 | a handler that awaits `Task.Delay(50)` and succeeds | it is sent | the line's `DurationMs` is ≥ 40 (a lower bound only, never an upper one, lesson F22), and the line was written inside a scope whose state holds `RequestName`, `Outcome` and `DurationMs` with the line's own values | `LoggingBehaviorTests.Line_carries_the_duration_inside_a_scope` | [x] |
| 8 | a request `record SecretQuery(string Guest, int Pin)` sent with "guest-secret-7f3" and 4711, a validator whose message quotes the value (`"'{PropertyValue}' is not allowed."`) for one case, a succeeding handler for the other | a valid and an invalid request are sent | no entry of any category has "guest-secret-7f3" or "4711" in its message, state values or scope values | `LoggingBehaviorTests.No_request_field_appears_in_a_log_entry` | [x] |
| 9 | no `ILoggerFactory` registered | a succeeding, a `NotFound` and a throwing request are sent | the replies are as with logging (success, `NotFound`, `Unexpected` with an id); nothing throws | `LoggingBehaviorTests.Without_logging_requests_run_as_before` | [x] |
| 10 | `AddCommandeerCqrs` called twice; an app behaviour at the default `Order` that returns `Error.Forbidden` without calling `next` | a request is sent | exactly one line, at Warning with `Outcome` "Forbidden": the behaviour is registered once and an app behaviour runs inside it | `LoggingBehaviorTests.Registered_once_and_outside_the_apps_behaviours` | [x] |
| 11 | the built `Commandeer.Asp.TestHost` (generic host, default logging, console logger on stderr) | `-p "Count()"` runs as a real process | exit 0, stdout is the one JSON line, stderr contains "CountQuery ended with Succeeded" | `TestHostProcessTests.P_run_logs_each_request_to_stderr` | [x] |

Existing tests whose expectation changes by design (a fault now gives two Error entries, one per behaviour, as
D37 says); each is rewritten to the new rule, none is deleted:

- `ExceptionBehaviorTests.Logged_entry_has_the_reply_id_and_the_exception`: its `Single(e => e.Level == Error)`
  becomes the single Error entry of category `Commandeer.Cqrs.ExceptionBehavior` (the recording factory there
  gains the category).
- `ExceptionBehaviorTests.Registering_cqrs_twice_adds_the_behaviour_once`: counts the Error entries of category
  `Commandeer.Cqrs.ExceptionBehavior` (still exactly one).

Unchanged, and why: the other `ExceptionBehaviorTests` (cancellation logs a Warning, not an Error; the
`ErrorId` counts look only at entries carrying `ErrorId`); the attach tests in `Commandeer.Cmd.Tests` and
`Commandeer.Asp.Tests` filter on category `Commandeer.Attach`; `HostTestApp` clears its providers; the
WeatherWeb `-p` test picks the line starting with `{` (its `info:` lines do not).
`TestHostProcessTests.Top_level_program_exits_with_p_code` ("stdout is the JSON line") keeps passing because the
TestHost sends its console logs to stderr, as hosting.md tells an app whose stdout a script parses.

## Approach

1. `Commandeer.Cqrs/LoggingBehavior.cs` (new): internal sealed
   `LoggingBehavior<TRequest, TResponse>(ILoggerFactory? loggerFactory = null) : IPipelineBehavior<TRequest, TResponse>`,
   `Order => BehaviorOrder.Logging`, category const `Commandeer.Cqrs.LoggingBehavior`. Without a factory it only
   returns `await next()`. Otherwise it takes `Stopwatch.GetTimestamp()`, awaits `next()`; the outcome is
   "Succeeded" or `result.Error.Code`; on `OperationCanceledException when cancellationToken.IsCancellationRequested`
   it is `Error.CancelledCode`, on any other exception `Error.UnexpectedCode`, and the exception is rethrown with
   `throw;` after the line is written (in a `try/catch` with `when` filters or a `finally`, without attaching the
   exception to the entry). Level: Information for "Succeeded", Error for `Unexpected`, Warning otherwise.
   `DurationMs` is `(long)Stopwatch.GetElapsedTime(start).TotalMilliseconds`. It writes the line inside
   `logger.BeginScope` with a state list `RequestName`, `Outcome`, `DurationMs`, with the template
   "{RequestName} ended with {Outcome} in {DurationMs} ms." (a `LoggerMessage.Define` per level is fine if the
   template and names stay). `RequestName` is `typeof(TRequest).Name`.
2. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: `AddCommandeerCqrs` adds
   `ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>))` with `TryAddEnumerable`,
   between the exception and validation behaviours; update its `///` summary.
3. `Commandeer.Cqrs/BehaviorOrder.cs`: the `Logging` constant's doc points at `LoggingBehavior{TRequest, TResponse}`.
4. `Commandeer.Console.Tests/LoggingBehaviorTests.cs` (new): rows 1–10 test first, with the recording
   `ILoggerFactory` in the file (scopes on a stack in the factory, popped on dispose).
5. `Commandeer.Console.Tests/ExceptionBehaviorTests.cs`: the recording factory records the category; rewrite the
   two tests listed under Examples.
6. `Commandeer.Asp.TestHost/Program.cs`: `builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace)`
   (or `Services.Configure<ConsoleLoggerOptions>`; the package comes with `Microsoft.Extensions.Hosting`), with a
   comment pointing at hosting.md; `Commandeer.Asp.Tests/TestHostProcessTests.cs`: row 11.
7. Run `Commandeer.Architecture.Tests` (no change expected) and `pwsh scripts/night/nightctl.ps1 gate`.

Deleted: nothing.

## Docs

- `docs/user-guide/dispatcher-only.md` ("What every dispatch guarantees"): with an `ILoggerFactory`, one line per
  request from `LoggingBehavior` at -300 (category `Commandeer.Cqrs.LoggingBehavior`, template, the three
  properties, the levels, never the request's fields or the error's message; a fault gives this line and
  `ExceptionBehavior`'s entry with the exception). The `Order` paragraph: a behaviour between -400 and -300 runs
  outside logging.
- `docs/user-guide/hosting.md` ("Logging in a `-p` run"): Commandeer itself now logs one Information line per
  request, so a host with the default console logger puts it on stdout during `-p`; show
  `LogToStandardErrorThreshold = LogLevel.Trace` (or `Logging:Console:LogToStandardErrorThreshold` in
  appsettings) to keep stdout to the JSON lines, or raise `Commandeer.Cqrs` to Warning.
- `docs/user-guide/README.md` (pipeline line 58) and `Commandeer.Console/README.md` (pipeline line 31, the Cqrs
  package row 46, the status row 307 and a "Changed" entry): logging (-300) in the pipeline; C5 done.
- `docs/commandeer-cqrs.md` (status line 31, 3.1 line 132): the logging behaviour exists.
- `docs/commandeer-framework-design.md` 4.2 (near line 354): `LoggingBehavior` exists since C5 at -300; record
  the overnight decisions below as a decision row at close.

## Manual check

- `dotnet build` and `dotnet test` (includes `SmokeScriptTests`: the booking console has no logger until A5, so
  `smoke.expected.txt` does not change).
- `pwsh scripts/night/nightctl.ps1 gate`.
- The smoke script by hand from `samples/BookingApp/ConsoleBookingApp` (plan section 8): same output, exit 2.
- `dotnet run --project samples/Weather/WeatherWeb -- -p "Cities()"`: the JSON line and one
  "CitiesQuery ended with Succeeded" info line (on stdout, as hosting.md describes for an app that keeps the
  default console logger).
- Nothing needs a person: no window or chart is involved.

## Notes

- Decided overnight: the line's template is "{RequestName} ended with {Outcome} in {DurationMs} ms.", with
  `Outcome` "Succeeded" for a success and the error's code otherwise, because D37 fixes the levels and the scope's
  contents but not the text, and the attach audit (D32) already names a success "Succeeded" and a duration
  `DurationMs` in whole milliseconds.
- Decided overnight: the line is written inside a scope whose state holds `RequestName`, `Outcome` and
  `DurationMs`, and the same three are the line's own named properties, because D37 says the scope holds them
  and they are known only once the request has ended; a scope around the handler's own entries is not asked
  for (Out of scope).
- Decided overnight: an app's own error code (`new Error("PaymentDeclined", ...)`) logs at Warning, because D12
  makes every failed `Result` an expected failure and D37 keeps Error for `Unexpected` alone.
- Decided overnight: the error's message is not logged, only its code, because a message may quote the
  request's fields (a validator's `{PropertyValue}`), and D37 says those are never logged.
- Decided overnight: `LoggingBehavior` takes an optional `ILoggerFactory` (none: no line) and is registered with
  `TryAddEnumerable` (scoped), as D39 does for `ExceptionBehavior`, for the same reasons (no `NullLoggerFactory`
  that would block an app's `AddLogging`; `AddCommandeerCqrs` is called twice by Console apps).
- Decided overnight: a fault and the caller's cancellation are seen by `LoggingBehavior` as exceptions (it is
  inside `ExceptionBehavior`); it logs `Unexpected` at Error or `Cancelled` at Warning with `ExceptionBehavior`'s
  own filter and rethrows, without attaching the exception, because D37 says the exception is
  `ExceptionBehavior`'s entry. The line does not carry the reply's error id (it is made outside); the request
  name and time match the two entries.
- Decided overnight: `Commandeer.Asp.TestHost` sends its console logs to stderr, because hosting.md already tells
  an app whose stdout a script parses to send logging elsewhere, D37 gives "logs kept off stdout" as its reason
  and picks `LogToStandardErrorThreshold = Trace` for the booking sample (A5), and R4's test checks that stdout is
  the JSON line. The WeatherWeb sample keeps its default console logger: its `-p` test picks the JSON line, and
  its "no Now listening on stdout" check would become empty if its logs moved to stderr.
- Decided overnight: the duration test asserts a lower bound only and the behaviour uses `Stopwatch`, not a
  `TimeProvider` from DI, because an app's registered clock (the weather samples register one) should not
  measure the framework's durations, and timing tests with upper bounds are flaky (F22).
- Examples approved overnight: they follow the plan row, D37, D39 and the slice rules (11 test rows for an S
  slice; rows 9–11 cover the no-logging case, registration and order, and a real host's `-p` stdout).
- Decided overnight (implementation): row 8 uses two request types of the same shape, `SecretQuery` (succeeds) and
  `RejectedSecretQuery` (its validator quotes `{PropertyValue}`), both sent with "guest-secret-7f3" and 4711,
  because a validator applies to every instance of its type, so one type cannot be both valid and invalid with the
  same values.
- Decided overnight (implementation): the level follows success or failure (`IsSuccess`), not the outcome text, so
  an app error whose code happens to be "Succeeded" still logs at Warning.
- Manual checks run overnight: `dotnet build` 0 warnings, `dotnet test` green; the smoke script with
  `-p --script ../scripts/smoke.cmdr --continue` exits 2 and matches `smoke.expected.txt` except the `Search`
  periods, which follow today's date (the expected file uses the tests' fixed clock); `WeatherWeb -p "Cities()"`
  gives the "CitiesQuery ended with Succeeded in 4 ms." info line and the JSON line on stdout, exit 0;
  `nightctl gate` green. No open manual check.
- Review note (still true at close, moved to F26): the success line is written inside the `try`, so a logging
  provider that throws makes the `catch (Exception)` write a second line with `Unexpected` and rethrow, and
  `ExceptionBehavior` turns a request that succeeded into an `Unexpected` reply. An edge case that
  `ExceptionBehavior` shares; the fix is to work out the outcome inside the `try` and write once after it.
- Review note (still true at close, moved to F26): the scope's state is a bare `KeyValuePair<string, object?>[]`.
  Structured providers and the JSON console formatter read it, but the simple console formatter with
  `IncludeScopes` prints the array's type name; a small state type with a readable `ToString()` would fix that.
- Review nit (still true at close, moved to F26): dispatcher-only.md and hosting.md suggest raising
  `Commandeer.Cqrs` to Warning to quieten the line, which also hides later Information entries of other
  `Commandeer.Cqrs.*` categories; `Commandeer.Cqrs.LoggingBehavior` is the precise category.
- Review notes confirmed at close: rows 1-11 each assert their Then column (the duration has a lower bound only,
  F22); the exception filter matches `ExceptionBehavior`'s and both catches use `throw;`; nothing public is added;
  the XML docs and every listed doc are updated; the two `ExceptionBehaviorTests` are rewritten, none deleted.
- Closed overnight (2026-12-16): `nightctl gate` green with 0 warnings (Cqrs.Abstractions 25, Architecture 22,
  WeatherSample 30, WeatherDesktop 20, BookingApp 4, Console 197, Asp 53, ConsoleBookingApp 88, WeatherWeb 33,
  Cmd 295); design decision D41 records the overnight decisions.
