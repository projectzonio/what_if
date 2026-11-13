# RG-172: runs the What If planet streaming runtime experiment (rows t1-t8) on this notebook. Refuses while a NightRacer player runs (a *Tests process is fine);
# WAITS (max 120 min) while another measurement holds the lock (RG-169's runner, a series), then takes it for the whole run; Release build; each scenario in its own
# process one after another (real threads, 60 Hz pacing): drive-4x (300 s) -> verify (fresh process, bit compare) -> cold spawn -> flight (60 s), then the report.
# Raw output: artifacts/whatif-runtime/<stamp>/ (git-ignored, sha256.txt); result docs: .planning/race-game/docs/what-if-planet-runtime.{md,csv}.
# -NoDocs writes result.md/result.csv into the raw folder instead (debug / re-runs by the orchestrator). Keep one full run <= 8 min.
param([switch]$NoDocs, [string[]]$Modes = @('drive-land', 'verify-land', 'cold', 'flight'), [int]$DriveSeconds = 300, [string]$Section)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
. "$repo/tools/game-unity/measure-lock.ps1"
$player = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'NightRacer*' -and $_.ProcessName -notlike '*Tests*' }
if ($player) { throw "a NightRacer process is running ($($player[0].ProcessName)); not measuring while a player is open" }

$waitUntil = (Get-Date).AddMinutes(120); $told = $false
while ((Get-MeasureLock) -and "$((Get-MeasureLock).pid)" -ne $env:NR_MEASURE_LOCK_PID -and (Get-Date) -lt $waitUntil) {
    if (-not $told) { Write-Host "measurement '$((Get-MeasureLock).name)' running; waiting for it to finish (max 120 min)"; $told = $true }
    Start-Sleep -Seconds 5
}
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$out = Join-Path $repo "artifacts/whatif-runtime/$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
$own = Enter-MeasureLock 'RG-173 planet streaming runtime experiment (surface base)'
$sw = [Diagnostics.Stopwatch]::StartNew()
try {
    Push-Location $repo
    & dotnet build src/WhatIf.Planet.Runtime.Experiment -c Release --nologo -v q 2>&1 | Tee-Object (Join-Path $out 'build.log')
    if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }
    $dll = Join-Path $repo 'artifacts/bin/WhatIf.Planet.Runtime.Experiment/release/WhatIf.Planet.Runtime.Experiment.dll'
    $sha = (git rev-parse HEAD).Trim()
    $cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
    $plan = (powercfg /getactivescheme) -replace '^.*:\s*', ''
    $hw = "$cpu; $([Environment]::ProcessorCount) logical CPUs; power plan: $plan; $([Environment]::OSVersion.VersionString); dotnet $(& dotnet --version)"

    foreach ($m in $Modes) {
        # RG-173: 'drive-land' / 'verify-land' = the drive over land (block B regions of RG-169); plain 'drive' = the RG-172 path (open ocean on the surface base)
        $mode = $m -replace '-land$', ''
        $extra = @(); if ($m -like '*-land') { $extra += @('--path', 'land') }
        if ($mode -eq 'drive' -and $DriveSeconds -ne 300) { $extra += @('--seconds', "$DriveSeconds") }
        & dotnet $dll $mode $out @extra 2>&1 | Tee-Object (Join-Path $out "$m.log")
        if ($LASTEXITCODE -ne 0) { throw "$m failed ($LASTEXITCODE)" }
    }
    $sw.Stop()
    $md = if ($NoDocs) { Join-Path $out 'result.md' } else { Join-Path $repo '.planning/race-game/docs/what-if-planet-runtime.md' }
    $csv = if ($NoDocs) { Join-Path $out 'result.csv' } else { Join-Path $repo '.planning/race-game/docs/what-if-planet-runtime.csv' }
    & dotnet $dll report $out $md $csv --sha $sha --hw $hw --wall ([int]$sw.Elapsed.TotalSeconds) --design (Join-Path $PSScriptRoot 'doc-design.md') $(if ($Section) { "--extra"; $Section }) 2>&1 | Tee-Object (Join-Path $out 'report.log')
    Get-ChildItem $out -File | Where-Object { $_.Extension -in '.csv', '.log', '.txt' -and $_.Name -ne 'sha256.txt' } | Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $($_.Path -replace [regex]::Escape($out + '\'), '')" } | Set-Content (Join-Path $out 'sha256.txt')
    Write-Host "raw output: $out"
}
finally {
    Pop-Location
    if ($own) { Exit-MeasureLock }
}
