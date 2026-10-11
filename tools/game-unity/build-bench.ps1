# Phase B build: sync SDK + bench scene, SetupBenchmark (needs GameBuilder.Setup done), BuildBench -> artifacts/rg030/bench-build/NightRacerBench.exe
param([string]$BuildOut = '')
. "$PSScriptRoot/env.ps1"
if (-not $BuildOut) { $BuildOut = Join-Path $script:Art 'bench-build' }
& "$PSScriptRoot/sync-sdk.ps1" | Out-Null; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/sync-bench-scene.ps1"; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method GameBuilder.SetupBenchmark -Log setup-bench; if ($LASTEXITCODE -ne 0) { exit 1 }
& "$PSScriptRoot/unity-batch.ps1" -Method GameBuilder.BuildBench -Log build-bench -ExtraArgs "-buildOut|$BuildOut"; exit $LASTEXITCODE
