---
name: slice-new
description: Start the next Commandeer slice from the implementation plan - create docs/slices/<id>/slice.md and shape it with the user before any code. Use for "new slice", "start slice F1", "what's next on the plan, let's start".
argument-hint: "[slice-id, e.g. F1]"
---

# Start a slice

Slice id from the arguments: `$ARGUMENTS`. If empty, take the first slice in the suggested order
(section 4 of `docs/commandeer-implementation-plan.md`) that is not ticked in the checklist (section 7)
and whose dependencies are ticked.

## Read first

- the slice's row in the plan (its track table in section 3): content, size, dependencies, "done when",
- `docs/lessons.md` if it exists,
- the matching part of `docs/commandeer-framework-design.md`: search by keyword, don't read it whole,
- for cqrs slices, `docs/commandeer-cqrs.md`,
- the code and tests the slice touches.

## Checks

- A folder already exists in `docs/slices/` (other than `archive`): stop and say which slice is open.
  Continue it or close it first.
- The id is not in the plan: ask whether to add it.
- A dependency is not ticked: say so and ask whether to go on.
- The slice is size **L**, or would have more than about ten examples: propose a split first.

## Do

1. Create `docs/slices/<id>/slice.md` from the template below.
2. Fill it from what you read:
   - **Goal**: one sentence about what an app developer or app user can do afterwards.
   - **Out of scope**: what a reader might expect but will not get; name the later slice that does it.
   - **Segment and rules**: the segment(s) touched and the rules that apply (see below).
   - **Examples**: concrete given / when / then rows, smallest first, including failure and edge cases.
     Name the test class and test for each row. Mark rows that can only be checked by hand.
   - **Approach**: files to touch, in order. Verify they exist. Name what the slice deletes.
   - **Docs**: which of `Commandeer.Console/README.md`, the design doc, the CQRS doc change.
   - **Manual check**: smoke script lines (plan section 8) and anything else to type and see.
3. Ask only about decisions that change the examples (for example the design doc's open questions), then
   show the example list and wait for approval.
4. Suggest a branch name for the slice's group (plan section 5: one branch per group of slices); create it
   only when the user agrees.

Do not write production code or tests in this skill.

## Rules to carry into the slice

- params and cqrs never reference each other; app is the only place they meet.
- Handlers return expected failures as a failed `Result` and let faults throw (design decision D12).
- Persistence and display stay in the app; the framework never writes to the console itself.
- Bad declarations (names, aliases, parameters, missing handlers) fail at startup, not when typed.
- Framework tests do not reference `samples/`.

## Template

```markdown
# <id> <title>

Status: in progress
Plan row: <copy of the row from the plan>

## Goal

## Out of scope

## Segment and rules

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 |  |  |  | `Class.Test` | [ ] |

## Approach

1.

## Docs

## Manual check

## Notes
```

## Night run

While `.claude/night/active` exists, follow `.claude/autonomous.md` instead of asking:

- An open slice folder: do not stop; the runner continues it with `slice-implement`.
- Decisions that change the examples: take the answer the docs point to and record it under **Notes**, or
  block. Approve the example list yourself.
- A dependency not ticked, an id not in the plan, or an L slice whose row doesn't accept the size: block.
- Do not suggest or create a branch: the runner owns git.
