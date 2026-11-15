# RG-177: anchor spike 1 - variant A (RegionWorld.BuildSurface per level-10 region) vs variant B (WhatIf.Planet.Anchors) on 5 x 5 regions around the RG-169
# blocks A and B (seed 1). Waits for a held measurement lock (max 120 min, ADR-028), then takes it for the whole run; Release build; n5 = 3 separate hash
# processes (forward, reverse request order, 4 threads); then one measure process (rows n1-n4, c1-c2 with -Repeats repeats, top views).
# Raw output: artifacts/whatif-anchors/<stamp>/ (git-ignored); result docs: .planning/race-game/docs/what-if-planet-anchor-spike.{md,csv} (-NoDocs: into the raw folder).
# A Unity editor or NightRacer player running at the same time is recorded in the doc (the timing rows are then not from a quiet notebook).
param([switch]$NoDocs, [int]$Repeats = 3)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
. "$repo/tools/game-unity/measure-lock.ps1"

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$out = Join-Path $repo "artifacts/whatif-anchors/$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
$waitUntil = (Get-Date).AddMinutes(120); $told = $false
while ((Get-MeasureLock) -and "$((Get-MeasureLock).pid)" -ne $env:NR_MEASURE_LOCK_PID -and (Get-Date) -lt $waitUntil) { if (-not $told) { Write-Host "measurement '$((Get-MeasureLock).name)' running; waiting for it to finish (max 120 min)"; $told = $true }; Start-Sleep -Seconds 10 }
$own = Enter-MeasureLock 'RG-177 anchor spike'
function Get-Overlap { @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'Unity*' -or $_.ProcessName -like 'NightRacer*' } | ForEach-Object { $_.ProcessName } | Sort-Object -Unique) -join ', ' }
$sw = [Diagnostics.Stopwatch]::StartNew()
try {
    Push-Location $repo
    $overStart = Get-Overlap
    & dotnet build src/WhatIf.Planet.Anchors.Experiment -c Release --nologo -v q 2>&1 | Tee-Object (Join-Path $out 'build.log')
    if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }
    $dll = Join-Path $repo 'artifacts/bin/WhatIf.Planet.Anchors.Experiment/release/WhatIf.Planet.Anchors.Experiment.dll'
    $sha = (git rev-parse --short HEAD).Trim()
    $dirty = if ((git status --porcelain -- src tools tests) -ne $null) { ' (+ uncommitted changes)' } else { '' }
    $cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
    $plan = (powercfg /getactivescheme) -replace '^.*:\s*', ''
    $hw = "$cpu; $([Environment]::ProcessorCount) logical CPUs; power plan: $plan; dotnet $(& dotnet --version)"

    foreach ($mode in 'forward', 'reverse', 'threads4') {
        & dotnet $dll hash $out $mode 2>&1 | Tee-Object (Join-Path $out "hash-$mode.log")
        if ($LASTEXITCODE -ne 0) { throw "hash $mode failed ($LASTEXITCODE)" }
    }
    $overMid = Get-Overlap
    $md = if ($NoDocs) { Join-Path $out 'result.md' } else { Join-Path $repo '.planning/race-game/docs/what-if-planet-anchor-spike.md' }
    $csv = if ($NoDocs) { Join-Path $out 'result.csv' } else { Join-Path $repo '.planning/race-game/docs/what-if-planet-anchor-spike.csv' }
    $unity = if ($overStart -or $overMid) { "Overlap: [$((@($overStart, $overMid) -join ', ').Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Sort-Object -Unique) -join ', ')] running during the run: NOT a quiet notebook, the timing rows are an upper bound." } else { 'No Unity editor or NightRacer player was running at the start or before the measure process.' }
    & dotnet $dll measure $out --repeats $Repeats --md $md --csv $csv --sha "$sha$dirty" --hw $hw --unity $unity 2>&1 | Tee-Object (Join-Path $out 'measure.log')
    if ($LASTEXITCODE -ne 0) { throw "measure failed ($LASTEXITCODE)" }
    $overEnd = Get-Overlap
    if ($overEnd) { [IO.File]::AppendAllText($md, "`nOverlap at the end of the run: $overEnd.`n") }   # LF only (the repo is LF; Add-Content writes CRLF)
    $sw.Stop()
    [IO.File]::AppendAllText($md, "`nRunner wall time: $([int]$sw.Elapsed.TotalSeconds) s; raw folder artifacts/whatif-anchors/$stamp (git-ignored, sha256.txt lists its files).`n")
    Get-ChildItem $out -File | Where-Object { $_.Name -ne 'sha256.txt' } | Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $($_.Path -replace [regex]::Escape($out + '\'), '')" } | Set-Content (Join-Path $out 'sha256.txt')
    Write-Host "raw output: $out"
}
finally {
    Pop-Location
    if ($own) { Exit-MeasureLock }
}
