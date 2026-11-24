# Starts the Workshop client player (WI-015). The localhost server must already run (tools/whatif-workshop/run-server.ps1 in the what_if repo); without it
# the player shows the error screen with the command to start it.
# Usage: run-client.ps1 [-Server http://127.0.0.1:5280] [-Floor 0] [-Exe <path>] [-Windowed] [-Extra '--workshop-demo <dir>']
param([string]$Server = 'http://127.0.0.1:5280', [int]$Floor = 0, [string]$Exe = '', [switch]$Windowed, [string]$Extra = '', [switch]$Wait)
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $Exe) { $Exe = Join-Path $root 'artifacts/wi015/build/WhatIfWorkshop.exe' }
if (-not (Test-Path $Exe)) { "player not built: $Exe (run tools/whatif-workshop/build-client.ps1)"; exit 2 }
$logDir = Join-Path $root 'artifacts/wi015/logs'; New-Item -ItemType Directory -Force $logDir | Out-Null
$a = @('--workshop-server', $Server, '--floor', "$Floor", '-logFile', (Join-Path $logDir 'player.log'))
$a += if ($Windowed) { @('-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0') } else { @('-popupwindow') }
if ($Extra) { $a += ($Extra -split ' ') }
$p = Start-Process $Exe -ArgumentList $a -PassThru
if ($Wait) { $p.WaitForExit(); "player exit=$($p.ExitCode)"; exit $p.ExitCode }
"player started pid=$($p.Id)"
