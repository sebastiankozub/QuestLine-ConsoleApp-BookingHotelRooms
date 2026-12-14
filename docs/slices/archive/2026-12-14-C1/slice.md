# C1 Error codes and details

Status: done
Plan row: | C1 Error codes and details | `Error.Conflict`, `Forbidden`, `Cancelled`; optional `Details` on `Error`, a list of `ErrorDetail(Field, Message)`; equality stays by value, details included; `ToString` lists them. `Result` and `Result<T>` compare by value too, so `SessionOutcome` records do (today `Result` compares by reference: found in H1). | S | – | tests for the factories, details and equality. |

## Goal

A handler can return `Error.Conflict`, `Error.Forbidden` or `Error.Cancelled`, attach per-field details to
any error (`Error.Validation("Dates are wrong.", new("from", "must be before to"))`), and an app or test can
compare errors, results and session outcomes by value.

## Out of scope

* Nothing in the framework produces details or `Cancelled` yet: `Cancelled` for the caller's cancellation
  is C3; validation failures with one detail per field are C4 (FluentValidation); the binder's
  constructor failures with the parameter as field are C4 too (plan row C4, "F6's constructor failures").
* Showing details in JSON or in an app's formatter: H2 (`JsonFormatter` writes code, message and details).
  Until then the booking shell shows them only through `Error.ToString()`.
* Mapping error codes to exit codes: A3.
* A form host showing each message next to its field: D-track (desktop).
* The booking sample returning `Conflict` (`BookRoom`): S1.

## Segment and rules

* **cqrs**, `Commandeer.Cqrs.Abstractions` only (`Error`, new `ErrorDetail`, `Result`, `Result<T>`).
  `SessionOutcome` in `Commandeer.Console` gains value equality without a code change there: it is a
  record, and its `Result` member starts comparing by value.
* params and cqrs never reference each other: nothing in params changes.
* Handlers return expected failures as a failed `Result` and let faults throw (D12): the new codes are
  expected failures; `Cancelled` is for the caller's own cancellation (C3), never for a handler's timeout.
* The framework never writes to the console: `ToString` only formats.
* The core stays small (D18): three codes, one detail record, equality. No error hierarchy, no metadata
  bag.

Decisions taken when shaping (2026-12-14):

* **Details are attached through the factories**: every factory takes trailing details
  (`params ErrorDetail[] details`); a list goes through the constructor
  `new Error(code, message, details)` or `error with { Details = list }`.
* **`Details` is never null**: no details is an empty list, and an error without details equals the same
  error built with an empty list. The error keeps its own copy, so changing the caller's list later
  changes nothing. Equality is by code, message and details in order.
* **`ErrorDetail.Field` may be empty**, meaning the whole request (FluentValidation's object-level rules,
  C4). A null field or message throws `ArgumentNullException`.
* **`ToString` puts each detail on its own line**, indented two spaces, after `[Code] Message`:
  `  field: message`, or just `  message` for an empty field. Lines are joined with
  `Environment.NewLine`. Without details the output is unchanged: `[Code] Message`.
* **`Result` and `Result<T>` compare by value**: two successes of `Result` are equal; two failures are
  equal when their errors are; a `Result<T>` also compares its value with
  `EqualityComparer<T>.Default`. A `Result` and a `Result<T>` are never equal (different types). `==` and
  `!=` follow `Equals`, and `GetHashCode` agrees with it.

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | – | `Error.Conflict("Room is booked.")`, `Error.Forbidden(...)`, `Error.Cancelled(...)` | codes `Conflict`, `Forbidden`, `Cancelled` (constants `ConflictCode`, `ForbiddenCode`, `CancelledCode`), the message, no details | `ErrorTests.NewFactories_SetTheirCode` (one case per factory) | [x] |
| 2 | – | `Error.NotFound("Hotel not found.")`, or `new Error("Mine", "x")` | `Details` is empty, not null | `ErrorTests.WithoutDetails_DetailsIsEmpty` | [x] |
| 3 | – | `Error.Validation("Dates are wrong.", new("from", "must be before to"), new("to", "must be in the future"))` | `Details` holds the two details in that order | `ErrorTests.Factory_WithDetails_KeepsThemInOrder` | [x] |
| 4 | a `List<ErrorDetail>` with one detail | `new Error("Validation", "x", list)`, then `list.Add(...)` | the error still has one detail; `new Error("Validation", "x", null)` has none | `ErrorTests.Constructor_CopiesTheDetails` | [x] |
| 5 | – | `new ErrorDetail("", "stay is too long")`; `new ErrorDetail(null!, "m")`; `new ErrorDetail("f", null!)` | the first is fine (whole request); the other two throw `ArgumentNullException` | `ErrorDetailTests.EmptyField_IsAllowed_NullsThrow` | [x] |
| 6 | two errors with the same code, message and details, built from different list instances | compared | equal, `==` is true, same hash code | `ErrorTests.SameDetails_AreEqual` | [x] |
| 7 | an error with details `from`, `to` | compared with one that differs in a field, a message, the order, or has one detail fewer | not equal (one case each) | `ErrorTests.DifferentDetails_AreNotEqual` | [x] |
| 8 | `Error.NotFound("x")` and `new Error("NotFound", "x", [])` | compared | equal, same hash code | `ErrorTests.NoDetails_EqualsEmptyDetails` | [x] |
| 9 | `Error.NotFound("Hotel not found.")` | `ToString()` | `[NotFound] Hotel not found.` (unchanged) | `ErrorTests.ToString_WithoutDetails_IsCodeAndMessage` | [x] |
| 10 | `Error.Validation("Bad stay.", new("from", "must be before to"), new("", "stay is too long"))` | `ToString()` | three lines: `[Validation] Bad stay.`, `  from: must be before to`, `  stay is too long` | `ErrorTests.ToString_ListsEachDetailOnItsOwnLine` | [x] |
| 11 | `Result.Success()` twice; `Result.Failure(e1)` and `Result.Failure(e1')` with equal errors; a failure with a different error | compared | successes equal; equal failures equal with the same hash code; success ≠ failure; different errors ≠; `==`/`!=` agree | `ResultTests.Result_ComparesByValue` | [x] |
| 12 | `Result.Success(42)` twice; `Result.Success(43)`; `Result.Failure<int>(e)` twice; `Result.Success()` | compared | equal values equal (same hash code); different values ≠; equal failures equal; `Result<int>` ≠ `Result`; `Result<int>` failure ≠ `Result<string>` failure with the same error | `ResultTests.GenericResult_ComparesByValue` | [x] |
| 13 | a session | `FailQuery()` executed twice; `Note(a)` executed twice | the two `SessionOutcome`s of each line are equal (today they are not: `Result` compares by reference) | `CommandSessionTests.SameLineTwice_GivesEqualOutcomes` | [x] |

Thirteen rows for an S slice: they are small value checks on two types, so no split is proposed.

## Approach

1. `Commandeer.Cqrs.Abstractions/ErrorDetail.cs` (new): `public sealed record ErrorDetail(string Field, string Message)`
   with null checks; XML docs (empty field = whole request).
2. `Commandeer.Cqrs.Abstractions/Error.cs`: constants and factories `Conflict`, `Forbidden`, `Cancelled`;
   `params ErrorDetail[] details` on every factory; constructor `Error(string code, string message,
   IEnumerable<ErrorDetail>? details)` next to the positional one; `Details` as
   `IReadOnlyList<ErrorDetail>` (copied, never null, `init` normalises); `Equals(Error?)` and
   `GetHashCode` overridden to compare details by sequence; `ToString` with one line per detail. Update
   the class docs (the `Validation` doc names details; the remarks show a detail).
3. `Commandeer.Cqrs.Abstractions/Result.cs`: `IEquatable<Result>` on `Result`, `Equals(object?)`,
   `GetHashCode`, `==`/`!=`; `Result<T>` adds the value through `EqualityComparer<T>.Default` and checks
   the exact type. XML docs on each member.
4. Tests: `Commandeer.Cqrs.Abstractions.Tests/ErrorTests.cs` and `ErrorDetailTests.cs` (new),
   `ResultTests.cs` (rows 11–12), `Commandeer.Console.Tests/CommandSessionTests.cs` (row 13).
5. Check callers still compile and behave: `Commandeer.Cqrs/Dispatcher.cs`,
   `Commandeer.Console/Core/CommandSession.cs`, the booking `BookingShell.ShowError` (prints
   `error.ToString()`; no details yet, so output unchanged). `Commandeer.Console` itself needs no change.

Deletes nothing. The doc line "You can define codes of your own: `new Error("Conflict", ...)`" goes,
since `Conflict` is now built in.

## Docs

* `docs/user-guide/results-and-errors.md`: the three codes in the table, a "Details" part (attaching,
  empty field, `ToString` layout), and that errors and results compare by value; the own-code example
  uses a code that is not built in.
* `Commandeer.Console/README.md`: "an `Error(Code, Message)`" → code, message and optional details; the
  status list notes C1.
* `docs/commandeer-framework-design.md` (section on `Error` codes, around "`Conflict`, `Forbidden` and
  `Cancelled` to come"): present tense; `ToString` layout.
* `docs/commandeer-cqrs.md` § 1.1: a row or note for error codes and details; § 3.1 drop C1 from
  "cancellation becomes `Error.Cancelled` (C1, C3)" where it is done.

## Manual check

Smoke script (plan section 8): output unchanged, since nothing in the sample produces details or the new
codes yet. In particular:

```
Availability(H1, 2027, SGL)                  -> failed, Parse error with usage
Search(ZZ, 5, SGL)                           -> failed, NotFound: hotel not found
```

still show `[Parse] ...` and `[NotFound] ...` on one line.

## Notes

* Examples approved 2026-12-14. Branch: `feature/m1-output-as-data` (milestone M1).

* Untracked leftover folders `Quick.Console`, `Quick.Cqrs`, `Quick.Cqrs.Abstractions`, `QuickConsole*` sit
  in the repository root (not in git: build output from before the rename, see the renames lesson). Not
  part of this slice.
* Implemented 2026-12-14. Red before green except: row 9 is today's behaviour (the test moved from
  `ResultTests.Error_ToString_ContainsCodeAndMessage`); rows 7 and 8 passed before `Equals` compared
  details (reference inequality, and an empty list is stored as the shared `Array.Empty`); row 13 was
  shown red by running it against the old `Result.cs`.
* A null inside the details list throws `ArgumentException` (a guard, not an example).
* Smoke script 2026-12-14: output unchanged. `Search` still starts today in UTC, not tomorrow (moved to S4).
* Review (2026-12-14, `/code-review`): no bugs. Fixed: the docs now say outcome equality needs a value
  that compares by value (a list compares by reference); the code constants' XML docs link their factory.
  Known, left as is: `Error.ToString` joins detail lines with `Environment.NewLine`, so text differs
  between Windows and Linux (look again when `-p` output is compared in CI, A3/S6; JSON from H2 is not
  affected); `Error`'s positional `Deconstruct` gives code and message only, not the details.
* Closed 2026-12-14.
