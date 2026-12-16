---
name: night
description: Run the slice flow unattended as a workflow - plan the next slice, slice-new, slice-implement, gate, two reviewers, slice-close, one commit per slice on a night branch - until no slice is eligible, a slice blocks or the cap is reached. Only when the user types /night.
argument-hint: "[milestone, e.g. M3] [max slices] [branch]"
disable-model-invocation: true
---

# Night run (workflow)

Arguments `$ARGUMENTS`, all optional, in any order: a milestone (`M3`: only its slices, in its order, until
it is done), a number of slices (default 12 with a milestone, else 4) and a branch name (default:
`night/<date>` from `master`, or the current branch if it is not `master`).

1. Check `git status --porcelain` is empty. If not, list the files and stop: the run needs a clean tree
   (finish or commit the open work first).
2. Call the Workflow tool with `scriptPath: ".claude/workflows/night.js"` and
   `args: { milestone: "<M# or empty>", maxSlices: <n or omit>, maxTries: 3, branch: "<branch or empty>" }`.
   Tell the user it runs in the background and that `/workflows` shows it live.
3. When it returns, report from its result and from `.claude/night/night.log`:
   - each slice done: id, milestone, commit, tries, the Linux gate's state, open manual checks, owner
     decisions (`ownerDecisions`, ask about each one), reviewers' notes; mark a slice with `addedOvernight` as **added overnight**, so the owner reviews the decision
     that filed it (which review, and whether it belongs in this milestone) and not only its code,
   - why it stopped; if `.claude/night/BLOCKED.md` exists, quote its question for the owner,
   - the branch, and that nothing was pushed or merged.
4. If the workflow dies midway, `.claude/night/active` may be left behind: run
   `pwsh scripts/night/nightctl.ps1 finish` to switch night mode off, then offer to resume the workflow
   with `resumeFromRunId`.
