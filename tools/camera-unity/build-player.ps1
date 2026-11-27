# Builds the camera test player: sync DLLs + car, CameraBuilder.Setup (CameraTest scene), CameraBuilder.Build -> artifacts/rg032/camera-build/NightRacerCamera.exe
# (release Mono player with ONLY the CameraTest scene), then installs the test plugins into <BuildOut>/Plugins/Physics (RG-022 packaging step).
# Run when no other Unity job is running on the notebook (the user says when, RG-036 S1 series).
param([string]$BuildOut = '')
. "$PSScriptRoot/env.ps1"
if (-not $BuildOut) { $BuildOut = Join-Path $script:Art 'camera-build' }
& "$PSScriptRoot/sync-all.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method CameraBuilder.Setup -Log camera-setup; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method CameraBuilder.Build -Log camera-build -ExtraArgs "-buildOut|$BuildOut"; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& "$PSScriptRoot/../game-unity/package-plugins.ps1" -BuildOut $BuildOut -Ids dummy, testrig, arcade-u2, sim-lite -Clean; exit $LASTEXITCODE
