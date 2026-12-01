# Repository hygiene gate (exit 0 = clean). Checks tracked files and files that would be added:
#  - no binaries / build output (dll exe pdb so dylib, bin/ obj/ target/ artifacts/ .vs/), no secrets files (.env, *.pfx, *.key)
#  - no file over 1 MB (raw run data stays local + a SHA-256 list)
#  - no ChatGPT UI junk in research/ (favicons, utm_source=chatgpt.com, images.openai.com)
#  - no research/worker-0N files (W01-W09 drafts, banned by the user 2026-11-24)
#  - no KN5 / Assetto Corsa files (*.kn5, *.acd; NightRacer only, user 2026-11-29, D-045, WI-061), also when force-added
#  - no path into the other project's checkout in *.py|*.ps1|*.cs|*.js|*.mjs except tools/assets/store_paths.py (ADR-018, WI-063)
#  - task_pool.json valid (pool.py validate)
# Simplified from race_game scripts/verify-hygiene.ps1 (Unity rules removed; WI-061 added a KN5 ban instead of race_game's KN5 handling).
. "$PSScriptRoot/_common.ps1"
Exit-OnError {
    Push-Location $script:RepoRoot
    try {
        $files = @(git ls-files --cached --others --exclude-standard) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
        $bad = @()
        foreach ($f in $files) {
            $n = $f.Replace([string][char]92, '/')
            if ($n -like 'research/worker-*') { $bad += "$n : research/worker-0N drafts are banned (user 2026-11-24), only research/gpt is valid" }
            elseif ($n -match '\.(kn5|acd)$') { $bad += "$n : KN5 / Assetto Corsa content is NightRacer only (D-045), never in What If" }
            elseif ($n -match '\.(dll|exe|pdb|so|dylib|pfx|key|pem)$') { $bad += "$n : binary or key file" }
            elseif ($n -match '(^|/)(bin|obj|target|artifacts|\.vs)/') { $bad += "$n : build output" }
            elseif ($n -match '(^|/)\.env(\.|$)' -and $n -notmatch 'example') { $bad += "$n : secrets file" }
            elseif ((Get-Item -LiteralPath $f).Length -gt 1MB) {
                $okLarge = ($n -match '^assets/original/[^/]+/[^/]+/PROVENANCE\.json$' -or ($n -match '^assets/original/([^/]+/[^/]+)/' -and (Test-Path -LiteralPath "assets/original/$($Matches[1])/PROVENANCE.json"))) -and ((Get-Item -LiteralPath $f).Length -le 10MB)
                if (-not $okLarge) { $bad += "$n : larger than 1 MB" }
            }
        }
        foreach ($f in ($files | Where-Object { $_.Replace([string][char]92, '/') -like 'research/*.md' })) {
            if (Select-String -LiteralPath $f -Pattern 'utm_source=chatgpt\.com|images\.openai\.com|google\.com/s2/favicons' -Quiet) { $bad += "$f : ChatGPT UI junk" }
        }
        # ADR-018 / WI-063: no path into the other project's checkout in code. The only allowed place is the resolver (machine locks, ADR-018 point 6);
        # .planning, wiki, decisions and research are history/documentation and are not scanned. The pattern is built in two pieces so this file does not match itself.
        $rgPattern = 'workspace[\\/]race' + '_game'
        foreach ($f in $files) {
            $n = $f.Replace([string][char]92, '/')
            if ($n -match '\.(py|ps1|cs|js|mjs)$' -and $n -ne 'tools/assets/store_paths.py' -and $n -notmatch '^(\.planning|wiki|decisions|research)/') {
                if (Select-String -LiteralPath $f -Pattern $rgPattern -Quiet) { $bad += "$n : path into the other project's checkout; use tools/assets/store_paths.py (ADR-018, shared asset store)" }
            }
        }
        if ($bad.Count -gt 0) { $bad | ForEach-Object { Write-Host "HYGIENE: $_" }; throw "$($bad.Count) hygiene violation(s)" }
        Invoke-Checked python @('-X', 'utf8', 'agent_pool/scripts/pool.py', 'validate')
        Write-Host "verify-hygiene: $($files.Count) files clean."
    }
    finally { Pop-Location }
}
