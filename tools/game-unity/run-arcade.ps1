# Starts the exported release Mono player (build-player.ps1 first) for a windowed MANUAL drive of the playground (RG-025; RG-022 plugin selection).
# Usage: run-arcade.ps1 [-Exe <NightRacer.exe>] [-OutDir <dir>] [-Plugin <id>] [-Handling <handling.json>]
#   -Plugin passes `--plugin <id>`; without it the physics settings choose (Settings/physics.default.json = arcade-u2, UserData/physics.json overrides).
#   -Handling passes `--handling <file>` (RG-022): the player hands it to the selected plugin's Initialize through the handling carrier, so a handling
#   variant needs no recompilation. Without it the plugin's manifest config (= its compiled defaults) is used.
#   Esc quits and writes <OutDir>/manual.json (the playground report).
# Exit code: the player's exit code.
param([string]$Exe = '', [string]$OutDir = '', [string]$Plugin = '', [string]$Handling = '')
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = Join-Path $script:Art 'build/NightRacer.exe' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg025/arcade' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$handlingPath = ''
if ($Handling) {
    if (-not (Test-Path $Handling)) { throw "handling file not found: $Handling" }
    $handlingPath = (Resolve-Path $Handling).Path
}
$a = @('--playground-report', $OutDir, '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', (Join-Path $OutDir 'arcade-player.log'))
if ($Plugin) { $a = @('--plugin', $Plugin) + $a }
if ($handlingPath) { $a = @('--handling', $handlingPath) + $a }
$p = Start-Process $Exe -ArgumentList $a -PassThru
$p.WaitForExit()
"arcade drive ended, exit=$($p.ExitCode); plugin=$(if ($Plugin) { $Plugin } else { 'from the physics settings' }) handling=$(if ($handlingPath) { $handlingPath } else { 'manifest config' }); report: $(Join-Path $OutDir 'manual.json'); log: $(Join-Path $OutDir 'arcade-player.log')"
exit $p.ExitCode
