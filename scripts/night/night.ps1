<#
.SYNOPSIS
  Run the slice flow unattended: each phase is a fresh `claude -p` process, and the phases hand over
  through docs/slices/<id>/slice.md and .claude/night/.

.DESCRIPTION
  Per slice: plan (pick the next slice) -> /slice-new -> /slice-implement all -> gate (dotnet build with
  0 warnings + dotnet test, run here, not by an agent) -> review (PASS/FAIL) -> back to implement with the
  findings, up to -MaxTries -> /slice-close -> one commit on the night branch.
  Stops when no slice is eligible, an agent writes .claude/night/BLOCKED.md, a slice fails -MaxTries
  times (its attempt is parked on failed/<id>-<stamp>), -MaxSlices is reached or the clock passes -Until.
  Never pushes unless -Push; never touches master.

.EXAMPLE
  pwsh scripts/night/night.ps1 -MaxSlices 6 -Until 07:00
  pwsh scripts/night/night.ps1 -Milestone M3 -MaxSlices 12
#>
param(
    [int]$MaxSlices = 6,
    [string]$Milestone,
    [int]$MaxTries = 3,
    [string]$Until,
    [string]$Branch,
    [string]$Model,
    [int]$MaxTurns = 150,
    [switch]$Push
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
Set-Location $root
$night = Join-Path $root '.claude/night'
$ctl = Join-Path $PSScriptRoot 'nightctl.ps1'
$log = Join-Path $night 'night.log'
$report = Join-Path $night 'report.md'
$deadline = if ($Until) { $d = [datetime]::Today.Add([timespan]::Parse($Until)); if ($d -lt (Get-Date)) { $d.AddDays(1) } else { $d } }

# Shell is allowed whole: the PreToolUse guard (.claude/hooks/night-guard.ps1) is what limits it.
# No web, no MCP tools.
$tools = 'Read,Edit,Write,MultiEdit,Glob,Grep,Bash,PowerShell,Skill,Agent,TodoWrite'

function Write-Log([string]$Text) {
    $line = "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $Text"
    Write-Host $line
    Add-Content -Path $log -Value $line -Encoding utf8
}

function Invoke-Ctl([string[]]$CtlArgs) {
    $out = & pwsh -NoProfile -File $ctl @CtlArgs
    ($out | Select-Object -Last 1) | ConvertFrom-Json
}

# The one preamble every agent gets, as in the /night workflow; the rules live in .claude/autonomous.md.
$preamble = 'This is a night run: nobody is at the keyboard. Read .claude/autonomous.md first and follow it in place of asking the owner.'

function Invoke-Agent([string]$Phase, [string]$Prompt) {
    Write-Log "  $Phase ..."
    $agentArgs = @('-p', "$preamble`n$Prompt", '--permission-mode', 'acceptEdits', '--allowedTools', $tools, '--max-turns', $MaxTurns)
    if ($Model) { $agentArgs += @('--model', $Model) }
    $started = Get-Date
    "`n===== $Phase  $(Get-Date -Format s) =====" | Add-Content -Path (Join-Path $night 'agents.log') -Encoding utf8
    & claude @agentArgs 2>&1 | Add-Content -Path (Join-Path $night 'agents.log') -Encoding utf8
    Write-Log "  $Phase done in $([int]((Get-Date) - $started).TotalMinutes) min (exit $LASTEXITCODE)"
}

function Test-Blocked { Test-Path (Join-Path $night 'BLOCKED.md') }

function Stop-Slice([string]$Id, [string]$Why) {
    $parked = Invoke-Ctl @('fail', '-Slice', $Id, '-Reason', $Why)
    Write-Log "STOP at ${Id}: $Why. $($parked.message)"
    "- **$Id**: stopped ($Why), attempt on ``$($parked.parked)``" | Add-Content -Path $report -Encoding utf8
}

if (-not (Get-Command claude -ErrorAction SilentlyContinue)) { throw 'claude is not on PATH.' }
New-Item -ItemType Directory -Force $night | Out-Null
$env:CLAUDE_NIGHT_GATE = "1"   # switches on the Stop hook gate in the claude processes started below

$startArgs = @('start'); if ($Branch) { $startArgs += @('-Branch', $Branch) }
$start = Invoke-Ctl $startArgs
if (-not $start.ok) { Write-Host $start.message -ForegroundColor Red; exit 1 }
$Branch = $start.branch
"# Night run $(Get-Date -Format 'yyyy-MM-dd HH:mm') on ``$Branch```n" | Set-Content -Path $report -Encoding utf8
Write-Log "Night run on ${Branch}: up to $MaxSlices slices, $MaxTries tries each$(if ($deadline) { ", no new slice after $deadline" })."

$stopReason = "reached $MaxSlices slices"
try {
    for ($n = 1; $n -le $MaxSlices; $n++) {
        if ($deadline -and (Get-Date) -gt $deadline) { $stopReason = "past $Until"; break }

        # 1. Plan: nightctl next picks the slice from the plan, the same way as the /night workflow.
        $milestoneArgs = if ($Milestone) { @('-Milestone', $Milestone) } else { @() }
        $pick = Invoke-Ctl (@('next') + $milestoneArgs + @('-Since', $start.sha))
        if (-not $pick.ok) { $stopReason = "planner: $($pick.message)"; break }
        Write-Log "Slice $n : $($pick.action) $($pick.slice) ($($pick.milestone)) - $($pick.reason)"
        if ($pick.action -in 'none', 'blocked') { $stopReason = "planner: $($pick.action) - $($pick.reason)"; break }
        $id = $pick.slice
        $folder = Join-Path $root "docs/slices/$id"

        # 2. New slice: shaped and approved by the owner stand-in.
        if ($pick.action -eq 'new') {
            Invoke-Agent "slice-new $id" "/slice-new $id`nFollow the skill's Night run section."
            if (Test-Blocked) { Stop-Slice $id 'blocked in slice-new'; $stopReason = 'blocked'; break }
            if (-not (Test-Path (Join-Path $folder 'slice.md'))) { Stop-Slice $id 'slice-new wrote no slice.md'; $stopReason = 'slice-new failed'; break }
        }

        # 3. Implement -> gate -> review, up to MaxTries.
        $review = Join-Path $night 'review.md'
        Remove-Item -Force -ErrorAction SilentlyContinue $review
        $passed = $false
        for ($try = 1; $try -le $MaxTries; $try++) {
            Invoke-Agent "implement $id #$try" "/slice-implement all`nThe open slice is $id. Follow the skill's Night run section; if .claude/night/review.md exists, fix every finding in it first."
            if (Test-Blocked) { break }

            $gate = Invoke-Ctl @('gate', '-Linux')
            if (-not $gate.green) {
                Write-Log "  gate RED (warnings $($gate.warnings))"
                "STATUS: FAIL`nThe runner's gate failed: dotnet build must have 0 warnings, dotnet test must pass on Windows and in WSL's Linux, and scripts/night/style.ps1 must find nothing in the added lines.`n$($gate.summary)`nFull output: .claude/night/gate.txt" |
                    Set-Content -Path $review -Encoding utf8
                continue
            }
            Write-Log "  gate green: $($gate.summary)"

            Remove-Item -Force -ErrorAction SilentlyContinue $review
            Invoke-Agent "review $id #$try" @"
You are the night run's reviewer for slice $id. Do not change any file except .claude/night/review.md.
Review the uncommitted change (git diff HEAD and the untracked files) against docs/slices/$id/slice.md
(goal, examples, approach, out of scope, docs) and CLAUDE.md's conventions (narrowest access, sealed,
XML docs on every public and internal member, docs/user-guide updated when public behaviour changes).
Use the code-review skill at level high for correctness. Look for tests that were bent to pass.
The build and tests are already green; do not rerun them. slice-close comes next and does the closing docs
itself (the design D row, status lines, the plan's tick, the archive): don't report those as missing.
Write .claude/night/review.md: line 1 is exactly "STATUS: PASS" or "STATUS: FAIL", then one line per
finding that must be fixed (file:line, what is wrong, what to do). Nits that don't block: list them under
"Notes for the owner" and still PASS.
"@
            if ((Test-Path $review) -and (Get-Content $review -TotalCount 1) -match '^STATUS: PASS') {
                Write-Log '  review PASS'
                $passed = $true
                break
            }
            Write-Log '  review FAIL (findings in review.md)'
        }
        if (Test-Blocked) { Stop-Slice $id 'blocked'; $stopReason = 'blocked'; break }
        if (-not $passed) { Stop-Slice $id "not green and reviewed after $MaxTries tries"; $stopReason = "$id failed"; break }
        $ownerNotes = Get-Content $review -Raw

        # 4. Close and commit.
        Invoke-Agent "slice-close $id" "/slice-close`nThe slice is $id. Follow the skill's Night run section."
        if (Test-Blocked) { Stop-Slice $id 'blocked in slice-close'; $stopReason = 'blocked'; break }
        if (Test-Path $folder) { Stop-Slice $id 'slice-close did not archive the slice'; $stopReason = 'slice-close failed'; break }
        # Red after close: rerun once (a flaky test), then one fix by an implement agent, then park.
        $gate = Invoke-Ctl @('gate', '-Linux')
        if (-not $gate.green) { Write-Log '  red after slice-close, running the gate again'; $gate = Invoke-Ctl @('gate', '-Linux') }
        if (-not $gate.green) {
            Invoke-Agent "fix $id after close" @"
Slice $id is closed and archived, but the runner's gate is red. Fix the code (not the tests) so it is green.
$($gate.summary)
Full output: .claude/night/gate.txt
If a failing test is outside this slice's change and passes when run alone, it is flaky: make it reliable
without weakening what it checks, and add a line about it to the archived slice's Notes.
Before you finish, run: pwsh scripts/night/nightctl.ps1 gate. It must report green.
"@
            if (-not (Test-Blocked)) { $gate = Invoke-Ctl @('gate', '-Linux') }
        }
        if (-not $gate.green) { Stop-Slice $id 'red after slice-close'; $stopReason = 'red after close'; break }

        $commit = Invoke-Ctl @('commit', '-Slice', $id)
        if (-not $commit.ok) { Stop-Slice $id $commit.message; $stopReason = 'commit failed'; break }
        $archived = Get-ChildItem docs/slices/archive -Directory | Where-Object Name -like "*-$id" | Select-Object -Last 1
        $open = if ($archived) { Select-String -Path (Join-Path $archived.FullName 'slice.md') -Pattern 'Open manual check|Decided overnight|Owner decides' | ForEach-Object { "  - $($_.Line.Trim())" } }
        $addedNote = if ($pick.addedOvernight) { ' **added overnight**: review the decision that filed it' } else { '' }
        "- **$id** ($($pick.milestone)): $($commit.sha), $try tries, linux $($gate.linux)$addedNote" | Add-Content -Path $report -Encoding utf8
        if ($open) { $open | Add-Content -Path $report -Encoding utf8 }
        $notes = ($ownerNotes -split "Notes for the owner:?", 2)[1]
        if ($notes -and $notes.Trim()) { "  - review notes:$($notes.TrimEnd())" | Add-Content -Path $report -Encoding utf8 }
        Write-Log "DONE $id as $($commit.sha)"
    }
}
finally {
    Invoke-Ctl @('finish') | Out-Null
    "`nStopped: $stopReason. Log: .claude/night/night.log, agent output: .claude/night/agents.log" | Add-Content -Path $report -Encoding utf8
    Write-Log "Night run ended: $stopReason"
}

if ($Push) {
    git push -u origin $Branch
    Write-Log "Pushed $Branch"
}
Get-Content $report
