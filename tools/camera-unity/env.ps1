# Dot-source before any Unity/dotnet call of RG-032: caches and temp stay on D: (C: is nearly full). Copied from tools/game-unity/env.ps1 (not edited there);
# artifacts go to artifacts/rg032 (git-ignored).
. "$PSScriptRoot/../benchmark-unity/env-d.ps1"
. "$PSScriptRoot/../game-unity/measure-lock.ps1"
# ADR-028: one Unity job at a time on the notebook; wait for the slot instead of asking the user (RG-086)
Use-NotebookSlot "$((Split-Path (Resolve-Path "$PSScriptRoot/../..") -Leaf)) unity"
Assert-NoMeasureLock   # no build/test/sync while a measurement series runs
$script:UnityExe = 'D:/Program Files/Unity/Hub/Editor/6000.3.26f1/Editor/Unity.exe'
$script:Root = (Resolve-Path "$PSScriptRoot/../..").Path
$script:Project = Join-Path $script:Root 'engine-unity/NightRacer'
$script:Art = Join-Path $script:Root 'artifacts/rg032'
$script:Exe = Join-Path $script:Art 'camera-build/NightRacerCamera.exe'
New-Item -ItemType Directory -Force "$script:Art/logs" | Out-Null
