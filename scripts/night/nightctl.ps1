<#
.SYNOPSIS
  The night run's git and gate steps, shared by scripts/night/night.ps1, the /night workflow and the
  Stop hook. Agents never run git themselves during a night run; the runner calls this script.

.DESCRIPTION
  start   [-Branch b]          Check the tree is clean, go to the night branch, switch night mode on.
  next    [-Milestone M] [-Since sha]
                               Pick the next slice from the plan, without an agent: an open slice folder
                               ("continue"), else the first unticked slice (of -Milestone, in its order; or
                               of the milestones in order, without M11) whose dependencies are ticked
                               ("new"). "none" when nothing is left, "blocked" when BLOCKED.md exists or a
                               dependency outside -Milestone is open. addedOvernight: the plan at -Since has
                               no row for the slice.
  gate    [-Linux]             dotnet build (0 warnings), dotnet test and scripts/night/style.ps1 on the added
                               lines; with -Linux also Commandeer.Ci.slnf's tests in WSL (see Linux below).
                               Writes .claude/night/gate.txt.
  commit  -Slice id            Commit everything as the slice's one commit (message from commit-msg.txt).
  fail    -Slice id -Reason r  Park the attempt on failed/<id>-<stamp>, go back to the night branch.
  finish                       Switch night mode off and write the summary line.
  Every verb prints one JSON line last and exits 0 on success, 1 otherwise.

  Linux: the working tree is copied (rsync, without bin, obj, .git, .vs and what .gitignore leaves out) to ~/guestline of the WSL account
  $env:COMMANDEER_WSL_USER (default commandeer) in $env:COMMANDEER_WSL_DISTRO (default Ubuntu-26.04), and
  dotnet test Commandeer.Ci.slnf runs there, so [Platform("Linux")] tests run before the push. The account
  has the .NET 8 SDK and a secondary group (commandeer-ops) for the operators-group tests. When wsl, the
  distro or the account is missing, the Linux step is skipped and says so; it never turns the gate red.
#>
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('start', 'next', 'gate', 'commit', 'fail', 'finish')]
    [string]$Verb,
    [string]$Branch,
    [string]$Milestone,
    [string]$Since,
    [string]$Slice,
    [string]$Reason = 'stopped',
    [switch]$Linux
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
        $sha = (git rev-parse --short HEAD).Trim()
        Write-NightLog "START on $Branch at $sha"
        Out-Result $true @{ branch = $Branch; sha = $sha; message = "Night mode on, branch $Branch at $sha." }
    }

    'next' {
        $planPath = 'docs/commandeer-implementation-plan.md'
        $plan = Get-Content $planPath -Encoding utf8
        $idPattern = '^[A-Z]\d+[a-z]?$'
        $cells = { param($line) @($line.Trim().Trim('|') -split '\|' | ForEach-Object { $_.Trim() }) }
        $result = { param($action, $id, $ms, $why, $added)
            Out-Result $true @{ action = $action; slice = $id; milestone = $ms; reason = $why; addedOvernight = [bool]$added } }

        if (Test-Path (Join-Path $night 'BLOCKED.md')) { & $result 'blocked' '' '' '.claude/night/BLOCKED.md exists.' $false }

        # Slice rows (section 3): | <id> <name> | content | size | depends on | done when |
        $rows = @{}
        foreach ($line in $plan) {
            if ($line -notmatch '^\| ([A-Z]\d+[a-z]?) ') { continue }
            $c = & $cells $line
            if ($c.Count -lt 5) { continue }
            $id = $Matches[1]
            if ($rows.ContainsKey($id)) { continue }
            $deps = @($c[3] -split '[,\s]+' | Where-Object { $_ -match $idPattern })
            $rows[$id] = @{ name = $c[0]; deps = $deps; done = $c[0] -match '\(done\)' }
        }
        # Checklist (section 7): - [x] <id> ...
        $ticked = @{}
        foreach ($line in $plan) {
            if ($line -match '^- \[([ xX])\] ([A-Z]\d+[a-z]?)\b') { $ticked[$Matches[2]] = $Matches[1] -ne ' ' }
        }
        $isDone = { param($id) ($ticked.ContainsKey($id) -and $ticked[$id]) -or ($rows.ContainsKey($id) -and $rows[$id].done) }
        # Milestones (section 4): | M5 | name | direction | slices, in order | check |
        $milestones = [ordered]@{}
        foreach ($line in $plan) {
            if ($line -notmatch '^\| (M\d+) \|') { continue }
            $m = $Matches[1]
            $c = & $cells $line
            $milestones[$m] = @($c[3] -split ',' | ForEach-Object { ($_.Trim() -split '\s+')[0] } | Where-Object { $_ -match $idPattern })
        }
        $milestoneOf = { param($id) foreach ($m in $milestones.Keys) { if ($milestones[$m] -contains $id) { return $m } }; '' }
        $added = { param($id)
            if (-not $Since) { return $false }
            $old = git show "${Since}:$planPath" 2>$null
            -not ($old -match "^\| $([regex]::Escape($id)) ") }

        $open = @(Get-ChildItem docs/slices -Directory -ErrorAction SilentlyContinue | Where-Object Name -ne 'archive')
        if ($open.Count -gt 1) { & $result 'blocked' '' '' "More than one slice folder is open: $($open.Name -join ', ')." $false }
        if ($open.Count -eq 1) {
            $id = $open[0].Name
            & $result 'continue' $id (& $milestoneOf $id) "The slice folder docs/slices/$id is open." (& $added $id)
        }

        if ($Milestone) {
            if (-not $milestones.Contains($Milestone)) { Out-Result $false @{ message = "No milestone $Milestone in section 4." } }
            $order = $milestones[$Milestone]
        } else {
            $order = @($milestones.Keys | Where-Object { $_ -ne 'M11' } | ForEach-Object { $milestones[$_] })
        }
        foreach ($id in $order) {
            if (& $isDone $id) { continue }
            if (-not $rows.ContainsKey($id)) { & $result 'blocked' $id (& $milestoneOf $id) "$id has no row in section 3." $false }
            $missing = @($rows[$id].deps | Where-Object { -not (& $isDone $_) })
            if (-not $missing) {
                & $result 'new' $id (& $milestoneOf $id) "$id is the first open slice$(if ($Milestone) { " of $Milestone" }) with every dependency ticked." (& $added $id)
            }
            $outside = @($missing | Where-Object { $order -notcontains $_ })
            if ($Milestone -and $outside) {
                & $result 'blocked' $id $Milestone "$id depends on $($outside -join ', '), which is outside $Milestone and not ticked." $false
            }
        }
        $why = if ($Milestone) { "$Milestone done" } else { 'No open slice has every dependency ticked.' }
        & $result 'none' '' $Milestone $why $false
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
        $style = & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'style.ps1') 2>&1 | Out-String
        $styleOk = $LASTEXITCODE -eq 0
        $linuxText = ''
        $linuxOk = $true
        $linuxState = 'not run'
        if ($Linux) {
            $distro = if ($env:COMMANDEER_WSL_DISTRO) { $env:COMMANDEER_WSL_DISTRO } else { 'Ubuntu-26.04' }
            $user = if ($env:COMMANDEER_WSL_USER) { $env:COMMANDEER_WSL_USER } else { 'commandeer' }
            $wslRoot = '/mnt/' + $root.Substring(0, 1).ToLower() + ($root.Substring(2) -replace '\\', '/')
            $env:WSL_UTF8 = '1'   # wsl.exe's own messages in UTF-8, not UTF-16
            $probe = if (Get-Command wsl -ErrorAction SilentlyContinue) {
                wsl -d $distro -u $user -- bash -lc 'command -v dotnet >/dev/null && command -v rsync >/dev/null && echo ready' 2>&1 | Out-String
            } else { 'wsl not found' }
            if ($probe -match 'ready') {
                $script = "set -e; mkdir -p ~/guestline; rsync -a --delete --exclude bin/ --exclude obj/ --exclude .git/ " +
                    "--exclude .vs/ --exclude .claude/night/ --exclude TestResults/ --filter=':- .gitignore' " +
                    "'$wslRoot/' ~/guestline/; cd ~/guestline; " +
                    "dotnet test Commandeer.Ci.slnf --nologo 2>&1"
                $linuxText = wsl -d $distro -u $user -- bash -lc $script 2>&1 | Out-String
                $linuxOk = $LASTEXITCODE -eq 0
                $linuxState = if ($linuxOk) { 'green' } else { 'red' }
            } else {
                $linuxState = "skipped ($distro as $user is not ready: $(($probe -replace "`0", '').Trim() -replace '\s+', ' '))"
            }
        }
        "## build`n$build`n## test`n$test`n## style`n$style`n## linux ($linuxState)`n$linuxText" | Set-Content -Path $out -Encoding utf8
        $green = $buildOk -and $warnings -eq 0 -and $testOk -and $styleOk -and $linuxOk
        $counts = ($test -split "`n" | Where-Object { $_ -match '(Passed|Failed)!\s+-' } | ForEach-Object { $_.Trim() }) -join ' | '
        $tail = if ($green) { "$counts | linux $linuxState" } else {
            $lines = ("$build`n$test`n$linuxText" -split "`n") | Where-Object { $_ -match 'error|warning|Failed|Assert|Expected|But was' }
            $parts = @(($lines | Select-Object -Last 40) -join "`n")
            if (-not $styleOk) { $parts += "Style (scripts/night/style.ps1, added lines only):`n$($style.Trim())" }
            if (-not $linuxOk) { $parts += "Linux tests in WSL failed (section '## linux' of the log)." }
            $parts -join "`n"
        }
        Write-NightLog "GATE green=$green warnings=$warnings style=$styleOk linux=$linuxState $counts"
        Out-Result $green @{ green = $green; warnings = $warnings; style = $styleOk; linux = $linuxState; summary = $tail; log = '.claude/night/gate.txt' }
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
