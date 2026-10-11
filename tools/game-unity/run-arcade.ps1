# Starts the exported release Mono player (build-player.ps1 first) for a windowed MANUAL drive of the playground with the arcade-u2 plugin (RG-025).
# Usage: run-arcade.ps1 [-Exe <NightRacer.exe>] [-OutDir <dir>] [-Plugin arcade-u2] [-Handling <handling.json>]
#   -Handling sets NIGHTRACER_HANDLING_JSON (interim RG-024 carrier) for the player, so a handling variant needs no recompilation.
#   Without -Handling the variable is cleared for the player (compiled defaults). The caller's value is restored afterwards, so nothing leaks into the session.
#   Esc quits and writes <OutDir>/manual.json (the playground report). The drive mode defaults to arcade-u2 anyway; this launcher passes --plugin explicitly.
# Exit code: the player's exit code.
param([string]$Exe = '', [string]$OutDir = '', [string]$Plugin = 'arcade-u2', [string]$Handling = '')
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = Join-Path $script:Art 'build/NightRacer.exe' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg025/arcade' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$handlingPath = ''
if ($Handling) {
    if (-not (Test-Path $Handling)) { throw "handling file not found: $Handling" }
    $handlingPath = (Resolve-Path $Handling).Path
}
$saved = $env:NIGHTRACER_HANDLING_JSON
try {
    $env:NIGHTRACER_HANDLING_JSON = $handlingPath
    $a = @('--plugin', $Plugin, '--playground-report', $OutDir, '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', (Join-Path $OutDir 'arcade-player.log'))
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $p.WaitForExit()
}
finally { $env:NIGHTRACER_HANDLING_JSON = $saved }
"arcade drive ended, exit=$($p.ExitCode); plugin=$Plugin handling=$(if ($handlingPath) { $handlingPath } else { 'compiled defaults' }); report: $(Join-Path $OutDir 'manual.json'); log: $(Join-Path $OutDir 'arcade-player.log')"
exit $p.ExitCode
