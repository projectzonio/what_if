# RG-173: region build profile (rows b2-b4) and, optionally, the drive-4x run for the gen0 rate (row b3), under the measurement lock (waits max 120 min).
# Usage: run-profile.ps1 -Label before|after [-Out <dir>] [-Compare <dir with hashes-before.txt/sectors-before.txt>] [-Drive]
# Raw output: artifacts/whatif-runtime/rg173-<Label>-<stamp>/ (git-ignored). Same machine session: run before and after back to back.
param([Parameter(Mandatory)][string]$Label, [string]$Out, [string]$Compare, [switch]$Drive, [string]$Path = 'ocean', [switch]$NoProfile, [int]$DriveSeconds = 300)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
. "$repo/tools/game-unity/measure-lock.ps1"
$player = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'NightRacer*' -and $_.ProcessName -notlike '*Tests*' }
if ($player) { throw "a NightRacer process is running ($($player[0].ProcessName)); not measuring while a player is open" }
$waitUntil = (Get-Date).AddMinutes(120)
while ((Get-MeasureLock) -and "$((Get-MeasureLock).pid)" -ne $env:NR_MEASURE_LOCK_PID -and (Get-Date) -lt $waitUntil) { Start-Sleep -Seconds 5 }
if (-not $Out) { $Out = Join-Path $repo ("artifacts/whatif-runtime/rg173-$Label-" + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
New-Item -ItemType Directory -Force $Out | Out-Null
$own = Enter-MeasureLock "RG-173 region build profile $Label"
try {
    Push-Location $repo
    & dotnet build src/WhatIf.Planet.Runtime.Experiment -c Release --nologo -v q 2>&1 | Tee-Object (Join-Path $Out 'build.log')
    if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }
    $dll = Join-Path $repo 'artifacts/bin/WhatIf.Planet.Runtime.Experiment/release/WhatIf.Planet.Runtime.Experiment.dll'
    $extra = @('--label', $Label); if ($Compare) { $extra += @('--compare', $Compare) }
    if (-not $NoProfile) {
        & dotnet $dll profile $Out @extra 2>&1 | Tee-Object (Join-Path $Out 'profile.log')
        if ($LASTEXITCODE -ne 0) { throw "profile failed ($LASTEXITCODE)" }
    }
    if ($Drive) {
        $d = Join-Path $Out 'drive'; New-Item -ItemType Directory -Force $d | Out-Null
        $a = @('--path', $Path); if ($DriveSeconds -ne 300) { $a += @('--seconds', "$DriveSeconds") }
        & dotnet $dll drive $d @a 2>&1 | Tee-Object (Join-Path $Out 'drive.log')
        if ($LASTEXITCODE -ne 0) { throw "drive failed ($LASTEXITCODE)" }
        & dotnet $dll verify $d 2>&1 | Tee-Object (Join-Path $Out 'verify.log')
    }
    Get-ChildItem $Out -File -Recurse | Where-Object { $_.Extension -in '.csv', '.log', '.txt' -and $_.Name -ne 'sha256.txt' } | Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $($_.Path -replace [regex]::Escape($Out + '\'), '')" } | Set-Content (Join-Path $Out 'sha256.txt')
    Write-Host "raw output: $Out"
}
finally { Pop-Location; if ($own) { Exit-MeasureLock } }
