# Phase 1 of the shared asset store (ADR-018, D-047, WI-063): directory junctions inside D:/workspace/shared-assets
# onto the data that physically lives in the paused sibling checkout today. Nothing is moved, copied or deleted; that checkout is only read.
#
#   <Store>/thirdparty/<asset-id>/files  ->  <Source>/assets/thirdparty/<asset-id>/files   (every asset that has files/ there)
#   <Store>/opendata                     ->  <Source>/temp/opendata
#
# Idempotent: a link that already points at the right target is "ok" and untouched; a free place whose target exists gets a junction;
# an existing real directory, a link with another target or a missing target is reported and never changed.
# Usage:  powershell -NoProfile -ExecutionPolicy Bypass -File tools/assets/link-store.ps1 [-DryRun] [-Store D:/workspace/shared-assets] [-Source <checkout>]
#         -Source default = python tools/assets/store_paths.py --legacy-source (the one place that names the checkout, ADR-018 / hygiene rule)
# Exit 0 = every wanted link is ok/created (or planned in -DryRun), 1 = at least one CONFLICT, 2 = source missing.
# Removing a link later: cmd /c rmdir <link>   (NEVER Remove-Item -Recurse: it can walk through the junction into the data).
param(
    [switch]$DryRun,
    [string]$Store = 'D:/workspace/shared-assets',
    [string]$Source = ''
)
$ErrorActionPreference = 'Stop'

function Norm([string]$p) { return ([System.IO.Path]::GetFullPath($p)).TrimEnd('\', '/') }

if (-not $Source) {
    $out = @(& python -X utf8 (Join-Path $PSScriptRoot 'store_paths.py') --legacy-source)
    $rc = $LASTEXITCODE
    $Source = if ($out.Count -gt 0) { [string]$out[0] } else { '' }
    if ($rc -ne 0 -or -not $Source) { Write-Host 'link-store: store_paths.py --legacy-source failed'; exit 2 }
}
$Store = Norm $Store
$Source = Norm $Source
$srcThird = Join-Path $Source 'assets\thirdparty'
if (-not (Test-Path -LiteralPath $srcThird -PathType Container)) {
    Write-Host "link-store: source not found: $srcThird"
    exit 2
}

$wanted = @()   # @{ Link; Target; Name }
foreach ($d in (Get-ChildItem -LiteralPath $srcThird -Directory | Sort-Object Name)) {
    if ($d.Name -notmatch '^[a-z0-9][a-z0-9_-]*$') { continue }
    $files = Join-Path $d.FullName 'files'
    if (Test-Path -LiteralPath $files -PathType Container) {
        $wanted += @{ Link = (Join-Path $Store "thirdparty\$($d.Name)\files"); Target = $files; Name = "thirdparty/$($d.Name)/files" }
    }
    else {
        Write-Host ("NOSRC    thirdparty/{0}/files (no files/ in source: nothing to link)" -f $d.Name)
    }
}
$od = Join-Path $Source 'temp\opendata'
if (Test-Path -LiteralPath $od -PathType Container) {
    $wanted += @{ Link = (Join-Path $Store 'opendata'); Target = $od; Name = 'opendata' }
}
else {
    Write-Host 'NOSRC    opendata (temp/opendata missing in source)'
}

$counts = @{ ok = 0; created = 0; planned = 0; conflict = 0 }
foreach ($w in $wanted) {
    $link = $w.Link
    $item = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
    if ($item) {
        $isLink = [bool]($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint)
        if ($isLink -and $item.LinkType -eq 'Junction' -and $item.Target) {
            $cur = Norm ([string]($item.Target | Select-Object -First 1))
            if ($cur -ieq (Norm $w.Target)) { Write-Host "ok       $($w.Name)"; $counts.ok++ }
            else { Write-Host "CONFLICT $($w.Name): junction points at $cur, wanted $($w.Target) (left unchanged)"; $counts.conflict++ }
        }
        else {
            Write-Host "CONFLICT $($w.Name): $link exists and is not a junction (left unchanged)"
            $counts.conflict++
        }
        continue
    }
    if ($DryRun) {
        Write-Host "plan     $($w.Name): junction $link -> $($w.Target)"
        $counts.planned++
        continue
    }
    $parent = Split-Path -Parent $link
    if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent | Out-Null }
    New-Item -ItemType Junction -Path $link -Target $w.Target | Out-Null
    Write-Host "created  $($w.Name): junction $link -> $($w.Target)"
    $counts.created++
}
Write-Host ("link-store{0}: {1} ok, {2} created, {3} planned, {4} conflict" -f $(if ($DryRun) { ' (dry run)' } else { '' }), $counts.ok, $counts.created, $counts.planned, $counts.conflict)
if ($counts.conflict -gt 0) { exit 1 }
exit 0
