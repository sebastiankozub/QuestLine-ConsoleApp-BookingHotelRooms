# PreToolUse hook: during a night run (.claude/night/active exists), refuse the commands and edits the
# rules in .claude/autonomous.md forbid. Exit 2 refuses the call and tells the agent why; exit 0 allows it.
# Outside a night run it does nothing, so day sessions can push, merge and edit as usual.
$ErrorActionPreference = 'Stop'
$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { (Resolve-Path "$PSScriptRoot/../..").Path }
if (-not (Test-Path (Join-Path $root '.claude/night/active'))) { exit 0 }

$hookInput = [Console]::In.ReadToEnd() | ConvertFrom-Json
$tool = $hookInput.tool_name
$in = $hookInput.tool_input

function Deny([string]$Why) {
    [Console]::Error.WriteLine("Night guard refused this: $Why See .claude/autonomous.md. If you cannot go on without it, write .claude/night/BLOCKED.md.")
    exit 2
}

if ($tool -in 'Bash', 'PowerShell') {
    $c = [string]$in.command
    $rules = [ordered]@{
        '\bgit\s+push\b'                                   = 'Pushing is the owner''s call.'
        '\bgit\s+reset\b[^|;&]*--hard'                     = 'git reset --hard throws work away.'
        '\bgit\s+clean\b'                                  = 'git clean deletes untracked work.'
        '\bgit\s+(merge|rebase|cherry-pick)\b'             = 'Merging and rebasing are the owner''s call.'
        '\bgit\s+(commit|switch|stash|tag)\b'              = 'The runner owns git: it commits and switches branches.'
        '\bgit\s+checkout\s+(?!--)\S'                      = 'The runner owns git: no branch checkout. (git checkout -- <file> is fine.)'
        '\bgit\s+branch\s+-[dDmMcCf]'                      = 'The runner owns git branches.'
        '--force\b|\bgit\b[^|;&]*\s-f\b'                   = 'Nothing is forced during a night run.'
        '(\brm\b|\bdel\b|Remove-Item|\bgit\s+rm\b)[^|;&]*Tests?[\\/][^|;&]*\.cs\b' = 'Tests are never deleted.'
    }
    foreach ($pattern in $rules.Keys) {
        if ($c -match $pattern) { Deny $rules[$pattern] }
    }
    $recursiveDelete = $c -match '\brm\s+-[a-zA-Z]*r|\brm\s+-[a-zA-Z]*f[a-zA-Z]*r|Remove-Item\b[^|;&]*-Recurse|\brmdir\b|\brd\s+/s'
    if ($recursiveDelete -and $c -notmatch '([\\/](bin|obj|TestResults)\b|[\\/]Temp[\\/]|scratch|\.claude[\\/]night)') {
        Deny 'Recursive deletes are only allowed in bin, obj, TestResults, temp or .claude/night.'
    }
    exit 0
}

if ($tool -in 'Edit', 'Write', 'MultiEdit', 'NotebookEdit') {
    $path = ([string]$in.file_path) -replace '\\', '/'
    $rel = $path
    $rootSlash = ($root -replace '\\', '/').TrimEnd('/') + '/'
    if ($rel.StartsWith($rootSlash, [StringComparison]::OrdinalIgnoreCase)) { $rel = $rel.Substring($rootSlash.Length) }

    if ($rel -match '^\.claude/(?!night/)' -or $rel -match '^\.github/workflows/' -or $rel -match '^scripts/night/') {
        Deny "$rel is part of the night run's own setup."
    }
    if ($rel -match '(^|/)[^/]*Tests?/.*\.cs$') {
        $text = @($in.new_string, $in.content) + @($in.edits | ForEach-Object { $_.new_string }) -join "`n"
        if ($text -match '\[\s*(Ignore|Explicit)\b|\[\s*Test\s*,\s*(Ignore|Explicit)\b') {
            Deny 'Tests are never switched off with [Ignore] or [Explicit].'
        }
        if ($tool -eq 'Write' -and [string]::IsNullOrWhiteSpace([string]$in.content)) {
            Deny 'Tests are never emptied.'
        }
    }
}
exit 0
