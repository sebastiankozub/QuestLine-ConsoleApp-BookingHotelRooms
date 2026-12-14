<#
.SYNOPSIS
  Checks the lines a change adds for the nits night reviewers keep finding, so the gate catches them
  before a review round does. Only added lines count (git diff HEAD plus untracked files), so old text
  never fails a slice.

.DESCRIPTION
  - A `///` line in a .cs file, or a prose line in docs/user-guide or a README (not a table row or a
    fenced code line), longer than 125 columns: rewrap it near 120 (a few columns of slack keep
    an unlucky word from failing the gate). Plan and design rows are long by design.
  - A `//` comment right above a member or type declaration in a .cs file: the conventions ask for `///`
    docs on every member, private ones included.
  - A class declared `public class` or `internal class` without `sealed`, `static` or `abstract`: classes
    are sealed unless they are designed for inheritance. A class that is meant to be inherited ends its
    declaration line with the comment `// open for inheritance`.
  Prints one finding per line as `path:line: message`, then one JSON line { ok, count }. Exit 0 when
  there is none, 1 otherwise.
#>
param([int]$MaxColumns = 125, [string]$Base = 'HEAD')

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
Set-Location $root

# path -> set of added line numbers (1-based)
$added = @{}
$current = $null
foreach ($l in (git diff $Base -U0 --no-color --no-ext-diff -- '*.cs' '*.md')) {
    if ($l -match '^\+\+\+ b/(.+)$') { $current = $Matches[1]; continue }
    if ($l -match '^\+\+\+ /dev/null') { $current = $null; continue }
    if ($current -and $l -match '^@@ -\S+ \+(\d+)(?:,(\d+))? @@') {
        $start = [int]$Matches[1]; $count = if ($Matches[2]) { [int]$Matches[2] } else { 1 }
        if (-not $added.ContainsKey($current)) { $added[$current] = [System.Collections.Generic.HashSet[int]]::new() }
        for ($i = 0; $i -lt $count; $i++) { [void]$added[$current].Add($start + $i) }
    }
}
foreach ($f in (git ls-files --others --exclude-standard -- '*.cs' '*.md')) {
    $n = (Get-Content -LiteralPath $f).Count
    $added[$f] = [System.Collections.Generic.HashSet[int]]::new()
    for ($i = 1; $i -le $n; $i++) { [void]$added[$f].Add($i) }
}

$findings = [System.Collections.Generic.List[string]]::new()
$declaration = '^\s*(\[.*\]\s*)?(public|internal|private|protected|static|readonly|const|sealed|abstract|override|async|partial|record|class|struct|interface|enum)\b'

foreach ($path in $added.Keys) {
    if (-not (Test-Path -LiteralPath $path)) { continue }
    if ($path -like '.claude/night/*' -or $path -like 'docs/slices/*') { continue }
    $lines = @(Get-Content -LiteralPath $path)
    $isCs = $path.EndsWith('.cs')
    $inFence = $false
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i].TrimEnd("`r")
        $no = $i + 1
        if (-not $isCs -and $line -match '^\s*(```|~~~)') { $inFence = -not $inFence; continue }
        if (-not $added[$path].Contains($no)) { continue }
        $trim = $line.TrimStart()
        if ($isCs) {
            if ($trim.StartsWith('///') -and $line.Length -gt $MaxColumns) {
                $findings.Add("${path}:${no}: doc comment is $($line.Length) columns, rewrap near 120")
            }
            if ($trim.StartsWith('//') -and -not $trim.StartsWith('///')) {
                $j = $i + 1
                while ($j -lt $lines.Count -and $lines[$j].TrimStart().StartsWith('//')) { $j++ }
                if ($j -lt $lines.Count -and $i -eq $j - 1 -and $lines[$j] -match $declaration -and
                    ($i -eq 0 -or -not $lines[$i - 1].TrimStart().StartsWith('//'))) {
                    $findings.Add("${path}:${no}: '//' above a declaration: use '///' docs")
                }
            }
            if ($line -match '^\s*(public|internal)\s+(partial\s+)?class\s' -and $line -notmatch '\b(sealed|static|abstract)\b' -and
                $line -notmatch '//\s*open for inheritance') {
                $findings.Add("${path}:${no}: class is not sealed (or end the line with '// open for inheritance')")
            }
        }
        elseif (($path -like 'docs/user-guide/*' -or $path -like '*README.md') -and -not $inFence -and -not $trim.StartsWith('|') -and $line.Length -gt $MaxColumns -and $trim.Contains(' ')) {
            $findings.Add("${path}:${no}: line is $($line.Length) columns, rewrap near 120")
        }
    }
}

$findings | Sort-Object | ForEach-Object { $_ }
@{ ok = ($findings.Count -eq 0); count = $findings.Count } | ConvertTo-Json -Compress
if ($findings.Count -eq 0) { exit 0 } else { exit 1 }
