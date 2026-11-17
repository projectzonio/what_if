# RG-179: What If planet viewer runs v1..v6 on the notebook (wraps tools/kn5-unity/run-kn5.ps1 -Mode stream; the player takes --stream-map planet).
# Usage: run-viewer.ps1 -Row fly|drive|seams|shots|manual|walk (RG-188: scripted exit/walk/enter/drive check, -Extra '--planet-walk-s 300')|orbit|oshots|roads (RG-183: orbit = descent run, oshots = orbit shots, roads = road shots; -Bake default thread; -Spawn orbit for the descent) [-Preset max|low] [-Spawn p1] [-Emit own|shared] [-Bake main|thread] [-Empty] [-Duration 300] [-Stamp <label>] [-Extra '--planet-...']
# RG-192 rework 1: -Car nsxr|acura|ae86|<folder or .kn5> attaches the user's private KN5 car to the planet player (--car-kn5; same folders as local_tools/graphics-lab/loader.py / run-lab.ps1; local fixture, ADR-022). Default: none (placeholder body).
# Reports: artifacts/whatif-viewer/<stamp>/ (player report kn5-stream-<series>.json, planet-<series>.json, frame csv, run-*.os.json with GPU memory, shots-<series>/).
param([ValidateSet('fly', 'drive', 'seams', 'shots', 'manual', 'walk', 'orbit', 'oshots', 'roads', 'roadcheck')][string]$Row = 'fly', [ValidateSet('max', 'low')][string]$Preset = 'max', [string]$Spawn = 'p1',
    [ValidateSet('own', 'shared')][string]$Emit = 'own', [ValidateSet('main', 'thread')][string]$Bake = 'thread', [switch]$Empty, [double]$Duration = 300, [double]$Warmup = 10,
    [string]$Stamp = '', [string]$Extra = '', [int]$TimeoutS = 1500, [string]$Car = '')
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $Stamp) { $Stamp = Get-Date -Format 'yyyyMMdd-HHmmss' }
$dir = Join-Path $root "artifacts/whatif-viewer/$Stamp"; New-Item -ItemType Directory -Force $dir | Out-Null
$series = "$Row-$Preset-$Spawn-$Emit-$Bake" + $(if ($Empty) { '-empty' } else { '' })
$run = switch ($Row) { 'seams' { 'shots' } 'shots' { 'shots' } 'oshots' { 'shots' } 'roads' { 'shots' } 'roadcheck' { 'shots' } 'walk' { 'manual' } default { $Row } }
$userExtra = $Extra; $px = "--stream-map planet --stream-run $run --planet-spawn $Spawn --planet-emit $Emit --planet-bake $Bake --graphics-lab $(Join-Path $PSScriptRoot "presets/planet-$Preset.json") --duration $Duration --warmup $Warmup"
if ($Row -eq 'seams') { $px += ' --planet-do seams' } elseif ($Row -eq 'shots') { $px += ' --planet-do shots' } elseif ($Row -eq 'oshots') { $px += ' --planet-do orbit' } elseif ($Row -eq 'roads') { $px += ' --planet-do roads' } elseif ($Row -eq 'roadcheck') { $px += ' --planet-do roadcheck' } elseif ($Row -eq 'walk') { $px += ' --planet-script walk' }
if ($Empty) { $px += ' --planet-empty 1' }
$carDirs = @{ nsxr = 'D:/workspace/race_game/temp/SOME1_NSX_2026-02-15/SOME1_NSX_2026-02-15/content/cars/some1_honda_nsx_r_1992' }
if ($Car) { $carPath = if ($carDirs.ContainsKey($Car)) { $carDirs[$Car] } else { $Car }; if (-not (Test-Path -LiteralPath $carPath)) { "missing car: $carPath"; exit 2 }; $px += " --car-kn5 `"$carPath`"" }
if ($userExtra) { $px += " $userExtra" }  # RG-186: PowerShell variables are case-insensitive, the old local $extra overwrote the -Extra parameter
$win = if ($Row -in 'seams', 'shots', 'manual', 'walk', 'oshots', 'roads', 'roadcheck') { '-Windowed' } else { '' }
$a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $root 'tools/kn5-unity/run-kn5.ps1'), '-Mode', 'stream', '-Series', $series, '-ReportDir', $dir, '-SkipFixtureHash', '-NoSummary', '-TimeoutS', "$TimeoutS", '-PlayerExtra', $px)
if ($win) { $a += $win }
& powershell @a
exit $LASTEXITCODE
