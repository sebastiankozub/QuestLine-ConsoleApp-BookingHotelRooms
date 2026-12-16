---
name: slice-implement
description: Implement the open Commandeer slice - testable examples test-first (red, green, refactor), then the parts checked by hand such as wiring, sample app and docs. Use for "tdd the slice", "implement the slice", "next example".
argument-hint: "[example number | all]"
---

# Implement a slice

Work on the slice in `docs/slices/*/slice.md` (not `archive`). None open: say so and suggest `slice-new`.
Examples not approved by the user: ask first.

Arguments `$ARGUMENTS`: an example number does that one; `all` does every open one and then the rest of
the slice; empty does the next open one and stops.

Read `docs/lessons.md` (if it exists) and the rules in the slice before starting. Look up the design doc
by keyword when needed; don't read it whole.

## For each open example

1. **Red**: write one test for this example only. Run it with
   `dotnet test <project> --filter "FullyQualifiedName~<Test>"`. It must fail on the assertion (or
   missing behaviour), for the reason you expect. Report the failure line. If it passes right away, say
   so: the behaviour already exists or the test is wrong.
2. **Green**: the simplest production code that passes. Run the whole suite with `dotnet test`.
3. **Refactor**: remove duplication, keep names consistent with the design doc, keep tests green.
4. Tick the example in `slice.md`.

## The rest of the slice

Tests don't cover everything. Once every testable example is ticked (with `all`, or when nothing testable
is left):

1. Go through **Approach** and implement what no test forced into existence: builder wiring, the booking
   sample's use of the new API, deletions the slice names.
2. Check that each file named in **Approach** was changed, or say why it didn't need to be.
3. Update the docs named under **Docs**. Public API or behaviour changed: `Commandeer.Console/README.md` must
   show it.
4. `dotnet build` with 0 warnings and `dotnet test` green.
5. Run the sample app with the smoke script (plan section 8), for example by piping the commands into
   `dotnet run --no-launch-profile -- --hotels hotels.json --bookings bookings.json` from
   `samples/BookingApp/ConsoleBookingApp` with `DOTNET_ENVIRONMENT=Development`. Compare with the expected output.
   Delete the `*.json.saved` files it leaves.

Stay inside the slice: nothing from **Out of scope**, nothing the slice doesn't mention.

## Rules

- Never change a test just to make it pass. If the example itself is wrong, fix `slice.md` with the user
  first.
- NUnit 3. Hand-written fakes; Moq only where it is already used (`BookingAppTest`).
- Framework tests (`Commandeer.Console.Tests`, `Commandeer.Cqrs.Abstractions.Tests`) use their own request types and
  never reference `samples/`. Test request types that must not become commands are private.
- Fresh state per test: create fakes in `[SetUp]`, not in field initializers.
- params and cqrs never reference each other. The framework never writes to the console.
- Handlers: expected failures as `Result`, faults throw; no catch-all `try/catch` in handlers.
- Examples marked as manual are not faked with a test. Implement them and leave the verification for the
  manual check.
- Commit only when the user asks, with a plain sentence subject that says what and why, like the existing
  history.

End with: examples done and open, the real test result (counts per project), the smoke script result,
and what to check by hand.

## Night run

While `.claude/night/active` exists, follow `.claude/autonomous.md`:

- Examples approved by the night run's `slice-new` (or in an earlier session) count as approved.
- If `.claude/night/review.md` exists, fix every finding in it first, then go on with the open examples.
- An example that is wrong: block; never bend the test or the example to get green.
- Manual checks you cannot run: list them under **Notes** as open, then finish.
- Do not commit: the runner commits once the slice passes its gate and review.
