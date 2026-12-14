---
name: night-prep
description: Prepare a Commandeer milestone for an unattended night run - read its open slices, list only the decisions the docs leave open, ask the owner in batches, record the answers as a design decision row, plan rows and MVP sample lines, commit, then offer /night. Use for "prepare M4 for the night", "settle M4's decisions", "night prep".
argument-hint: "<milestone, e.g. M4> [max slices]"
---

# Prepare a milestone for a night run

Milestone from the arguments: `$ARGUMENTS` (first word, `M<n>`; an optional number is the slice cap passed
to `/night` later). Without a milestone, take the first one in section 4 of
`docs/commandeer-implementation-plan.md` whose checklist (section 7) still has unticked slices, and say so.

This is a day skill: the owner is at the keyboard. Write no code. The goal is that no night agent has to
guess or block (`.claude/autonomous.md`, "Never decide a question that only the owner can answer").

## 1. Read

- `.claude/autonomous.md` and `docs/lessons.md`.
- The milestone's row in section 4 (its slices, in order, and its check) and its checklist in section 7:
  the open slices are the unticked ones. Read each open slice's row in section 3 whole, and the rows of
  its dependencies when they are open too.
- `docs/commandeer-framework-design.md`: section 9 (Decisions; note the last D number) and the open
  questions; then search by the slices' keywords for the matching sections. Don't read it whole.
- `docs/commandeer-mvp-samples.md`: the sections the milestone's check links to.
- The user-guide pages and code the open slices touch, only as far as needed to see what is already
  decided by existing behaviour.
- `git status --porcelain`: note anything uncommitted; the commit in step 4 takes only the doc files.

## 2. List the gaps

Per open slice, list only what the docs don't already answer. Skip a slice whose row answers everything
and say so in one line. Look for:

- public API names (types, methods, options, extension names) the night would have to invent,
- switches, their values and misuse rules; exit codes; exact message texts,
- platform differences (Windows vs Linux: pipes, permissions, paths, identities),
- security choices: what is refused, by whom, and how it is audited,
- what each CI job can test, and which tests need a platform, a second process or a second account,
- new packages (anything beyond a Microsoft `System.*` / `Microsoft.Extensions.*` one blocks the night),
- manual checks that could become automated tests, and which must stay manual,
- a slice of size L that the row doesn't accept as L (it needs a split, which only the owner decides),
- "decide whether ..." or "or" choices left inside a row (a review leftover often says "do X, or say so in
  the docs").

Don't ask about what slice-new can settle from an earlier decision: the night does that itself and notes it.

## 3. Ask

Use `AskUserQuestion`, at most 4 questions per batch, 2 to 4 options each. Put the recommended option
first with "(Recommended)" and the reason in its description; give message texts and codes verbatim in
the options so the answer can be copied into the docs. When an answer opens a follow-up (a new switch
needs its rules), ask it in the next batch. Stop when every gap has an answer.

## 4. Record and commit

Edit with a script or the edit tool, keeping the files' UTF-8 and CRLF (lessons: "Python edits on
Windows").

- **Design section 9:** one new row, the next D number, titled after the milestone's open slices, holding
  every answer grouped by slice, ending with "Decided before the <milestone> night run (<date>)" and a
  short reason column. A decision that changes an earlier D row adds a pointer to the new row there
  rather than rewriting it.
- **Plan section 3:** append to each affected row's Content "Decided before the <milestone> night run
  (design D<n>): ..." with the answers that slice needs, and extend its "Done when" with the tests the
  answers add.
- **MVP samples:** a short paragraph under the section the answer changes (a new switch, message or code
  a reader of that section would see).
- Check `git diff --stat` touches only those docs, then commit them alone (`git add` the files by name)
  with a message in the repository's style: "Settle <milestone>'s open decisions before the night run,
  so night agents build <slices> without guessing: design D<n> (...), the plan's <slices> rows and MVP
  samples <sections>." plus the co-author trailer.

## 5. Hand over

Show the owner the decision list per slice (a few lines each, no repetition of the docs), the commit, and
whether the tree is clean. Ask once whether to start `/night <milestone> <cap>` on the current branch.
Start it only on a yes; `/night` checks the clean tree itself.
