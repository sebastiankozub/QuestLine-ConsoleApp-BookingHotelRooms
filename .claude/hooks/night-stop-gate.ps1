# Stop hook: during a night run, an agent that changed code cannot finish while the build has warnings or
# a test is red. Exit 2 sends the failures back and the agent keeps working; exit 0 lets it stop.
# Skips when no code changed since the last green gate, and gives up after 3 refusals in a row (the
# runner's own gate then catches it), so it never loops forever.
$ErrorActionPreference = 'Stop'
$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { (Resolve-Path "$PSScriptRoot/../..").Path }
$night = Join-Path $root '.claude/night'
if (-not (Test-Path (Join-Path $night 'active'))) { exit 0 }
# Only claude -p processes started by night.ps1 (which sets CLAUDE_NIGHT_GATE=1). In the /night workflow the
# Stop hook would fire in the main session and build while agents are editing; there each agent runs the
# gate itself and the workflow runs it again.
if ($env:CLAUDE_NIGHT_GATE -ne "1") { exit 0 }
Set-Location $root

$hookInput = [Console]::In.ReadToEnd() | ConvertFrom-Json
$tries = Join-Path $night 'stop-tries'
$lastGreen = Join-Path $night 'last-green'

$code = @('*.cs', '*.csproj', '*.sln', '*.slnf', '*.props', '*.targets')
$changed = git status --porcelain -- $code
if (-not $changed) { exit 0 }

# A fingerprint of the code as it is now: tracked changes plus untracked file stamps.
$untracked = git ls-files --others --exclude-standard -- $code | ForEach-Object {
    if (Test-Path $_) { "$_ $((Get-Item $_).LastWriteTimeUtc.Ticks)" }
}
$state = (@(git diff HEAD -- $code) + @($untracked)) -join "`n"
$sha = [System.Security.Cryptography.SHA256]::Create()
$hash = [Convert]::ToHexString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($state)))
if ((Test-Path $lastGreen) -and (Get-Content $lastGreen -Raw).Trim() -eq $hash) { exit 0 }

$count = if (Test-Path $tries) { [int](Get-Content $tries -Raw) } else { 0 }
if ($hookInput.stop_hook_active -and $count -ge 3) {
    Remove-Item -Force $tries
    exit 0
}

$result = & pwsh -NoProfile -File (Join-Path $root 'scripts/night/nightctl.ps1') gate | Select-Object -Last 1 | ConvertFrom-Json
if ($result.green) {
    Set-Content -Path $lastGreen -Value $hash -Encoding utf8
    Remove-Item -Force -ErrorAction SilentlyContinue $tries
    exit 0
}

Set-Content -Path $tries -Value ($count + 1) -Encoding utf8
[Console]::Error.WriteLine(@"
Night gate: not done yet. The build must have 0 warnings and every test must pass (try $($count + 1) of 3).
Warnings: $($result.warnings)
$($result.summary)
Full output: .claude/night/gate.txt. Fix the code, not the tests.
"@)
exit 2
