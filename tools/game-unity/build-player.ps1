# Full Phase A build: sync SDK + plugin host + car, GameBuilder.Setup, GameBuilder.Build -> artifacts/rg030/build/NightRacer.exe (release Mono player),
# then the RG-022 packaging step installs the first-party plugins into <BuildOut>/Plugins/Physics/<id>/ (the player has none compiled in).
# Usage: build-player.ps1 [-BuildOut <dir>] [-Plugins dummy,testrig,arcade-u2,sim-lite,carbon-drift] [-NoPlugins]
#   -NoPlugins leaves Plugins/Physics empty (the RG-022 post-build loading proof starts there; the drive then refuses to start).
param([string]$BuildOut = '', [string[]]$Plugins = @('dummy', 'testrig', 'arcade-u2', 'sim-lite', 'carbon-drift'), [switch]$NoPlugins)
. "$PSScriptRoot/env.ps1"
if (-not $BuildOut) { $BuildOut = Join-Path $script:Art 'build' }
& "$PSScriptRoot/sync-sdk.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/sync-car.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method GameBuilder.Setup -Log setup; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method GameBuilder.Build -Log build -ExtraArgs "-buildOut|$BuildOut"; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if ($NoPlugins) { & "$PSScriptRoot/package-plugins.ps1" -BuildOut $BuildOut -Ids @() -Clean; exit $LASTEXITCODE }
& "$PSScriptRoot/package-plugins.ps1" -BuildOut $BuildOut -Ids $Plugins -Clean; exit $LASTEXITCODE
