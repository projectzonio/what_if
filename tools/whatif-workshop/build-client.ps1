# Builds the Workshop client player (WI-015): syncs every DLL the game assembly needs (tools/game-unity/sync-sdk.ps1 includes WhatIf.Workshop.dll),
# then WorkshopBuilder.SetupAndBuild (scene Assets/Scenes/Workshop.unity + release Mono player with ONLY that scene) -> artifacts/wi015/build/WhatIfWorkshop.exe.
# Does not change EditorBuildSettings or any global setting (pattern of tools/camera-unity/build-player.ps1).
# Usage: build-client.ps1 [-BuildOut <dir>]
param([string]$BuildOut = '')
. "$PSScriptRoot/env.ps1"
if (-not $BuildOut) { $BuildOut = Join-Path $script:Art 'build' }
& "$PSScriptRoot/../game-unity/sync-sdk.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/../game-unity/sync-models.ps1"   # Unity deletes the committed .glb.meta of a model that is not synced
$a = @('-batchmode', '-nographics', '-projectPath', $script:Project, '-executeMethod', 'WorkshopBuilder.SetupAndBuild', '-logFile', "$script:Art/logs/build.log", '-buildOut', $BuildOut)
$p = Start-Process $script:UnityExe -ArgumentList $a -PassThru -Wait
"unity batch WorkshopBuilder.SetupAndBuild exit=$($p.ExitCode)"
if ($p.ExitCode -eq 0) {
    . "$PSScriptRoot/build-stamp.ps1"
    $stampInfo = Write-ClientBuildStamp -Root $script:Root -BuildDir $BuildOut
    "build stamp: $($stampInfo.stamp) -> $($stampInfo.stampPath)"
}
exit $p.ExitCode
