---
name: slice-close
description: Finish the open Commandeer slice - verify, tick it in the implementation plan, update design and README, record lessons, archive the folder. Use for "close the slice", "slice done".
---

# Close a slice

## Verify before closing

1. `dotnet build` with 0 warnings and `dotnet test` green; report the counts per project.
2. The smoke script (plan section 8) gives the expected output; `*.json.saved` files deleted.
3. Every example ticked, every manual check confirmed by the user. Do not tick manual checks yourself
   unless you ran them.
4. The plan row's "Done when" is met.
5. Review the diff of the slice (`/code-review`).

Anything failing or unconfirmed: list it and stop. Close anyway only if the user says so, and record what
stayed open under **Notes**.

## Close

1. `slice.md`: status `done`.
2. `docs/commandeer-implementation-plan.md`:
   - tick the slice in the checklist (section 7),
   - add what was delivered to "Done so far" (section 2),
   - if the slice changed what later slices need, update their rows, dependencies or the suggested order.
3. `docs/commandeer-framework-design.md`: update "Current state" (section 8); move anything that is now
   real from "To come" or "Planned" wording to present tense; add a decision row in section 9 if the slice
   settled an open question.
4. cqrs slices: update the tables in `docs/commandeer-cqrs.md`.
5. `Commandeer.Console/README.md`: usage, "Current status" and "Changed" sections for new or changed public API.
6. Follow-ups left out of scope and still wanted: add them to the plan as new slices or to an existing
   row. Defects found on the way: add them to the fixes track. A fixes slice for this slice's review
   leftovers belongs to the same milestone: add its id to the end of that milestone's "Slices, in order"
   cell (section 4) and its checklist line under that milestone (section 7), so the milestone is not done
   until its leftovers are.
7. `docs/lessons.md`: add an entry only for something that cost real time and can happen again. Create
   the file if missing. Over ~3 KB: merge or drop entries that no longer bite.
8. `git mv` the folder to `docs/slices/archive/<yyyy-mm-dd>-<id>/` (plain `mv` if untracked).

Then offer one commit for the slice and its close. Merging the group's branch into `master` and pushing
happen only when the user asks.

## Night run

While `.claude/night/active` exists, follow `.claude/autonomous.md`:

- Verify steps 1, 2 and 4 as usual. Step 3: manual checks you could not run stay open under **Notes**
  (`Open manual check (overnight): ...`) and do not stop the close. Step 5: the runner has already
  reviewed the diff, so skip it.
- A question only the owner can answer that does not stop the close (a choice you made provisionally,
  or one a reviewer raised): write it under **Notes** as `Owner decides (overnight): <question, options,
  what you chose for now>` and return it in `ownerDecisions`, not among the manual checks.
- Anything else failing: block instead of closing.
- Do not commit. Write the commit message to `.claude/night/commit-msg.txt` in the history's style: a
  plain sentence subject saying what the slice delivered and why, then the details. The runner commits.
