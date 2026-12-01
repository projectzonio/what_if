# WI-064 telemetry outcome check (no Unity): builds a `weather` and a `light` unit through the Workshop server, drives them with
# POST /v0/zonio/units/{id}/control ("bme temp 25.5" / "button press") and verifies what GET /v0/zonio/units reports.
# Verdict PASS | FAIL | INVALID RUN -> <RunDir>/telemetry-result.json (exit 0 | 1 | 3). Evidence is read, never assumed:
#   PASS         weather temp == 25.5 (quality ok) AND light relay toggled after "button press" AND the control POSTs are in the request log
#   FAIL         the lab ran but a value is missing / unreadable / unchanged (the check says which and why)
#   INVALID RUN  the lab did not come up (no upstream, server not healthy, canAssemble false, units never online): nothing was measured
# Starts (only when nothing answers there) Zonio viz/server.mjs on -VizPort and WhatIf.Workshop.Server on -ServerPort; stops only what it started.
# Next to a running `run-lab.ps1 -Upstream viz` it attaches to both (ports 4175 / 5280 as in run-lab) and does not stop them.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/telemetry-check.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/telemetry-check.ps1 -Upstream none      # must be INVALID RUN
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/telemetry-check.ps1 -CheckStale        # also stops the own upstream and expects stale
param(
    [ValidateSet('viz', 'none')]
    [string]$Upstream = 'viz',
    [int]$VizPort = 4175,
    [int]$ServerPort = 5280,
    [string]$RunDir = '',
    [int]$TimeoutS = 40,                  # per observation (weather publishes every 5 s, measured WI-064)
    [switch]$CheckStale,                  # own upstream only: stop it, expect telemetryQuality stale within StaleWaitS
    [int]$StaleWaitS = 30,                # 15 s stale timeout + 1 s poll + margin (ZonioTelemetry.StaleTimeoutMs, navrh nezmereno)
    [switch]$NoBuild,
    [string]$RepoRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $RepoRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path }
$vizScript = 'D:\workspace\zonio_app\simulace\fw_twin_cpp\viz\server.mjs'
$serverProj = Join-Path $RepoRoot 'src\WhatIf.Workshop.Server\WhatIf.Workshop.Server.csproj'
$serverDll = Join-Path $RepoRoot 'artifacts\bin\WhatIf.Workshop.Server\release\WhatIf.Workshop.Server.dll'
$dataDir = Join-Path $RepoRoot 'data\workshop'
$modFile = Join-Path $dataDir 'modules.reality1.v0.json'
$runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-telemetry-check'
if (-not $RunDir) { $RunDir = Join-Path $RepoRoot "artifacts\workshop-lab\runs\$runId" }
$RunDir = [IO.Path]::GetFullPath($RunDir)
if ($RunDir.StartsWith('C:', [StringComparison]::OrdinalIgnoreCase)) { throw "RunDir on C: is forbidden (PD-007): $RunDir" }
$stateDir = Join-Path $RunDir 'server-state'
$tempDir = Join-Path $RepoRoot 'artifacts\tmp\temp'
$vizBase = "http://127.0.0.1:$VizPort"
$srvBase = "http://127.0.0.1:$ServerPort"
New-Item -ItemType Directory -Force $RunDir, $stateDir, $tempDir | Out-Null
$env:TEMP = $tempDir; $env:TMP = $tempDir; $env:TMPDIR = $tempDir

$result = [ordered]@{
    schema = 'wi064-telemetry-check-1'; runId = $runId; runDir = $RunDir; upstream = $Upstream; vizPort = $VizPort; serverPort = $ServerPort
    startedUtc = (Get-Date).ToUniversalTime().ToString('o'); verdict = 'INVALID RUN'; reason = 'not finished'
    ownUpstream = $false; ownServer = $false; checks = @(); units = @(); notes = @()
}
$script:started = @()
function Save-Result { $result | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 (Join-Path $RunDir 'telemetry-result.json') }
function Add-Check([string]$Id, [string]$Verdict, [string]$Detail) {
    $result.checks += [ordered]@{ id = $Id; verdict = $Verdict; detail = $Detail }
    Write-Host ("[telemetry-check] {0,-22} {1}  {2}" -f $Id, $Verdict, $Detail)
    Save-Result
}
function Test-HttpOk([string]$Url) { try { return (Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { return $false } }
function Test-TcpPort([int]$Port) {
    $c = $null
    try {
        $c = New-Object System.Net.Sockets.TcpClient
        $iar = $c.BeginConnect('127.0.0.1', $Port, $null, $null)
        if ($iar.AsyncWaitHandle.WaitOne(400, $false) -and $c.Connected) { $c.EndConnect($iar); return $true }
        return $false
    } catch { return $false } finally { if ($null -ne $c) { $c.Dispose() } }
}
function Wait-Until([scriptblock]$Cond, [int]$Tries, [int]$SleepMs = 250) {
    for ($i = 0; $i -lt $Tries; $i++) { if (& $Cond) { return $true }; Start-Sleep -Milliseconds $SleepMs }
    return $false
}
function Get-Units { (Invoke-RestMethod "$srvBase/v0/zonio/units" -TimeoutSec 5).units }
function Find-Unit([string]$UnitId) { @(Get-Units | Where-Object { $_.unitId -eq $UnitId }) | Select-Object -First 1 }
function Get-Value($Unit, [string]$Key) { @($Unit.values | Where-Object { $_.key -eq $Key }) | Select-Object -First 1 }
function Get-Actuator($Unit, [string]$Id) { @($Unit.actuators | Where-Object { $_.id -eq $Id }) | Select-Object -First 1 }
function Send-Control([string]$UnitId, [string]$Command, [string]$Key) {
    $body = @{ idempotencyKey = $Key; command = $Command } | ConvertTo-Json -Compress
    Invoke-RestMethod -Method Post -Uri ("$srvBase/v0/zonio/units/" + [uri]::EscapeDataString($UnitId) + '/control') -ContentType 'application/json' -Body $body -TimeoutSec 10
}
function New-Unit([string]$Family) {
    foreach ($slot in 's0', 's1', 's2', 's3', 's4', 's5', 's6', 's7') {
        $body = @{ idempotencyKey = "tc-$runId-$Family-$slot"; family = $Family; provision = $false; autoGateConfig = $false
            placement = @{ buildingId = 'building.skyscraper.v0'; floorIndex = 0; slotId = "f0-$slot" } } | ConvertTo-Json -Depth 5
        try {
            $r = Invoke-RestMethod -Method Post -Uri "$srvBase/v0/zonio/units" -ContentType 'application/json' -Body $body -TimeoutSec 10
            $ok = Wait-Until { $q = Invoke-RestMethod "$srvBase/v0/zonio/requests/$($r.requestId)" -TimeoutSec 5; $q.status -in 'confirmed', 'rejected' } 120
            $q = Invoke-RestMethod "$srvBase/v0/zonio/requests/$($r.requestId)" -TimeoutSec 5
            if ($ok -and $q.status -eq 'confirmed') { return $q.unitId }
            if ($q.errorCode -ne 'slot-collision') { throw "create $Family failed: status=$($q.status) error=$($q.errorCode) $($q.message)" }
        } catch {
            if ($_.Exception.Message -notmatch 'slot|409|Conflict') { throw }
        }
    }
    throw "no free slot f0-s0..s7 for $Family"
}

try {
    # 1. upstream
    if ($Upstream -eq 'none') {
        if (Test-TcpPort $VizPort) { throw "-Upstream none but $vizBase is listening: the run would not be 'without upstream'. Stop it or choose -VizPort." }
        $result.notes += "upstream none: $vizBase free at start"
    } elseif (Test-HttpOk "$vizBase/ai/v1/health") {
        $result.notes += "upstream already answers on $vizBase (not ours, attached)"
    } else {
        if (-not (Test-Path $vizScript)) { throw "Zonio viz/server.mjs not found: $vizScript" }
        if (-not (Test-TcpPort 1883)) {
            $mosq = Get-Command 'mosquitto' -ErrorAction SilentlyContinue
            $mosqExe = if ($mosq) { $mosq.Source } elseif (Test-Path 'C:\Program Files\mosquitto\mosquitto.exe') { 'C:\Program Files\mosquitto\mosquitto.exe' } else { $null }
            if (-not $mosqExe) { throw 'MQTT broker not on 127.0.0.1:1883 and mosquitto.exe not found' }
            $mp = Start-Process $mosqExe -ArgumentList @('-p', '1883') -RedirectStandardOutput (Join-Path $RunDir 'mosquitto.log') -RedirectStandardError (Join-Path $RunDir 'mosquitto.err.log') -WindowStyle Minimized -PassThru
            $script:started += $mp
            if (-not (Wait-Until { Test-TcpPort 1883 } 40)) { throw 'MQTT broker does not answer on 127.0.0.1:1883' }
        }
        $saved = @{}; foreach ($n in 'PORT', 'MQTT_BROKER_URL', 'MQTT_BROKER_PORT') { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
        try {
            $env:PORT = "$VizPort"; $env:MQTT_BROKER_URL = '127.0.0.1'; $env:MQTT_BROKER_PORT = '1883'
            $script:vizProc = Start-Process 'node' -ArgumentList @("`"$vizScript`"") -WorkingDirectory (Split-Path $vizScript -Parent) -RedirectStandardOutput (Join-Path $RunDir 'upstream-viz.log') -RedirectStandardError (Join-Path $RunDir 'upstream-viz.err.log') -WindowStyle Minimized -PassThru
            $script:started += $script:vizProc
            $result.ownUpstream = $true
        } finally { foreach ($n in $saved.Keys) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) } }
        if (-not (Wait-Until { Test-HttpOk "$vizBase/ai/v1/health" } 60)) { throw "upstream does not answer on $vizBase/ai/v1/health (logs in $RunDir)" }
    }

    # 2. Workshop server
    if (Test-HttpOk "$srvBase/v0/health") {
        $result.notes += "Workshop server already answers on $srvBase (not ours, attached; request-log check skipped)"
    } else {
        if (-not $NoBuild -or -not (Test-Path $serverDll)) {
            & dotnet build $serverProj -c Release --nologo -v q 2>&1 | Out-File -Encoding utf8 (Join-Path $RunDir 'server-build.log')
            if ($LASTEXITCODE -ne 0) { throw "build WhatIf.Workshop.Server failed ($LASTEXITCODE), see server-build.log" }
        }
        $srvArgs = @("`"$serverDll`"", '--port', "$ServerPort", '--state-dir', "`"$stateDir`"", '--data-dir', "`"$dataDir`"", '--modules-file', "`"$modFile`"",
            '--log-dir', "`"$RunDir`"", '--log-level', 'info', '--zonio-upstream-url', $vizBase, '--zonio-upstream-prefix', '/ai/v1')
        $sp = Start-Process 'dotnet' -ArgumentList $srvArgs -WorkingDirectory $RepoRoot -RedirectStandardOutput (Join-Path $RunDir 'server.out.log') -RedirectStandardError (Join-Path $RunDir 'server.err.log') -WindowStyle Minimized -PassThru
        $script:started += $sp
        $result.ownServer = $true
        if (-not (Wait-Until { Test-HttpOk "$srvBase/v0/health" } 80)) { throw "WhatIf.Workshop.Server does not answer on $srvBase (server.err.log in $RunDir)" }
    }

    # 3. prerequisites (INVALID RUN when the lab is not usable)
    $canAssemble = Wait-Until { try { (Invoke-RestMethod "$srvBase/v0/zonio/units" -TimeoutSec 2).capabilities.canAssemble } catch { $false } } 40
    if (-not $canAssemble) {
        $cap = try { (Invoke-RestMethod "$srvBase/v0/zonio/units" -TimeoutSec 2).capabilities | ConvertTo-Json -Compress } catch { "GET /v0/zonio/units failed: $($_.Exception.Message)" }
        throw "capabilities.canAssemble never true (upstream missing or read-only): $cap"
    }
    Add-Check 'lab-up' 'PASS' "upstream $vizBase, server $srvBase, canAssemble=true"

    # 4. build weather + light through the server
    $weatherId = New-Unit 'weather'
    $lightId = New-Unit 'light'
    $online = Wait-Until { $w = Find-Unit $weatherId; $l = Find-Unit $lightId; ($null -ne $w) -and ($null -ne $l) -and $w.lifecycleState -eq 'online' -and $l.lifecycleState -eq 'online' } 80
    if (-not $online) { throw "units $weatherId / $lightId never became online" }
    Add-Check 'units-built' 'PASS' "weather=$weatherId light=$lightId online"

    # 5. weather: bme temp 25.5 -> GET units temp == 25.5, quality ok
    $r1 = Send-Control $weatherId 'bme temp 25.5' "tc-$runId-w1"
    $sawW = $false; $lastW = $null
    $deadline = (Get-Date).AddSeconds($TimeoutS)
    while ((Get-Date) -lt $deadline) {
        $lastW = Find-Unit $weatherId
        $t = Get-Value $lastW 'temp'
        if ($null -ne $t -and $t.hasNum -and [math]::Abs([double]$t.numValue - 25.5) -lt 0.05 -and $lastW.telemetryQuality -eq 'ok') { $sawW = $true; break }
        Start-Sleep -Milliseconds 500
    }
    $wDetail = "control=$($r1.status); quality=$($lastW.telemetryQuality); values=" + (($lastW.values | ForEach-Object { if ($_.hasNum) { "$($_.key)=$($_.numValue)" } else { "$($_.key)=$($_.textValue)" } }) -join ',')
    Add-Check 'weather-temp-25.5' $(if ($sawW) { 'PASS' } else { 'FAIL' }) $wDetail

    # 6. light: button press -> relay toggles
    $base = $null; $lastL = $null
    Wait-Until { $script:lastL = Find-Unit $lightId; $a = Get-Actuator $script:lastL 'relay'; $null -ne $a -and $script:lastL.telemetryQuality -eq 'ok' } 24 500 | Out-Null
    $lastL = Find-Unit $lightId
    $baseAct = Get-Actuator $lastL 'relay'
    if ($null -eq $baseAct) {
        $null = Send-Control $lightId 'button press' "tc-$runId-l1"
        Add-Check 'light-relay-toggle' 'FAIL' "light telemetryQuality=$($lastL.telemetryQuality), no relay value: the fw-lab payload cannot be read (unreadable = fw-lab tap decodes data.plain with deviceId 0, crypto-v2 families publish with their own deviceId, see outbox WI-064). baseline state unknown"
    } else {
        $baseline = $baseAct.state
        $r2 = Send-Control $lightId 'button press' "tc-$runId-l1"
        $toggled = $false
        $deadline = (Get-Date).AddSeconds($TimeoutS)
        while ((Get-Date) -lt $deadline) {
            $lastL = Find-Unit $lightId
            $a = Get-Actuator $lastL 'relay'
            if ($null -ne $a -and $a.state -ne $baseline -and $lastL.telemetryQuality -eq 'ok') { $toggled = $true; break }
            Start-Sleep -Milliseconds 500
        }
        Add-Check 'light-relay-toggle' $(if ($toggled) { 'PASS' } else { 'FAIL' }) "control=$($r2.status); relay $baseline -> $((Get-Actuator $lastL 'relay').state); quality=$($lastL.telemetryQuality)"
    }

    # 7. request log (own server only)
    $logFile = Join-Path $RunDir 'server-requests.log'
    if ($result.ownServer) {
        Start-Sleep -Milliseconds 300
        $logText = if (Test-Path $logFile) { Get-Content -Raw $logFile } else { '' }
        $okW = $logText -match [regex]::Escape("POST /v0/zonio/units/$weatherId/control status=200")
        $okL = $logText -match [regex]::Escape("POST /v0/zonio/units/$lightId/control status=200")
        Add-Check 'request-log' $(if ($okW -and $okL) { 'PASS' } else { 'FAIL' }) "control POSTs with status=200 in server-requests.log: weather=$okW light=$okL"
    } else { Add-Check 'request-log' 'SKIPPED' 'attached to a server that is not ours (its log is elsewhere)' }

    # 8. optional: upstream gone -> stale
    if ($CheckStale) {
        if (-not $result.ownUpstream) { Add-Check 'stale-after-stop' 'SKIPPED' 'upstream is not ours, will not be stopped' }
        else {
            Stop-Process -Id $script:vizProc.Id -Force -ErrorAction SilentlyContinue
            $stopUtc = Get-Date
            $stale = Wait-Until { (Find-Unit $weatherId).telemetryQuality -eq 'stale' } ($StaleWaitS * 4)
            $fin = Find-Unit $weatherId
            Add-Check 'stale-after-stop' $(if ($stale) { 'PASS' } else { 'FAIL' }) ("weather telemetryQuality=$($fin.telemetryQuality) after {0:N1} s without upstream (limit ${StaleWaitS} s); values kept: {1}" -f ((Get-Date) - $stopUtc).TotalSeconds, @($fin.values).Count)
        }
    }

    $result.units = @(Get-Units | ForEach-Object { [ordered]@{ unitId = $_.unitId; family = $_.family; lifecycleState = $_.lifecycleState; telemetryQuality = $_.telemetryQuality; lastTelemetryUtc = $_.lastTelemetryUtc; values = $_.values; actuators = $_.actuators } })
    $bad = @($result.checks | Where-Object { $_.verdict -eq 'FAIL' })
    if ($bad.Count -eq 0) { $result.verdict = 'PASS'; $result.reason = 'all checks passed' } else { $result.verdict = 'FAIL'; $result.reason = ($bad | ForEach-Object { $_.id }) -join ', ' }
}
catch {
    $result.verdict = 'INVALID RUN'
    $result.reason = $_.Exception.Message
    Write-Host "[telemetry-check] INVALID RUN: $($_.Exception.Message)"
}
finally {
    foreach ($p in $script:started) { if ($null -ne $p -and -not $p.HasExited) { try { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } catch {} } }
    $result.finishedUtc = (Get-Date).ToUniversalTime().ToString('o')
    Save-Result
}
Write-Host "[telemetry-check] VERDICT $($result.verdict): $($result.reason)  -> $(Join-Path $RunDir 'telemetry-result.json')"
switch ($result.verdict) { 'PASS' { exit 0 } 'FAIL' { exit 1 } default { exit 3 } }
