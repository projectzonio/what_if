# Dot-source before any Unity call of WI-015 (Dílna client). Same notebook slot / cache rules as tools/game-unity/env.ps1; artifacts go to artifacts/wi015 (git-ignored).
. "$PSScriptRoot/../benchmark-unity/env-d.ps1"
. "$PSScriptRoot/../game-unity/measure-lock.ps1"
Use-NotebookSlot "$((Split-Path (Resolve-Path "$PSScriptRoot/../..") -Leaf)) unity"
Assert-NoMeasureLock
$script:UnityExe = 'D:/Program Files/Unity/Hub/Editor/6000.3.26f1/Editor/Unity.exe'
$script:Root = (Resolve-Path "$PSScriptRoot/../..").Path
$script:Project = Join-Path $script:Root 'engine-unity/NightRacer'
$script:Art = Join-Path $script:Root 'artifacts/wi015'
$script:Exe = Join-Path $script:Art 'build/WhatIfWorkshop.exe'
New-Item -ItemType Directory -Force "$script:Art/logs" | Out-Null
