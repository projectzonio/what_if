# RG-230 vegetation lab on the notebook (wraps tools/whatif-viewer/run-player.ps1 like run-viewer.ps1; player artifacts/whatif/build/WhatIf.exe, -Exe = another player with the same arguments).
# Usage: run-lab.ps1 -Mode bench|agent|manual [-Preset max|low] [-Lab tools/veg-lab/lab.json] [-Stamp <label>] [-Extra '--grass-quality high'] [-TimeoutS 900]
#   bench  : --planet-veg-lab-bench, 1920x1080 exclusive fullscreen, poses x layer configs + per-species pass -> veglab-<series>.csv/.json, shots-<series>/veglab-<pose>.jpg
#   agent  : --stream-run agent --agent-port --planet-veg-lab, windowed; drive it with tools/agent-port/nr.py --report-dir <dir> (veg.reload, veg.layer, veg.stats, shot ...)
#   manual : --stream-run manual --planet-veg-lab (user ride; spawn on the road strip at the meadow edge heading into the dense forest)
# Reports: artifacts/veg-lab/runs/<stamp>/. Launch non-blocking (run_in_background); run-player.ps1 takes the notebook slot itself.
param([ValidateSet('bench', 'agent', 'manual')][string]$Mode = 'bench', [ValidateSet('max', 'low')][string]$Preset = 'max', [string]$Lab = 'tools/veg-lab/lab.json',
    [string]$Stamp = '', [string]$Extra = '', [int]$TimeoutS = 900, [string]$Resolution = '1920x1080', [string]$Exe = '')
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $Stamp) { $Stamp = "$Mode-$Preset-" + (Get-Date -Format 'yyyyMMdd-HHmmss') }
$dir = Join-Path $root "artifacts/veg-lab/runs/$Stamp"; New-Item -ItemType Directory -Force $dir | Out-Null
$labPath = if ([System.IO.Path]::IsPathRooted($Lab)) { $Lab } else { Join-Path $root $Lab }
if (-not (Test-Path -LiteralPath $labPath)) { "missing lab.json: $labPath"; exit 2 }
$presetFile = Join-Path $root "tools/whatif-viewer/presets/planet-$Preset.json"
$series = "veglab-$Mode-$Preset"
$px = "--stream-map planet --graphics-lab $presetFile"
switch ($Mode) {
    'bench' { $px += " --stream-run fly --planet-veg-lab-bench $labPath" }
    'agent' { $px += " --stream-run agent --agent-port --planet-veg-lab $labPath --kn5-seconds $TimeoutS" }
    'manual' { $px += " --stream-run manual --planet-veg-lab $labPath" }
}
if ($Extra) { $px += " $Extra" }
$a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $root 'tools/whatif-viewer/run-player.ps1'), '-Series', $series, '-ReportDir', $dir, '-TimeoutS', "$TimeoutS", '-Resolution', $Resolution, '-PlayerExtra', $px)
if ($Mode -ne 'bench') { $a += '-Windowed' }
if ($Exe) { $a += @('-Exe', $Exe) }
"veg lab $Mode ($Preset) -> $dir"
& powershell @a
exit $LASTEXITCODE
