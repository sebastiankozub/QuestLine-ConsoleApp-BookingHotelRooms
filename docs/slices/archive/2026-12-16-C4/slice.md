# C4 Validation behaviour (FluentValidation)

Status: done
Plan row: | C4 Validation behaviour (FluentValidation) | `Commandeer.Cqrs` takes FluentValidation. `ValidationBehavior` runs every validator for the request found by scanning (usually `AbstractValidator<T>`, may take DI services, sync or async rules) and returns all failures in one `Error.Validation` with a detail per failure. Commandeer's own `IValidator<T>` and the dispatcher's validator loop are deleted. The booking validators and `BookingRules` become `AbstractValidator<T>` classes; F6's constructor failures get the parameter as detail field. Decided before the M5 night run (design D37): `FluentValidation` 12.0.0; `AddCommandeerCqrs` scans for FluentValidation's `IValidator<T>` itself (no `FluentValidation.DependencyInjectionExtensions`); `Commandeer.Architecture.Tests` allows the package for Cqrs. Left by C2: validation then runs at -200 inside the chain, so re-word `IPipelineBehavior.Order`'s doc and the user guide's `Order` bullet (dispatcher-only.md), which say "until C4" Commandeer's validators run before every behaviour. Left by C3: a validator's exception then becomes `Unexpected` through `ExceptionBehavior`; drop the "until C4" caveats in dispatcher-only.md and in the slice C3 entry of design 4.2 and section 8. | M | C1, C2 | tests: all failures at once with field names, async rule, validator using a DI service, no validator; booking rules ported with their tests; a validator in a scanned assembly runs without being registered by hand. |

## Goal

An app writes a request's rules once as a FluentValidation `AbstractValidator<T>` (sync or async rules, DI
services in its constructor), and every host gets all failures of an invalid request at once, in one
`Error.Validation` with a detail per failing field, from a built-in `ValidationBehavior` at `Order` -200 that
`AddCommandeerCqrs` registers; the validators are found by the same assembly scan as handlers.

## Out of scope

- The per-request log line: C5 `LoggingBehavior` (-300). C4 logs nothing.
- Events and `EventBehavior` (-100): C6.
- Startup-argument and options validation with `AbstractValidator<T>` (validators for the startup record or
  `app.Options<T>`): P9.
- `FluentValidation.DependencyInjectionExtensions`, `AddValidatorsFromAssembly` and FluentValidation's global
  `ValidatorOptions` (display-name resolver, cascade defaults): D37 says `AddCommandeerCqrs` scans itself; the
  framework never changes FluentValidation's global options.
- A rule's `Severity` (Warning, Info): every failure FluentValidation returns counts, as its own `IsValid` does.
- Re-wording a `Validation` outcome in the console (a console name instead of the request type's): not in
  the row; the message is the validators' own text.
- Nested dispatch and its depth limit: C8.

## Segment and rules

Segments: cqrs (`Commandeer.Cqrs`: the new behaviour, registration, the dispatcher; `Commandeer.Cqrs.Abstractions`:
`IValidator<T>` deleted, docs re-worded), params/console (`ConsoleCommands.Parse`: F6's detail field), and the
samples (booking and weather validators ported). Architecture tests get one new check.

- params and cqrs never reference each other. `Commandeer.Cqrs` takes `FluentValidation` 12.0.0 (Apache-2.0,
  D37); `Commandeer.Cqrs.Abstractions` keeps no third-party dependency (D14), so a domain project that only
  holds requests does not need FluentValidation. No new `Commandeer.*` reference, so `DependencyRule.Allowed`
  keeps its rows (it checks Commandeer references only); a new test pins that Abstractions has no
  FluentValidation reference.
- Handlers return expected failures as a failed `Result` and let faults throw (D12): a validator that throws
  (in a rule or its constructor) is a fault and becomes `Unexpected` through `ExceptionBehavior` (-400), which
  now wraps validation.
- The core stays small (D1, D18): `ValidationBehavior` is internal; the only public change is the deletion of
  `IValidator<T>` (Abstractions) in favour of FluentValidation's `IValidator<T>`/`AbstractValidator<T>`.
- Validators are the only place for a request's rules (D23); F6's constructor mapping stays a safety net and
  only gains a detail.
- The framework never writes to the console.
- Framework tests do not reference `samples/`; test request types stay private (lesson "Test assemblies are
  scanned as apps"): `AddCommandeerCqrs(typeof(ValidationBehaviorTests).Assembly)` registers every validator in
  `Commandeer.Console.Tests`, so each test class uses its own private request types and its validators do not
  touch other classes' requests.

## Examples

Framework tests are in `Commandeer.Console.Tests` (where the cqrs tests live), new class `ValidationBehaviorTests`.
Each row builds a `ServiceCollection` with `AddCommandeerCqrs(typeof(ValidationBehaviorTests).Assembly)` and
private nested request types, handlers that record whether they ran, and `AbstractValidator<T>` classes.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | a query `Book(string HotelId, Stay Stay, int Guests)` (`Stay` a record with `From`, `To`); validator A with `RuleFor(q => q.HotelId).Length(2, 10).WithMessage("hotelId must be 2 to 10 characters.")` and `RuleFor(q => q.Stay.To).GreaterThan(q => q.Stay.From).WithMessage("stay: at least one night")`; validator B with `RuleFor(q => q.Guests).GreaterThan(0).WithMessage("guests must be at least 1.")` and a model-level `RuleFor(q => q).Must(...).WithMessage("No bookings on Sundays.")` | a request breaking all four rules is sent | the handler did not run; the result is one `Error.Validation` with four details in validator-then-rule order: `("hotelId", "hotelId must be 2 to 10 characters.")`, `("stay.to", "stay: at least one night")`, `("guests", "guests must be at least 1.")`, `("", "No bookings on Sundays.")`; its message is the four messages joined by one space | `ValidationBehaviorTests.All_failures_come_back_in_one_validation_error` | [x] |
| 2 | the validators of row 1; a second request type with no validator | a valid `Book` and a request of the second type are sent | both reach their handler and succeed | `ValidationBehaviorTests.Valid_request_and_request_without_validator_reach_the_handler` | [x] |
| 3 | a validator with `RuleFor(q => q.Name).MustAsync(async (name, ct) => ...)` that awaits `Task.Delay(…, ct)` and rejects "taken" | a "taken" request is sent; another is sent and the caller's token is cancelled while the rule waits | the first is `Validation` with the async rule's detail; the second is `Error.Cancelled("<RequestName> was cancelled.")` and the handler did not run | `ValidationBehaviorTests.Async_rule_runs_and_honours_the_callers_cancellation` | [x] |
| 4 | a scoped test service `KnownHotels` registered by the test; a validator whose constructor takes it and whose rule asks it; a handler that also takes it | an unknown and a known hotel are sent | the unknown one is `Validation` from the service's answer; for the known one the validator and the handler saw the same `KnownHotels` instance (the request's scope) | `ValidationBehaviorTests.Validator_takes_services_from_the_request_scope` | [x] |
| 5 | a validator in the test assembly that nobody registers by hand, an abstract generic base validator `abstract class NamedValidator<T> : AbstractValidator<T>` in the same assembly | `AddCommandeerCqrs` is called twice with the test assembly and an invalid request is sent | the result has the scanned validator's detail exactly once (registered once, as `ExceptionBehavior` is); the abstract base is not registered (no `IValidator<T>` registration with it as implementation) | `ValidationBehaviorTests.Scanned_validator_runs_once_without_being_registered_by_hand` | [x] |
| 6 | a validator whose `Must` rule throws `InvalidOperationException("secret")`; a validator whose constructor needs a service nobody registered | a request of each type is sent | both are `Unexpected` "An unexpected error occurred (id ……)." without "secret": the behaviour resolves validators inside the chain, so `ExceptionBehavior` covers them | `ValidationBehaviorTests.Validator_faults_become_unexpected` | [x] |
| 7 | an app behaviour at `Order` -300 that records the result of `next()`, and one at the default `Order` that records that it ran | an invalid request is sent | the -300 behaviour saw the `Validation` failure (validation runs inside it, at -200); the default-order behaviour and the handler did not run | `ValidationBehaviorTests.Behaviour_outside_validation_sees_the_failure` | [x] |
| 8 | a command whose constructor throws `ArgumentOutOfRangeException(nameof(count), "must be positive")` for its `Count` parameter | `ConsoleCommands.Parse("Count(0)")` | `Error.Validation("'count': must be positive Usage: Count(count)", new ErrorDetail("count", "must be positive"))`: the message is unchanged from F6 and the parameter is the detail field; an `ArgumentException` without a parameter name keeps no detail (the existing tests `ArgumentExceptionWithoutParameter_IsAValidationError` and `ArgumentExceptionWithEmptyParameterName_IsAValidationError` stay as they are) | `ConsoleCommandsTests.ArgumentExceptionWithParameter_HasTheParameterAsDetail` | [x] |
| 9 | the built assemblies | the reference check runs | `Commandeer.Cqrs` references `FluentValidation`; `Commandeer.Cqrs.Abstractions` does not | `DependencyRuleTests.Only_cqrs_references_fluentvalidation` | [x] |
| 10 | the booking sample's `SearchQueryValidator` and `AvailabilityQueryValidator` as `AbstractValidator<T>` (the shared `BookingRules` becomes an `AbstractValidator<T>` for the two identifiers, included by both with `Include`) | the existing `QueryValidatorTests` cases are run against them (FluentValidation's `Validate`), plus one case breaking all three Search rules | the valid cases pass; each invalid case fails on the right property with today's text ("hotelId must be between 2 and 10 characters long.", "roomType …", "daysAhead must be a whole number between 1 and 9999. Use the Availability command for past dates."); the three-rule case reports all three; `BookingTextFormatterTests.Failure_IsCrossWithCode_AndTheLoopGoesOn` (`✗ [Validation] daysAhead must be`) still passes through the real pipeline | `QueryValidatorTests.*` (rewritten), `QueryValidatorTests.Search_AllRulesBroken_ReportsEveryOne` | [x] |
| 11 | the weather sample's `ForecastValidator` and `AddReadingValidator` as `AbstractValidator<T>`, with `WeatherSample` taking FluentValidation 12.0.0; the rain rule stops at the first failure (`Cascade(CascadeMode.Stop)`), so NaN gives only "must be a finite number" | the existing `ForecastValidatorTests` and `AddReadingValidatorTests` cases are run against them | the same cases pass and fail on the same properties (`Days`, `TemperatureC`, `RainMm`, `CloudCoverPercent`) with the same texts prefixed by the field ("days must be between 1 and 14."); `ForecastEndpointTests` still sees the problem text "days must be between 1 and 14." through the real pipeline | `ForecastValidatorTests.*`, `AddReadingValidatorTests.*` (rewritten) | [x] |
| 12 | `Dispatcher.cs` and `Commandeer.Cqrs.Abstractions` after the change | read by hand (review), and `grep -r "IValidator<" --include=*.cs` outside FluentValidation usings | the dispatcher has no validator loop; Abstractions has no `IValidator<T>`; no doc says validators run before the behaviours | by hand | [x] |

Existing tests whose setup changes by design (Commandeer's `IValidator<T>` is deleted); each is rewritten to an
`AbstractValidator<T>` with the same rule and message, none is deleted:

- `DispatcherTests.PositivePing` (`FailedValidation_IsReturned`, `UntypedRequest_StillRunsValidators`): the
  bare `Dispatcher` there has no behaviours, so those two tests register the validator and
  `AddCommandeerCqrs()` (or the `ValidationBehavior`) to keep testing validation through `IDispatcher`. The
  expected error becomes `Error.Validation("Value must be positive.", new ErrorDetail("value", "Value must be positive."))`.
- `CommandQueryDispatcherTests.PositiveCount` (`Query_RunsItsValidatorsFirst`): same, expected detail
  `("of", "Of must be positive.")`.
- `PipelineBehaviorTests.PositivePing` (`Failed_validation_does_not_reach_behaviours`): same rule; the
  assertion holds unchanged (a default-order behaviour runs inside validation).

## Approach

1. `Commandeer.Cqrs/Commandeer.Cqrs.csproj`: add `FluentValidation` 12.0.0.
2. `Commandeer.Cqrs/ValidationBehavior.cs` (new): internal sealed
   `ValidationBehavior<TRequest, TResponse>(IServiceProvider services) : IPipelineBehavior<TRequest, TResponse>`,
   `Order => BehaviorOrder.Validation`. `HandleAsync` resolves `services.GetServices<FluentValidation.IValidator<TRequest>>()`
   inside the call (so a validator's constructor fault is inside `ExceptionBehavior`, row 6), returns `next()`
   when there are none, otherwise awaits `ValidateAsync(new ValidationContext<TRequest>(request), cancellationToken)`
   for each in order, collects every `ValidationFailure`, and on any failure returns
   `Error.Validation(string.Join(" ", messages), details)` with `ErrorDetail(Field(failure.PropertyName), failure.ErrorMessage)`.
   `Field` lower-cases the first character of each dot-separated segment ("Stay.To" → "stay.to",
   "Items[0].Name" → "items[0].name"; empty stays empty).
3. `Commandeer.Cqrs/CqrsServiceCollectionExtensions.cs`: `AddCommandeerCqrs` adds
   `ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>))` with
   `TryAddEnumerable`, and scans for `FluentValidation.IValidator<>` instead of Commandeer's, registering each
   concrete non-generic validator with `TryAddEnumerable(ServiceDescriptor.Transient(contract, type))` (row 5).
   Update its `///` docs.
4. `Commandeer.Cqrs/Dispatcher.cs`: delete the validator loop; update the class and `Invoker` docs.
5. `Commandeer.Cqrs/BehaviorOrder.cs`: the `Validation` constant's doc points at `ValidationBehavior{TRequest, TResponse}`.
6. `Commandeer.Cqrs.Abstractions/Messaging.cs`: delete `IValidator<TRequest>`; re-word the docs that name it
   (`IRequestHandler.HandleAsync`, the dispatcher interfaces, `ICommandDispatcher` remarks) as "the request's
   FluentValidation validators (`AbstractValidator<T>`), run by `Commandeer.Cqrs`" in `<c>`, no `cref`
   (Abstractions does not reference FluentValidation). Same in `Error.cs` (`ValidationCode`, `Validation`) and
   `Result.cs`. `PipelineBehavior.cs`: re-word `Order`'s doc (validation is the built-in at -200, inside
   exception handling).
7. `Commandeer.Console/ConsoleCommands.cs`: `Parse`'s `ArgumentException` branch adds
   `new ErrorDetail(ArgumentBinder.DisplayName(rejected.ParamName), message)` when `ParamName` is set (row 8).
8. `Commandeer.Console.Tests/ValidationBehaviorTests.cs` (new): rows 1–7 test first; rewrite the three test
   validators listed above. `ConsoleCommandsTests`: row 8. `Commandeer.Architecture.Tests/DependencyRuleTests.cs`:
   row 9.
9. Booking sample (`samples/BookingApp/ConsoleBookingApp/Handlers/`): `BookingRules` becomes an internal
   `AbstractValidator<T>` over an interface or a generic with the two identifiers, or two `RuleFor`s shared by
   an extension; `SearchQueryValidator` and `AvailabilityQueryValidator` become `AbstractValidator<T>`, keeping
   today's texts with `WithMessage`. `ConsoleBookingApp` gets FluentValidation through `Commandeer.Console`
   (transitive); add a direct reference only if the build needs it. Rewrite `QueryValidatorTests` (row 10).
10. Weather sample: `WeatherSample.csproj` adds `FluentValidation` 12.0.0; port `ForecastValidator` and
    `AddReadingValidator`; rewrite their tests (row 11).
11. Run `Commandeer.Architecture.Tests`, `dotnet test` and the gate.

Deleted: `Commandeer.Cqrs.Abstractions.IValidator<TRequest>`, the dispatcher's validator loop, and the
`Result`-returning `Validate` methods in the samples (and `BookingRules.Identifiers`).

## Docs

- `docs/user-guide/requests-and-handlers.md` ("Validators"): `AbstractValidator<T>` examples, all failures at
  once, the message and detail shape (message: the failures' texts joined; detail field: the property path in
  camelCase), async rules and DI services, found by the scan, transient; write each message as a sentence that
  names its field, because the message joins them. Drop "replaces `IValidator<T>` (plan C4)".
- `docs/user-guide/dispatcher-only.md`: "Every `IValidator<TRequest>` runs first" becomes the
  `ValidationBehavior` at -200 inside `ExceptionBehavior` (a validator's exception is `Unexpected`); drop the
  "Until C4" bullet; the `Order` bullet says a behaviour below -200 sees invalid requests.
- `docs/user-guide/README.md` (package table and the pipeline diagram near line 58),
  `docs/user-guide/results-and-errors.md` if it names `IValidator`.
- `Commandeer.Console/README.md`: the pipeline line (31), the package table (45), the principle at line 54, the
  example near line 101, and the status row for the validation behaviour.
- `docs/commandeer-cqrs.md`: the status table (line 28), 2.x (line 74, 95 "Until C4"), 3.1 (C4 done).
- `docs/commandeer-framework-design.md`: 4.2 (drop "Until C4 …", lines 356–357), section 8's cqrs row
  (`IValidator<T>` → FluentValidation validators); record the overnight decisions below as a decision row at
  close.
- `docs/commandeer-implementation-plan.md`: the shared row (line 51) drops "`IValidator<T>` (to be replaced …)".
- `docs/commandeer-mvp-samples.md` (lines 187–215): the weather validators are `AbstractValidator<T>` now;
  update the shown `ForecastValidator`.
- `samples/Weather/README.md` if it shows a validator.

## Manual check

- `dotnet build` and `dotnet test` (includes `SmokeScriptTests`: no smoke line breaks a validator rule, so
  `smoke.expected.txt` does not change).
- `pwsh scripts/night/nightctl.ps1 gate`.
- The smoke script by hand from `samples/BookingApp/ConsoleBookingApp` (plan section 8): same output, exit 2;
  then `Search(H1, 0, S)` piped with `-p` shows `✗ [Validation]` with the daysAhead and roomType texts and two
  detail lines, exit 1.
- Nothing needs a person: no window or chart changes. The weather desktop's `OutcomeLog` shows the same message
  and details shape as before, but `AddReading`'s text changes (see Notes).

## Notes

- Decided overnight: the one `Error.Validation`'s message is every failure's message joined by one space, and
  each detail is `(field, failure message)`, because FluentValidation's messages are self-contained sentences
  that name their field (its defaults, "'Days' must be …", and the `WithMessage("stay: at least one night")`
  examples of design 3.2 and MVP samples 1.2), FluentValidation's own `ValidationResult.ToString()` joins them,
  and a validator with one rule then keeps today's message exactly (the weather web sample's problem text
  "days must be between 1 and 14." and the booking prompt's "✗ [Validation] daysAhead must be …"). A summary
  such as "<Request> is not valid." would hide the reason from callers that show only the message (the web
  sample's `Results.Problem`).
- Decided overnight: a detail's field is FluentValidation's `PropertyName` with the first letter of each
  dot-separated segment lower-cased ("HotelId" → "hotelId", "Stay.To" → "stay.to"), and empty for a
  model-level rule, because the console's parameters (`ArgumentBinder.DisplayName`), the JSON output (camelCase
  names) and today's details (`"days"`, `"rainMm"`) all use camelCase, and `ErrorDetail` already prints an empty
  field as the message alone. The framework does not set FluentValidation's global display-name resolver.
- Decided overnight: `ValidationBehavior` takes `IServiceProvider` and resolves the validators inside
  `HandleAsync`, not through its constructor, because the plan row (left by C3) promises that a validator's
  exception becomes `Unexpected` through `ExceptionBehavior`, and D39 records that a behaviour's constructor runs
  before the chain; resolving inside the call puts a validator's constructor fault inside -400 too.
- Decided overnight: validators are registered with `TryAddEnumerable` (transient), and so is the behaviour
  (scoped), because Console's `AddCommandeer` calls `AddCommandeerCqrs` and an app may call it again with the
  same assembly; one validator registered twice would report each failure twice. A validator the app also
  registers by hand with the same implementation type is not added again.
- Decided overnight: every validator runs and its failures are collected in registration order, then rule
  order, with no stop after the first failing validator, because the plan row and D14/D23 promise all failures
  at once; FluentValidation's own cascade settings decide within a validator.
- Decided overnight: the weather sample's validators move to FluentValidation in C4 although the plan row names
  only the booking ones, because deleting `IValidator<T>` leaves them no other way, and MVP samples (line 188)
  says they "move to `AbstractValidator<T>` when C4 ports the validators". `WeatherSample` takes FluentValidation
  12.0.0, as MVP samples 2 says ("C4 adds FluentValidation").
- Decided overnight: F6's detail field is `ArgumentBinder.DisplayName(ParamName)` and its message is the
  exception's message without " (Parameter '…')"; the `Error.Message` stays as F6 built it, because the plan
  row asks only for "the parameter as detail field" and existing outputs keep their text.
- Decided overnight: the sample validator tests call FluentValidation's `Validate` and assert property names and
  texts; the conversion to `Error` is tested once in `ValidationBehaviorTests`, and the samples' end-to-end
  tests (`BookingTextFormatterTests`, `ForecastEndpointTests`) cover the real pipeline.
- Examples approved overnight: they follow the plan row, D14, D23, D37 and the slice rules (11 test rows and one
  review check for an M slice; rows 1–5 are the row's "done when" list, rows 6–7 the C2/C3 hand-overs, rows 8–11
  the F6 detail, the package rule and the ported samples).
- Decided overnight: a handler already registered with the same class is skipped instead of failing with "Two
  handlers", because row 5 calls `AddCommandeerCqrs` twice with the test assembly (which holds handlers) and
  expects the second call to succeed; a different handler class for the same request still throws, and
  `AddCommandeer` keeps its own "already called" guard.
- Decided overnight: `ConsoleCommandsTests.ValueRejectedByTheRequest_IsAValidationError` (`Picky(0)`, an
  `ArgumentOutOfRangeException` with a parameter name) now expects the detail `("value", "Specified argument was
  out of the range of valid values.")`, because row 8 gives every named-parameter constructor failure that
  detail; its message is unchanged.
- Implementation order: rows 10 and 11 (the sample validators) were ported before their rewritten tests ran; the
  rewritten tests pass against the ported validators. Rows 1, 3–9 were red first; row 2 passed at once (no validator
  ran before the behaviour existed, which is the row's own claim), so it guards the behaviour's "no validator" path.
- Smoke script (plan section 8) run overnight: same output, exit 2; `-p "Search(H1, 0, S)"` gives
  `✗ [Validation]` with the daysAhead and roomType texts and two detail lines, exit 1.
- Closed overnight (2026-12-16): `nightctl gate` green with 0 warnings (Architecture 22, Cqrs.Abstractions 25,
  Console 181, Cmd 295, Asp 52, ConsoleBookingApp 88, BookingApp 4, WeatherSample 30, WeatherDesktop 20,
  WeatherWeb 33; Linux not run, the slice touches no Linux code); the smoke script by hand gave the expected output
  and exit 2, and `-p "Search(H1, 0, S)"` gave the two-detail `✗ [Validation]` and exit 1. No manual check is open.
- Intended sample behaviour change (row 11): `AddReadingValidator`'s `Validation` message is now the failures
  joined ("temperatureC must be a finite number. …") instead of "The reading is not valid.", and each detail's
  text starts with its field. The weather desktop's `OutcomeLog` shows the new text in the same shape.
- Reviewers (overnight, 2026-12-16): scope matches this file (`ValidationBehavior` internal sealed at -200,
  validators resolved inside `HandleAsync`, `TryAddEnumerable` for the behaviour and the scanned validators,
  Abstractions' `IValidator<T>` and the dispatcher loop gone, F6's detail in `ConsoleCommands.Parse`, FluentValidation
  pinned to Cqrs; nothing out of scope added) and the docs follow the Docs list. Taken at close:
  `AddCommandeerCqrs`'s remarks say "registered earlier" and that a validator registered by hand after the call
  reports twice, and requests-and-handlers.md says so with `TryAddEnumerable` as the way out; the same page says a
  validator runs only for the exact request type (FluentValidation's `IValidator<in T>` is contravariant, but the
  scan registers the closed interface only, as before); the plan's C3 row no longer says validators run outside
  `ExceptionBehavior`; the user-guide README and Console README pipeline lines read "behaviours, validation among
  them (-200)"; dispatcher-only.md says a second `AddCommandeerCqrs` with the same assembly changes nothing; row 5's
  descriptor count is asserted on a collection built with two `AddCommandeerCqrs` calls; the booking sample's
  validator constructors have `///` docs.
- Recorded at close as design D40 (the overnight decisions above).
