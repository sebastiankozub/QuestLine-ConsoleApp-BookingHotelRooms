# SessionStart hook: during a night run, tell each fresh agent where the run stands, so it doesn't have to
# find out. What this prints goes into the agent's context. Outside a night run it prints nothing.
$ErrorActionPreference = 'Stop'
$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { (Resolve-Path "$PSScriptRoot/../..").Path }
$night = Join-Path $root '.claude/night'
if (-not (Test-Path (Join-Path $night 'active'))) { exit 0 }
Set-Location $root

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
$open = Get-ChildItem docs/slices -Directory -ErrorAction SilentlyContinue | Where-Object Name -ne 'archive'
"NIGHT RUN: nobody is at the keyboard. Follow .claude/autonomous.md in place of asking the owner."
"Branch: $branch (the runner owns git; never commit, switch, merge or push)."
if ($open) {
    foreach ($s in $open) {
        $md = Join-Path $s.FullName 'slice.md'
        $todo = if (Test-Path $md) { @(Select-String -Path $md -Pattern '\|\s*\[ \]\s*\|$').Count } else { '?' }
        "Open slice: $($s.Name) ($todo examples not ticked), docs/slices/$($s.Name)/slice.md"
    }
} else {
    'Open slice: none.'
}
$review = Join-Path $night 'review.md'
if (Test-Path $review) { "Review findings to fix first: .claude/night/review.md" }
$blocked = Join-Path $night 'BLOCKED.md'
if (Test-Path $blocked) { "BLOCKED.md exists: the night is stopping.`n$(Get-Content $blocked -Raw)" }
$log = Join-Path $night 'night.log'
if (Test-Path $log) { "Last runner steps:"; Get-Content $log -Tail 5 }
exit 0
