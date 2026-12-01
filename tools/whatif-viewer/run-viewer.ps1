# RG-179: What If planet viewer runs v1..v6 on the notebook (wraps run-player.ps1; the player is artifacts/whatif/build/WhatIf.exe from build-player.ps1, RG-237).
# RG-237: -Exe <player> runs another player with the same arguments (A/B against an older build).
# Usage: run-viewer.ps1 -Row fly|drive|seams|shots|manual|walk (RG-188)|orbit|oshots|roads|roadcheck|fly-plane|plane-check|reentry|reentry-check (RG-190) [-Preset max|low] [-Spawn p1] [-Emit own|shared] [-Bake main|thread] [-Empty] [-Duration 300] [-Stamp <label>] [-Extra '--planet-...']
# WI-061: the -Car option (a NightRacer-only car through race_game's sandbox player) was removed; the planet player always uses the original placeholder car.
# Reports: artifacts/whatif-viewer/<stamp>/ (player report kn5-stream-<series>.json, planet-<series>.json, frame csv, run-*.os.json with GPU memory, shots-<series>/).
param([ValidateSet('fly', 'drive', 'seams', 'shots', 'manual', 'walk', 'orbit', 'oshots', 'roads', 'roadcheck', 'houses', 'fly-plane', 'plane-check', 'reentry', 'reentry-check', 'veg-season-check')][string]$Row = 'fly', [ValidateSet('max', 'low')][string]$Preset = 'max', [string]$Spawn = 'p1',
    [ValidateSet('own', 'shared')][string]$Emit = 'own', [ValidateSet('main', 'thread')][string]$Bake = 'thread', [switch]$Empty, [double]$Duration = 300, [double]$Warmup = 10,
    [string]$Stamp = '', [string]$Extra = '', [int]$TimeoutS = 1500, [string]$PlaneStart = '', [string]$PlaneScript = '', [switch]$Borderless, [string]$Exe = '')
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $Stamp) { $Stamp = Get-Date -Format 'yyyyMMdd-HHmmss' }
$dir = Join-Path $root "artifacts/whatif-viewer/$Stamp"; New-Item -ItemType Directory -Force $dir | Out-Null
$scriptTag = if ($Row -eq 'plane-check' -and -not $PlaneScript) { 'trim' } else { $PlaneScript }
$series = "$Row-$Preset-$Spawn-$Emit-$Bake" + $(if ($scriptTag) { "-$scriptTag" } else { '' }) + $(if ($Borderless) { '-borderless' } else { '' }) + $(if ($Empty) { '-empty' } else { '' })
$run = switch ($Row) { 'seams' { 'shots' } 'shots' { 'shots' } 'oshots' { 'shots' } 'roads' { 'shots' } 'roadcheck' { 'shots' } 'houses' { 'shots' } 'walk' { 'manual' } 'plane-check' { 'fly-plane' } 'reentry-check' { 'reentry' } default { $Row } }
$presetFile = if ($Borderless) { Join-Path $PSScriptRoot "presets/borderless/planet-$Preset.json" } else { Join-Path $PSScriptRoot "presets/planet-$Preset.json" }
$userExtra = $Extra; $px = "--stream-map planet --stream-run $run --planet-spawn $Spawn --planet-emit $Emit --planet-bake $Bake --graphics-lab $presetFile --duration $Duration --warmup $Warmup"
if ($Row -eq 'seams') { $px += ' --planet-do seams' } elseif ($Row -eq 'shots') { $px += ' --planet-do shots' } elseif ($Row -eq 'oshots') { $px += ' --planet-do orbit' } elseif ($Row -eq 'roads') { $px += ' --planet-do roads' } elseif ($Row -eq 'roadcheck') { $px += ' --planet-do roadcheck' } elseif ($Row -eq 'houses') { $px += ' --planet-do houses' } elseif ($Row -eq 'walk') { $px += ' --planet-script walk' } elseif ($Row -eq 'reentry-check') { $px += ' --reentry-script check' }
if ($PlaneStart) { $px += " --plane-start $PlaneStart" }
if ($scriptTag) { $px += " --plane-script $scriptTag" }
if ($Borderless) { $px += ' --planet-windowed 1' }
if ($Empty) { $px += ' --planet-empty 1' }
if ($userExtra) { $px += " $userExtra" }  # RG-186: PowerShell variables are case-insensitive, the old local $extra overwrote the -Extra parameter
$win = if ($Borderless -or ($Row -in 'seams', 'shots', 'manual', 'walk', 'oshots', 'roads', 'roadcheck', 'houses', 'fly-plane', 'reentry', 'veg-season-check') -or ($Row -eq 'plane-check' -and $scriptTag -eq 'shots')) { '-Windowed' } else { '' }
$a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File')
$a += (Join-Path $PSScriptRoot 'run-player.ps1')
$a += @('-Series', $series, '-ReportDir', $dir, '-TimeoutS', "$TimeoutS", '-PlayerExtra', $px)
if ($win) { $a += $win }
if ($Exe) { $a += @('-Exe', $Exe) }
& powershell @a
exit $LASTEXITCODE
