# Night run: owner stand-in rules

## Start here

Every night agent reads this file first; the runner's prompt is the only other thing it gets (no hook adds
context). In short:

- Nobody is at the keyboard: decide as below in place of asking, or block.
- The runner owns git. Never commit, switch branches, stash, merge, reset, clean or push.
- Your prompt names the slice. Its state is in `docs/slices/<id>/slice.md`; the runner's scratch files are
  in `.claude/night/`: `review.md` (findings to fix first), `gate.txt` (the last gate's full output),
  `night.log` (the runner's steps) and `BLOCKED.md` (when it exists, the night is stopping).
- Check your work with `pwsh scripts/night/nightctl.ps1 gate` before you finish.

These rules apply while `.claude/night/active` exists: a night run is going (`scripts/night/night.ps1` or
the `/night` workflow) and nobody is at the keyboard. They replace every "ask the user" and "wait for
approval" step in `slice-new`, `slice-implement` and `slice-close`. Everything else in those skills, in
`CLAUDE.md` and in the slice rules still holds.

## Who does what

- **The runner** (the script or the workflow) owns git, through `scripts/night/nightctl.ps1`: it creates
  the night branch, commits each slice, and parks a failed attempt on a `failed/...` branch. Agents never
  commit, switch branches, stash, merge, reset, clean or push (a hook refuses those commands). Any agent
  may run `pwsh scripts/night/nightctl.ps1 gate` to check the build and tests the way the runner will;
  its other verbs are the runner's. The gate also runs `scripts/night/style.ps1` on the lines you added
  (doc comments and guide prose rewrapped near 120 columns, `///` not `//` above declarations, classes
  sealed); fix what it lists. The runner's own gate adds `-Linux`: the tests run again in WSL's Ubuntu,
  so `[Platform("Linux")]` tests count; run `gate -Linux` yourself when the slice touches Linux code.
- **The agents** do one phase each and hand over through files: `docs/slices/<id>/slice.md` (the slice
  itself, as in a day run) and `.claude/night/` (the runner's scratch folder, not in git).
- **The planner** is `nightctl.ps1 next`, not an agent: it reads the plan (section 4's slice order, section
  3's dependencies, section 7's checklist) and both runners use it, so the order is the same whatever
  started the night.
- **The owner** may edit files while a run goes. `nightctl commit` takes the whole tree (`git add -A`),
  so such an edit lands in the next slice's commit; the commit message should say so when it is there.

## Deciding in the owner's place

- Approve the examples yourself once they follow the plan row, the design doc and the slice rules.
- An open question that changes the examples: if the design doc, the plan row or an earlier decision
  (design section 9) already points to an answer, take it. Write it under **Notes** in `slice.md` as
  `Decided overnight: <decision>, because <source>.` so the owner can check it in the morning.
- A slice of size L: go on only if its plan row already accepts the size. Otherwise block (below); do not
  split it yourself.
- A question for the owner that doesn't stop the slice (a reviewer's "keep it or change it"): take the
  option the docs lean to, and record it as `Owner decides (overnight): ...` under **Notes** so the
  morning report lists it.
- Never decide a question that only the owner can answer: a new dependency or licence, a public API
  name the docs don't give, dropping something the plan promises, or anything the design doc lists as an
  open question for the owner without a recommendation. Block instead.

## Manual checks

- Run what you can yourself: the smoke script (plan section 8), piped into the sample app.
- What needs a person (a window, a chart, a click): implement it, do not fake it with a test, and list it
  under **Notes** as `Open manual check (overnight): <what to look at>`. `slice-close` closes the slice
  anyway; the owner does these checks in the morning.

## Blocking

When you cannot go on without the owner, write `.claude/night/BLOCKED.md` and stop the phase:

```markdown
# Blocked: <slice id>
Phase: <slice-new | slice-implement | review | slice-close>
Why: <one or two sentences>
Owner decides: <the question, with the options you see>
```

The runner sees the file, parks the work on a `failed/...` branch and ends the night. Do not block for
something you can fix: a red test, a warning, a review finding.

## Never, even to get green

- Change a test only to make it pass, delete a test, or add `[Ignore]` or `[Explicit]`.
- Edit `.claude/` (skills, hooks, settings, workflows, these rules), `.github/workflows/` or
  `scripts/night/`. Only `.claude/night/` is yours to write.
- Do anything the slice lists under **Out of scope**, or that the slice doesn't mention.
