# Dot-source before any Unity/dotnet call for the game project: caches and temp stay on D: (C: is nearly full).
# Reuses the RG-011 cache settings, then points UnityExe at the pinned game editor (ADR-020). Do not edit tools/benchmark-unity.
. "$PSScriptRoot/../benchmark-unity/env-d.ps1"
. "$PSScriptRoot/measure-lock.ps1"
# ADR-028: one Unity job at a time on the notebook; wait for the slot instead of asking the user (RG-086)
Use-NotebookSlot "$((Split-Path (Resolve-Path "$PSScriptRoot/../..") -Leaf)) unity"
Assert-NoMeasureLock   # no build/test/sync while a measurement series runs
$script:UnityExe = 'D:/Program Files/Unity/Hub/Editor/6000.3.26f1/Editor/Unity.exe'
$script:Root = (Resolve-Path "$PSScriptRoot/../..").Path
$script:Project = Join-Path $script:Root 'engine-unity/NightRacer'
if (-not (Test-Path $script:Project)) { $script:Project = Join-Path $script:Root 'engine-unity/WhatIf' }   # RG-237: the project folder after the what_if import (ADR-042)
$script:Art = Join-Path $script:Root 'artifacts/rg030'
New-Item -ItemType Directory -Force "$script:Art/logs" | Out-Null
