# Run from the portable package. -Check drives the same tour and captures six frames.
param([switch]$Check)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'NightRacerKn5.exe'
$preset = Join-Path $PSScriptRoot 'presets/planet-demo.json'
$textures = Join-Path $PSScriptRoot 'Content/CC0'
$seasonal = Join-Path $PSScriptRoot 'Content/Seasonal'
$bundle = Join-Path $PSScriptRoot 'RoadMapBundle'
foreach ($path in @($exe, $preset, $textures, $seasonal, $bundle)) {
    if (-not (Test-Path -LiteralPath $path)) { throw "Incomplete demo package: $path" }
}

$runtime = Join-Path $PSScriptRoot 'Runtime'
$report = Join-Path $runtime ('Reports/' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Force -Path $report | Out-Null
$cache = Join-Path $runtime 'RoadMapCache'
$playerLog = Join-Path $report 'player.log'
Write-Host "Reports in $report"
$playerArgs = @(
    '--kn5-test', '--kn5-mode', 'stream', '--kn5-series', 'demo', '--kn5-report', $report,
    '--stream-map', 'planet', '--stream-run', 'manual', '--planet-demo',
    '--planet-version', '1', '--planet-seed', '1', '--planet-spawn', 'p1',
    '--planet-emit', 'own', '--planet-bake', 'thread', '--plugin', 'arcade-u2', '--hud-tach', 'dial',
    '--graphics-lab', $preset, '--planet-ground-tex-dir', $textures,
    '--veg-seasonal-dir', $seasonal,
    '--planet-map-bundle', $bundle, '--planet-map-cache', $cache, '-logFile', $playerLog
)
if ($Check) { $playerArgs += '--planet-demo-check' }
# Windows PowerShell joins ArgumentList elements into a single command line.
$commandLine = ($playerArgs | ForEach-Object { '"' + $_ + '"' }) -join ' '
$player = Start-Process -FilePath $exe -WorkingDirectory $PSScriptRoot -ArgumentList $commandLine -PassThru -Wait
Write-Host "Demo exited with code $($player.ExitCode)"
if ($Check -and $player.ExitCode -eq 0) {
    $shots = @(Get-ChildItem -LiteralPath $report -Filter '*.jpg' -File | Where-Object Length -gt 0)
    if ($shots.Count -ne 6) { throw "Expected six screenshots in $report, found $($shots.Count)" }
}
exit $player.ExitCode
