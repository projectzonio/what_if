# Full Phase A build: sync SDK + test plugins + car, GameBuilder.Setup, GameBuilder.Build -> artifacts/rg030/build/NightRacer.exe (release Mono player).
param([string]$BuildOut = '')
. "$PSScriptRoot/env.ps1"
if (-not $BuildOut) { $BuildOut = Join-Path $script:Art 'build' }
& "$PSScriptRoot/sync-sdk.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/sync-plugins.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/sync-car.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method GameBuilder.Setup -Log setup; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method GameBuilder.Build -Log build -ExtraArgs "-buildOut|$BuildOut"; exit $LASTEXITCODE
