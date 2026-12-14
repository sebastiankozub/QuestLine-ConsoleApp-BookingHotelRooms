<#
.SYNOPSIS
  The night run's git and gate steps, shared by scripts/night/night.ps1, the /night workflow and the
  Stop hook. Agents never run git themselves during a night run; the runner calls this script.

.DESCRIPTION
  start   [-Branch b]          Check the tree is clean, go to the night branch, switch night mode on.
  gate                         dotnet build (0 warnings) and dotnet test; writes .claude/night/gate.txt.
  commit  -Slice id            Commit everything as the slice's one commit (message from commit-msg.txt).
  fail    -Slice id -Reason r  Park the attempt on failed/<id>-<stamp>, go back to the night branch.
  finish                       Switch night mode off and write the summary line.
  Every verb prints one JSON line last and exits 0 on success, 1 otherwise.
#>
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('start', 'gate', 'commit', 'fail', 'finish')]
    [string]$Verb,
    [string]$Branch,
    [string]$Slice,
    [string]$Reason = 'stopped'
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
Set-Location $root
$night = Join-Path $root '.claude/night'
New-Item -ItemType Directory -Force $night | Out-Null
$log = Join-Path $night 'night.log'
$trailer = 'Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>'

function Write-NightLog([string]$Text) {
    "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $Text" | Add-Content -Path $log -Encoding utf8
}

function Out-Result([bool]$Ok, [hashtable]$Data) {
    $Data.ok = $Ok
    $Data | ConvertTo-Json -Compress
    if ($Ok) { exit 0 } else { exit 1 }
}

function Get-Branch { (git rev-parse --abbrev-ref HEAD).Trim() }

switch ($Verb) {
    'start' {
        $dirty = git status --porcelain
        if ($dirty) {
            Out-Result $false @{ message = "Working tree is not clean. Commit or stash first:`n$($dirty -join "`n")" }
        }
        $current = Get-Branch
        if (-not $Branch) {
            $Branch = if ($current -in 'master', 'main') { "night/$(Get-Date -Format 'yyyy-MM-dd')" } else { $current }
        }
        if ($Branch -in 'master', 'main') { Out-Result $false @{ message = 'A night run never works on master.' } }
        if ($Branch -ne $current) {
            git show-ref --verify --quiet "refs/heads/$Branch"
            if ($LASTEXITCODE -eq 0) { git switch -q $Branch } else { git switch -q -c $Branch }
            if ($LASTEXITCODE -ne 0) { Out-Result $false @{ message = "Could not switch to $Branch." } }
        }
        Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $night 'BLOCKED.md'), (Join-Path $night 'review.md'),
            (Join-Path $night 'commit-msg.txt'), (Join-Path $night 'last-green'), (Join-Path $night 'stop-tries')
        Set-Content -Path (Join-Path $night 'active') -Value $Branch -Encoding utf8
        Write-NightLog "START on $Branch"
        Out-Result $true @{ branch = $Branch; message = "Night mode on, branch $Branch." }
    }

    'gate' {
        $out = Join-Path $night 'gate.txt'
        $build = dotnet build --nologo 2>&1 | Out-String
        $buildOk = $LASTEXITCODE -eq 0
        $warnings = 0
        if ($build -match '(\d+) Warning\(s\)') { $warnings = [int]$Matches[1] }
        $test = ''
        $testOk = $false
        if ($buildOk -and $warnings -eq 0) {
            $test = dotnet test --nologo --no-build 2>&1 | Out-String
            $testOk = $LASTEXITCODE -eq 0
        }
        "## build`n$build`n## test`n$test" | Set-Content -Path $out -Encoding utf8
        $green = $buildOk -and $warnings -eq 0 -and $testOk
        $counts = ($test -split "`n" | Where-Object { $_ -match '(Passed|Failed)!\s+-' } | ForEach-Object { $_.Trim() }) -join ' | '
        $tail = if ($green) { $counts } else {
            $lines = ("$build`n$test" -split "`n") | Where-Object { $_ -match 'error|warning|Failed|Assert|Expected|But was' }
            ($lines | Select-Object -Last 40) -join "`n"
        }
        Write-NightLog "GATE green=$green warnings=$warnings $counts"
        Out-Result $green @{ green = $green; warnings = $warnings; summary = $tail; log = '.claude/night/gate.txt' }
    }

    'commit' {
        if (-not $Slice) { Out-Result $false @{ message = 'commit needs -Slice.' } }
        if ((Get-Branch) -in 'master', 'main') { Out-Result $false @{ message = 'Refusing to commit on master.' } }
        $msgFile = Join-Path $night 'commit-msg.txt'
        $msg = if (Test-Path $msgFile) { (Get-Content $msgFile -Raw).Trim() } else { "Close $Slice (night run)." }
        if ($msg -notmatch [regex]::Escape($trailer)) { $msg = "$msg`n`n$trailer" }
        $tmp = Join-Path $night 'commit-msg.final.txt'
        Set-Content -Path $tmp -Value $msg -Encoding utf8
        git add -A
        git commit -q -F $tmp
        if ($LASTEXITCODE -ne 0) { Out-Result $false @{ message = 'git commit failed.' } }
        $sha = (git rev-parse --short HEAD).Trim()
        Remove-Item -Force -ErrorAction SilentlyContinue $msgFile, $tmp, (Join-Path $night 'review.md')
        Write-NightLog "COMMIT $Slice $sha"
        Out-Result $true @{ sha = $sha; message = "Committed $Slice as $sha." }
    }

    'fail' {
        if (-not $Slice) { Out-Result $false @{ message = 'fail needs -Slice.' } }
        $homeBranch = Get-Branch
        $parked = "failed/$Slice-$(Get-Date -Format 'yyyyMMdd-HHmm')"
        git switch -q -c $parked
        git add -A
        $msg = "Park the unfinished night attempt at $Slice ($Reason), so the owner can read it in the morning.`n`n$trailer"
        git commit -q --allow-empty -m $msg
        git switch -q $homeBranch
        Write-NightLog "FAIL $Slice parked on $parked : $Reason"
        Out-Result $true @{ parked = $parked; message = "Parked on $parked, back on $homeBranch." }
    }

    'finish' {
        Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $night 'active')
        Write-NightLog "FINISH on $(Get-Branch)"
        Out-Result $true @{ message = 'Night mode off.' }
    }
}
