# Dot-source before any Unity call of WI-015 (Dílna client). Same notebook slot / cache rules as tools/game-unity/env.ps1; artifacts go to artifacts/wi015 (git-ignored).
. "$PSScriptRoot/../benchmark-unity/env-d.ps1"
. "$PSScriptRoot/../game-unity/measure-lock.ps1"
# WI-076: a caller that runs the built player (measure-reality1*.ps1) sets $RequireClientBuildStamp = $true (and may have an $AllowStaleBuild switch)
# before dot-sourcing; the stamp is then checked BEFORE the slot lock is taken, so a rejected build leaves no .git/nightracer-slot.lock behind.
# build-client.ps1 does not set it (it creates the stamp).
$script:Root = (Resolve-Path "$PSScriptRoot/../..").Path
$script:Art = Join-Path $script:Root 'artifacts/wi015'
$script:Exe = Join-Path $script:Art 'build/WhatIfWorkshop.exe'
if ((Get-Variable -Name RequireClientBuildStamp -ValueOnly -ErrorAction SilentlyContinue) -eq $true) {
    if (-not (Test-Path $script:Exe)) { throw "player not built: $script:Exe (run build-client.ps1)" }
    . "$PSScriptRoot/build-stamp.ps1"
    $script:StampCheck = Test-ClientBuildStamp -Root $script:Root -BuildDir (Split-Path -Parent $script:Exe)
    $allowStale = (Get-Variable -Name AllowStaleBuild -ValueOnly -ErrorAction SilentlyContinue)
    if ($script:StampCheck.status -eq 'ok') { "Build stamp: $($script:StampCheck.expectedStamp) ok" }
    elseif ($allowStale) { Write-Warning (Format-ClientBuildStampMessage $script:StampCheck); "Build stamp: $($script:StampCheck.expectedStamp) stale-allowed ($($script:StampCheck.status))" }
    else { throw (Format-ClientBuildStampMessage $script:StampCheck) }
}
Use-NotebookSlot "$((Split-Path (Resolve-Path "$PSScriptRoot/../..") -Leaf)) unity"
Assert-NoMeasureLock
$script:UnityExe = 'D:/Program Files/Unity/Hub/Editor/6000.3.26f1/Editor/Unity.exe'
$script:Root = (Resolve-Path "$PSScriptRoot/../..").Path
$script:Project = Join-Path $script:Root 'engine-unity/WhatIf'
$script:Art = Join-Path $script:Root 'artifacts/wi015'
$script:Exe = Join-Path $script:Art 'build/WhatIfWorkshop.exe'
New-Item -ItemType Directory -Force "$script:Art/logs" | Out-Null
