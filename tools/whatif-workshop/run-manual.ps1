# Manual test launcher (WI-015): starts the localhost Workshop server from the what_if main checkout when nothing answers on the port, waits for /v0/health,
# then starts the client at floor 0 (4 m in front of elevator e1). Close the player (Alt+F4); the server window stays open, close it yourself.
# Usage: run-manual.ps1 [-Port 5280] [-Floor 0] [-WhatIfRepo D:/workspace/what_if]
param([int]$Port = 5280, [int]$Floor = 0, [string]$WhatIfRepo = 'D:/workspace/what_if')
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$url = "http://127.0.0.1:$Port"
function Test-Server { try { (Invoke-WebRequest "$url/v0/health" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { $false } }
if (-not (Test-Server)) {
    $state = Join-Path $root 'artifacts/wi015/server-state'; New-Item -ItemType Directory -Force $state | Out-Null
    Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $WhatIfRepo 'tools/whatif-workshop/run-server.ps1'), '-Port', "$Port", '-StateDir', $state)
    for ($i = 0; $i -lt 60 -and -not (Test-Server); $i++) { Start-Sleep -Seconds 2 }
    if (-not (Test-Server)) { "server did not start on $url"; exit 1 }
}
& "$PSScriptRoot/run-client.ps1" -Server $url -Floor $Floor -Windowed -Wait
