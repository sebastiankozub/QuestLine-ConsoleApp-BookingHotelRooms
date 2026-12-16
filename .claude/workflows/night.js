export const meta = {
  name: 'night-slices',
  description: 'Run Commandeer slices unattended: plan, slice-new, implement, gate, two reviewers, close, commit; stop on a block',
  whenToUse: 'Started by the /night skill for an unattended run of the slice flow',
  phases: [
    { title: 'Start', detail: 'nightctl start: clean tree, night branch, night mode on' },
    { title: 'Slices', detail: 'per slice: plan, slice-new, implement, gate, review, close, commit' },
    { title: 'Finish', detail: 'nightctl finish: night mode off' },
  ],
}

// args: { maxSlices?, maxTries?, branch?, milestone? }
const MILESTONE = (args && args.milestone) || ''
const MAX_SLICES = (args && args.maxSlices) || (MILESTONE ? 12 : 4)
const MAX_TRIES = (args && args.maxTries) || 3
const BRANCH = (args && args.branch) || ''

// The one preamble every working agent gets; the rules themselves live in .claude/autonomous.md (no hook adds them).
const NIGHT = 'This is a night run: nobody is at the keyboard. Read .claude/autonomous.md first and follow it in place of asking the owner.'
const CTL = 'pwsh -NoProfile -File scripts/night/nightctl.ps1'

const CTL_RESULT = {
  type: 'object',
  properties: {
    ok: { type: 'boolean' }, message: { type: 'string' }, branch: { type: 'string' }, sha: { type: 'string' },
    parked: { type: 'string' }, green: { type: 'boolean' }, warnings: { type: 'number' }, summary: { type: 'string' },
    style: { type: 'boolean' }, linux: { type: 'string' },
    action: { type: 'string' }, slice: { type: 'string' }, milestone: { type: 'string' }, reason: { type: 'string' },
    addedOvernight: { type: 'boolean' },
  },
  required: ['ok'],
}
const STEP = {
  type: 'object',
  properties: {
    blocked: { type: 'boolean', description: 'true if you wrote .claude/night/BLOCKED.md' },
    summary: { type: 'string', description: 'what you did, in two or three sentences' },
    openManualChecks: { type: 'array', items: { type: 'string' }, description: 'things a person must look at or click' },
    ownerDecisions: { type: 'array', items: { type: 'string' }, description: 'questions only the owner can answer, left open or decided provisionally' },
  },
  required: ['blocked', 'summary'],
}
const REVIEW = {
  type: 'object',
  properties: {
    pass: { type: 'boolean' },
    findings: { type: 'array', items: { type: 'string' }, description: 'must-fix: file:line, what is wrong, what to do' },
    notes: { type: 'array', items: { type: 'string' }, description: 'non-blocking notes for the owner' },
  },
  required: ['pass', 'findings'],
}

// A command step: a small model only runs the command (the workflow has no shell of its own).
const ctl = (verb, label, phase) => agent(
  `Run exactly this command from the repository root, in the foreground with a timeout of 600000 ms (the gate takes several minutes), and return the JSON object on its last line of output, unchanged:\n${CTL} ${verb}\nDo nothing else.`,
  { schema: CTL_RESULT, label, phase, model: 'haiku', effort: 'low' })

phase('Start')
const start = await ctl(`start${BRANCH ? ` -Branch ${BRANCH}` : ''}`, 'start', 'Start')
if (!start || !start.ok) return { stopped: 'start failed', message: start && start.message }
log(`Night run on ${start.branch} at ${start.sha}: ${MILESTONE ? `milestone ${MILESTONE}, ` : ''}up to ${MAX_SLICES} slices, ${MAX_TRIES} tries each.`)

const done = []
let stopped = `reached ${MAX_SLICES} slices`

const park = async (id, why) => {
  const parked = await ctl(`fail -Slice ${id} -Reason "${why.replace(/"/g, "'")}"`, `park ${id}`, 'Slices')
  stopped = `${id}: ${why}${parked && parked.parked ? ` (attempt on ${parked.parked})` : ''}`
  log(`Stopped at ${stopped}`)
}

phase('Slices')
for (let n = 1; n <= MAX_SLICES; n++) {
  // The planner is nightctl next: the same rules for every entry point, read from the plan without an agent.
  const next = await ctl(`next${MILESTONE ? ` -Milestone ${MILESTONE}` : ''} -Since ${start.sha}`, `plan ${n}`, 'Slices')
  if (!next || !next.ok || next.action === 'none' || next.action === 'blocked') {
    stopped = !next ? 'planner failed' : next.ok ? `planner: ${next.action} - ${next.reason}` : `planner: ${next.message}`
    break
  }
  const id = next.slice
  const added = !!next.addedOvernight
  log(`Slice ${n}: ${next.action} ${id} (${next.milestone})${added ? ' [added overnight]' : ''} - ${next.reason}`)

  if (next.action === 'new') {
    const shaped = await agent(
      `${NIGHT}\nRead .claude/skills/slice-new/SKILL.md and follow it for slice ${id}, including its "Night run" section.`,
      { schema: STEP, label: `slice-new ${id}`, phase: 'Slices' })
    if (!shaped || shaped.blocked) { await park(id, 'blocked in slice-new'); break }
  }

  let passed = false, feedback = '', notes = [], tries = 0
  for (let t = 1; t <= MAX_TRIES && !passed; t++) {
    tries = t
    const built = await agent(
      `${NIGHT}\nRead .claude/skills/slice-implement/SKILL.md and follow it with argument "all" for the open slice ${id}, including its "Night run" section.` +
      (feedback ? `\nFirst fix every one of these findings from the last gate or review:\n${feedback}` : '') +
      `\nBefore you finish, run: ${CTL} gate. It must report green.`,
      { schema: STEP, label: `implement ${id} #${t}`, phase: 'Slices' })
    if (!built || built.blocked) break

    // The runner's gate also runs the Linux tests in WSL when an account is set up there (nightctl.ps1, Linux).
    const gate = await ctl('gate -Linux', `gate ${id} #${t}`, 'Slices')
    if (!gate || !gate.green) {
      feedback = `The runner's gate failed (dotnet build must have 0 warnings, dotnet test must pass on Windows and in WSL's Linux, and scripts/night/style.ps1 must find nothing in the added lines):\n${gate ? gate.summary : 'no result'}\nFull output: .claude/night/gate.txt`
      log(`${id} #${t}: gate red`)
      continue
    }

    // Two reviewers with different lenses; the slice passes only if both pass.
    const lenses = [
      'correctness: bugs, missed edge and failure cases, examples in slice.md not really covered, tests bent to pass',
      'scope and conventions: matches slice.md (goal, approach, out of scope, docs), CLAUDE.md conventions (narrowest access, sealed, XML docs on public and internal members, docs/user-guide updated when public behaviour changes)',
    ]
    const reviews = await parallel(lenses.map((lens, i) => () => agent(
      `You are a night-run reviewer for slice ${id}. Change no files. The build and tests are green; don't rerun them.
Review the uncommitted change (git diff HEAD and the untracked files) against docs/slices/${id}/slice.md.
Your lens: ${lens}.
slice-close comes next and does the closing docs itself: the design D row for the overnight decisions, the status
lines, the plan's tick and "Done so far" row, the archive. Don't report those as missing, and a cref or link to the
D row that slice-close adds is fine.
pass is false only for findings that must be fixed before the slice closes; put nits in notes.`,
      { schema: REVIEW, label: `review ${id} #${t}.${i + 1}`, phase: 'Slices' })))
    const valid = reviews.filter(Boolean)
    const must = valid.flatMap(r => r.findings || [])
    notes = valid.flatMap(r => r.notes || [])
    if (valid.length === lenses.length && valid.every(r => r.pass) && must.length === 0) {
      passed = true
    } else {
      feedback = must.length ? must.map(f => `- ${f}`).join('\n') : '- A reviewer did not answer; check the slice against slice.md again.'
      log(`${id} #${t}: review FAIL, ${must.length} findings`)
    }
  }
  if (!passed) { await park(id, `not green and reviewed after ${tries} tries`); break }

  const closed = await agent(
    `${NIGHT}\nRead .claude/skills/slice-close/SKILL.md and follow it for slice ${id}, including its "Night run" section (write the commit message to .claude/night/commit-msg.txt; do not commit). Return what a person must check in openManualChecks and what only the owner can decide in ownerDecisions.` +
    (notes.length ? `\nReviewers' notes for the owner; record the ones still true under Notes in slice.md before archiving:\n${notes.map(x => `- ${x}`).join('\n')}` : ''),
    { schema: STEP, label: `slice-close ${id}`, phase: 'Slices' })
  if (!closed || closed.blocked) { await park(id, 'blocked in slice-close'); break }

  // Red after close: rerun once (a flaky test), then one fix by an implement agent, then park.
  let gate = await ctl('gate -Linux', `gate ${id} after close`, 'Slices')
  if (!gate || !gate.green) {
    log(`${id}: red after slice-close, running the gate again`)
    gate = await ctl('gate -Linux', `gate ${id} after close, again`, 'Slices')
  }
  if (!gate || !gate.green) {
    const fixed = await agent(
      `${NIGHT}\nSlice ${id} is closed and archived, but the runner's gate is red. Fix the code (not the tests) so it is green; the closed slice's docs stay as they are unless the fix changes what they say.\n${gate ? gate.summary : 'no gate result'}\nFull output: .claude/night/gate.txt\nIf a failing test is outside this slice's change and passes when run alone, it is flaky: make it reliable without weakening what it checks, and add a line about it to the archived slice's Notes.\nBefore you finish, run: ${CTL} gate. It must report green.`,
      { schema: STEP, label: `fix ${id} after close`, phase: 'Slices' })
    if (fixed && !fixed.blocked) gate = await ctl('gate -Linux', `gate ${id} after fix`, 'Slices')
  }
  if (!gate || !gate.green) { await park(id, 'red after slice-close'); break }
  const commit = await ctl(`commit -Slice ${id}`, `commit ${id}`, 'Slices')
  if (!commit || !commit.ok) { await park(id, `commit failed: ${commit && commit.message}`); break }

  done.push({ slice: id, milestone: next.milestone, addedOvernight: added, sha: commit.sha, tries, linux: gate.linux || 'not run', openManualChecks: closed.openManualChecks || [], ownerDecisions: closed.ownerDecisions || [], notes })
  log(`${id} done as ${commit.sha}${added ? ' (added overnight: the owner reviews the decision that filed it)' : ''}`)
}

phase('Finish')
await ctl('finish', 'finish', 'Finish')
return { branch: start.branch, done, stopped }
