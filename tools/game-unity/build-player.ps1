# Full Phase A build: sync SDK + plugin host + car, GameBuilder.Setup, GameBuilder.Build -> artifacts/rg030/build/NightRacer.exe (release Mono player),
# then the RG-022 packaging step installs the first-party plugins into <BuildOut>/Plugins/Physics/<id>/ (the player has none compiled in).
# Usage: build-player.ps1 [-BuildOut <dir>] [-Plugins dummy,testrig,arcade-u2,sim-lite,carbon-drift] [-NoPlugins]
#   -NoPlugins leaves Plugins/Physics empty (the RG-022 post-build loading proof starts there; the drive then refuses to start).
# RG-134: Setup + Build in ONE editor launch (GameBuilder.SetupAndBuild); skipped when the input key (Unity version, arguments, content hashes of Assets / ProjectSettings /
# Packages) equals <BuildOut>/build-key.json and the exe exists; -Force always builds. Plugin packaging runs every time (its inputs are outside the Unity project).
param([string]$BuildOut = '', [string[]]$Plugins = @('dummy', 'testrig', 'arcade-u2', 'sim-lite', 'carbon-drift'), [switch]$NoPlugins, [switch]$Force)
. "$PSScriptRoot/env.ps1"
. "$PSScriptRoot/sync-common.ps1"
if (-not $BuildOut) { $BuildOut = Join-Path $script:Art 'build' }
& "$PSScriptRoot/sync-sdk.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/sync-car.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
$exe = Join-Path $BuildOut 'NightRacer.exe'
$keyArgs = "GameBuilder.SetupAndBuild buildOut=$BuildOut"
$key = Get-BuildInputKey -Project $script:Project -UnityVersion '6000.3.26f1' -Arguments $keyArgs
if (-not $Force -and (Test-BuildSkip -BuildOut $BuildOut -Exe $exe -Key $key)) { }
else {
    & "$PSScriptRoot/unity-batch.ps1" -Method GameBuilder.SetupAndBuild -Log build -ExtraArgs "-buildOut|$BuildOut"; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    # the key is taken AFTER the build: Setup rewrites scenes / materials in Assets, so the next run's pre-build key matches this one when nothing else changed
    Save-BuildKey -BuildOut $BuildOut -Key (Get-BuildInputKey -Project $script:Project -UnityVersion '6000.3.26f1' -Arguments $keyArgs)
}
if ($NoPlugins) { & "$PSScriptRoot/package-plugins.ps1" -BuildOut $BuildOut -Ids @() -Clean; exit $LASTEXITCODE }
& "$PSScriptRoot/package-plugins.ps1" -BuildOut $BuildOut -Ids $Plugins -Clean; exit $LASTEXITCODE
