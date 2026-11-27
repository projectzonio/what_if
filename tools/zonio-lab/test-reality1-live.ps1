# Live E2E smoke test for Reality 1:
#   Unity Workshop (WhatIfWorkshop.exe) <-> WhatIf.Workshop.Server <-> real Node viz/server.mjs
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/zonio-lab/test-reality1-live.ps1 [-VizPort 4175] [-ServerPort 5287]
param(
    [int]$VizPort = 4175,
    [int]$ServerPort = 5287
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. "$PSScriptRoot/../whatif-workshop/env.ps1"
if (-not (Test-Path $script:Exe)) {
    throw "Unity player not built: $script:Exe (run tools/whatif-workshop/build-client.ps1 first)"
}

$vizScript = 'D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs'
if (-not (Test-Path $vizScript)) {
    throw "viz/server.mjs not found at $vizScript"
}

$art = Join-Path $script:Root 'artifacts/wi044'
$tempDir = Join-Path $script:Root 'artifacts/tmp/temp'
$stateDir = Join-Path $art 'server-state'
$r1TestDir = Join-Path $art 'reality1-test'
$asmDir = Join-Path $art 'assembly'

if (Test-Path $stateDir) { Remove-Item -Recurse -Force $stateDir }
if (Test-Path $r1TestDir) { Remove-Item -Recurse -Force $r1TestDir }
if (Test-Path $asmDir) { Remove-Item -Recurse -Force $asmDir }
New-Item -ItemType Directory -Force $art, $tempDir, $stateDir, $r1TestDir, $asmDir | Out-Null

$env:TEMP = $tempDir
$env:TMP = $tempDir
$env:TMPDIR = $tempDir

foreach ($p in @($VizPort, $ServerPort)) {
    $busy = Get-NetTCPConnection -LocalPort $p -State Listen -ErrorAction SilentlyContinue
    if ($busy) {
        throw "Loopback port $p is already in use; pass free -VizPort / -ServerPort."
    }
}

$serverProj = Join-Path $script:Root 'src/WhatIf.Workshop.Server/WhatIf.Workshop.Server.csproj'
& dotnet build $serverProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw "WhatIf.Workshop.Server build failed with exit code $LASTEXITCODE"
}

function Invoke-JsonRequest {
    param(
        [string]$Method,
        [string]$Uri,
        [object]$Body = $null,
        [int]$TimeoutSec = 10
    )
    $params = @{
        Method = $Method
        Uri = $Uri
        TimeoutSec = $TimeoutSec
        UseBasicParsing = $true
    }
    if ($null -ne $Body) {
        $params['ContentType'] = 'application/json'
        $params['Body'] = ($Body | ConvertTo-Json -Depth 10 -Compress)
    }
    try {
        $resp = Invoke-WebRequest @params
        $parsed = $null
        if ($resp.Content) {
            try { $parsed = $resp.Content | ConvertFrom-Json } catch {}
        }
        return [pscustomobject]@{
            statusCode = [int]$resp.StatusCode
            body = $parsed
            raw = $resp.Content
        }
    }
    catch {
        $webResp = $null
        if ($_.Exception -is [System.Net.WebException]) {
            $webResp = $_.Exception.Response
        }
        $code = 0
        $raw = $_.Exception.Message
        if ($webResp) {
            $code = [int]$webResp.StatusCode
            $sr = New-Object System.IO.StreamReader($webResp.GetResponseStream())
            $raw = $sr.ReadToEnd()
            $sr.Dispose()
        }
        $parsed = $null
        if ($raw) {
            try { $parsed = $raw | ConvertFrom-Json } catch {}
        }
        return [pscustomobject]@{
            statusCode = $code
            body = $parsed
            raw = $raw
        }
    }
}

function Wait-RequestTerminal {
    param(
        [string]$ServerBase,
        [string]$RequestId,
        [int]$TimeoutSeconds = 45
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $r = Invoke-JsonRequest -Method 'GET' -Uri "$ServerBase/v0/zonio/requests/$RequestId" -TimeoutSec 5
        if ($r.statusCode -eq 200 -and $r.body) {
            if ($r.body.status -eq 'confirmed' -or $r.body.status -eq 'rejected') {
                return [pscustomobject]@{
                    elapsedMs = [Math]::Round($sw.Elapsed.TotalMilliseconds, 1)
                    request = $r.body
                }
            }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "Timed out waiting for request $RequestId after ${TimeoutSeconds}s"
}

$vizProc = $null
$srvProc = $null
$mountedForCleanup = @()
$vizBase = "http://127.0.0.1:$VizPort"
$srvBase = "http://127.0.0.1:$ServerPort"

$summary = [ordered]@{
    timestampUtc = (Get-Date).ToUniversalTime().ToString('o')
    vizPort = $VizPort
    serverPort = $ServerPort
    vizStartupMs = $null
    serverStartupMs = $null
    familiesCount = 0
    families = @()
    capabilities = $null
    directionA_simToUnity = [ordered]@{}
    directionB_unityToSim = [ordered]@{}
    apiRoundtrip = [ordered]@{}
    overallOk = $false
}

try {
    # 1. Start real viz/server.mjs (pinned to local loopback MQTT broker 127.0.0.1:1883)
    $swViz = [System.Diagnostics.Stopwatch]::StartNew()
    $prevPort = $env:PORT
    $prevMqttUrl = $env:MQTT_BROKER_URL
    $prevMqttPort = $env:MQTT_BROKER_PORT
    $env:PORT = "$VizPort"
    $env:MQTT_BROKER_URL = '127.0.0.1'
    $env:MQTT_BROKER_PORT = '1883'
    try {
        $vizProc = Start-Process 'node' -ArgumentList @($vizScript) `
            -WorkingDirectory (Split-Path $vizScript -Parent) `
            -RedirectStandardOutput (Join-Path $art 'viz.log') `
            -RedirectStandardError (Join-Path $art 'viz.err.log') `
            -PassThru -NoNewWindow
    }
    finally {
        if ($null -eq $prevPort) { Remove-Item Env:PORT -ErrorAction SilentlyContinue } else { $env:PORT = $prevPort }
        if ($null -eq $prevMqttUrl) { Remove-Item Env:MQTT_BROKER_URL -ErrorAction SilentlyContinue } else { $env:MQTT_BROKER_URL = $prevMqttUrl }
        if ($null -eq $prevMqttPort) { Remove-Item Env:MQTT_BROKER_PORT -ErrorAction SilentlyContinue } else { $env:MQTT_BROKER_PORT = $prevMqttPort }
    }

    $vizReady = $false
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 250
        $h = Invoke-JsonRequest -Method 'GET' -Uri "$vizBase/ai/v1/health" -TimeoutSec 2
        if ($h.statusCode -eq 200 -and $h.body -and $h.body.ok) {
            $vizReady = $true
            break
        }
    }
    $swViz.Stop()
    if (-not $vizReady) { throw "viz/server.mjs did not become ready on $vizBase" }
    $summary.vizStartupMs = [Math]::Round($swViz.Elapsed.TotalMilliseconds, 1)

    $famResp = Invoke-JsonRequest -Method 'GET' -Uri "$vizBase/ai/v1/families" -TimeoutSec 5
    if ($famResp.statusCode -ne 200 -or -not $famResp.body) {
        throw "GET /ai/v1/families failed: HTTP $($famResp.statusCode)"
    }
    $summary.familiesCount = @($famResp.body).Count
    $summary.families = @($famResp.body | ForEach-Object { $_.id })
    "viz/server.mjs ready in $($summary.vizStartupMs) ms, families=$($summary.familiesCount)"

    # 2. Start WhatIf.Workshop.Server (modules.reality1.v0.json)
    $swSrv = [System.Diagnostics.Stopwatch]::StartNew()
    $srvArgs = @(
        'run', '--no-build', '--no-launch-profile', '--project', $serverProj, '-c', 'Release', '--',
        '--port', "$ServerPort",
        '--state-dir', $stateDir,
        '--data-dir', (Join-Path $script:Root 'data/workshop'),
        '--modules-file', (Join-Path $script:Root 'data/workshop/modules.reality1.v0.json'),
        '--zonio-upstream-url', $vizBase,
        '--zonio-upstream-prefix', '/ai/v1'
    )
    $srvProc = Start-Process 'dotnet' -ArgumentList $srvArgs `
        -RedirectStandardOutput (Join-Path $art 'server.log') `
        -RedirectStandardError (Join-Path $art 'server.err.log') `
        -PassThru -NoNewWindow

    $unitsReady = $null
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 250
        $u = Invoke-JsonRequest -Method 'GET' -Uri "$srvBase/v0/zonio/units" -TimeoutSec 2
        if ($u.statusCode -eq 200 -and $u.body -and $u.body.capabilities.canAssemble -and $u.body.capabilities.upstreamKind -eq 'viz-lab' -and @($u.body.families).Count -gt 0) {
            $unitsReady = $u.body
            break
        }
    }
    $swSrv.Stop()
    if ($null -eq $unitsReady) {
        throw "WhatIf.Workshop.Server did not report canAssemble=true, upstreamKind=viz-lab, non-empty families"
    }
    $summary.serverStartupMs = [Math]::Round($swSrv.Elapsed.TotalMilliseconds, 1)
    $summary.capabilities = $unitsReady.capabilities
    "WhatIf.Workshop.Server ready in $($summary.serverStartupMs) ms (upstreamKind=$($unitsReady.capabilities.upstreamKind), canAssemble=$($unitsReady.capabilities.canAssemble), canLinkHttp=$($unitsReady.capabilities.canLinkHttp), canLinkHome=$($unitsReady.capabilities.canLinkHome))"

    # 3. Direction A (sim -> Unity): mount a seeded weather unit directly in viz/server.mjs, verify registry + Unity reality1-test
    $swMountA = [System.Diagnostics.Stopwatch]::StartNew()
    $mountA = Invoke-JsonRequest -Method 'POST' -Uri "$vizBase/ai/v1/control" -Body @{
        action = 'fw.mount'
        family = 'weather'
        provision = $false
    } -TimeoutSec 10
    if ($mountA.statusCode -ne 200 -or -not $mountA.body.instanceId) {
        throw "Direct viz fw.mount weather failed: HTTP $($mountA.statusCode) $($mountA.raw)"
    }
    $simInstA = $mountA.body.instanceId
    $mountedForCleanup += $simInstA

    $seenInServer = $false
    $simUnitIdA = $null
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 250
        $uCheck = Invoke-JsonRequest -Method 'GET' -Uri "$srvBase/v0/zonio/units" -TimeoutSec 2
        if ($uCheck.statusCode -eq 200 -and $uCheck.body.units) {
            $matchA = $uCheck.body.units | Where-Object { $_.simInstanceId -eq $simInstA } | Select-Object -First 1
            if ($matchA) {
                $simUnitIdA = $matchA.unitId
                $seenInServer = $true
                break
            }
        }
    }
    $swMountA.Stop()
    if (-not $seenInServer) { throw "Mounted unit $simInstA did not appear in /v0/zonio/units" }

    $swUnityA = [System.Diagnostics.Stopwatch]::StartNew()
    $pA = Start-Process $script:Exe -ArgumentList @(
        '--workshop-server', $srvBase,
        '--workshop-reality1-test', $r1TestDir,
        '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-popupwindow',
        '-logFile', (Join-Path $art 'player-reality1-test.log')
    ) -PassThru
    $pA.WaitForExit()
    $swUnityA.Stop()

    $r1JsonPath = Join-Path $r1TestDir 'reality1-test.json'
    $r1Json = if (Test-Path $r1JsonPath) { Get-Content $r1JsonPath -Raw | ConvertFrom-Json } else { $null }
    $summary.directionA_simToUnity = [ordered]@{
        simInstanceId = $simInstA
        mountToRegistryMs = [Math]::Round($swMountA.Elapsed.TotalMilliseconds, 1)
        unityExitCode = $pA.ExitCode
        unityDurationMs = [Math]::Round($swUnityA.Elapsed.TotalMilliseconds, 1)
        result = $r1Json
        ok = ($pA.ExitCode -eq 0 -and $null -ne $r1Json -and $r1Json.enabled -and $r1Json.unitsCount -ge 1 -and $r1Json.unitVisualCount -ge 1)
    }
    "Direction A (sim -> Unity): exit=$($pA.ExitCode) unitsCount=$($r1Json.unitsCount) unitVisualCount=$($r1Json.unitVisualCount)"

    # 4. Direction B (Unity -> sim): run WhatIfWorkshop.exe --workshop-reality1-assembly
    $swUnityB = [System.Diagnostics.Stopwatch]::StartNew()
    $pB = Start-Process $script:Exe -ArgumentList @(
        '--workshop-server', $srvBase,
        '--workshop-reality1-assembly', $asmDir,
        '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-popupwindow',
        '-logFile', (Join-Path $art 'player-assembly.log')
    ) -PassThru
    $pB.WaitForExit()
    $swUnityB.Stop()

    $asmJsonPath = Join-Path $asmDir 'reality1-assembly.json'
    $asmJson = if (Test-Path $asmJsonPath) { Get-Content $asmJsonPath -Raw | ConvertFrom-Json } else { $null }
    $summary.directionB_unityToSim = [ordered]@{
        unityExitCode = $pB.ExitCode
        unityDurationMs = [Math]::Round($swUnityB.Elapsed.TotalMilliseconds, 1)
        result = $asmJson
        ok = ($pB.ExitCode -eq 0 -and $null -ne $asmJson -and $asmJson.ok -and $asmJson.createStatus -eq 'confirmed' -and $asmJson.linkStatus -eq 'confirmed' -and $asmJson.removeStatus -eq 'confirmed')
    }
    "Direction B (Unity -> sim assembly): exit=$($pB.ExitCode) ok=$($summary.directionB_unityToSim.ok)"

    # 5. API roundtrip + idempotencyKey replay + link.create + remove
    $idemKeyCreate = "wi044-api-create-" + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $createPayload = @{
        idempotencyKey = $idemKeyCreate
        family = 'weather'
        provision = $false
        autoGateConfig = $false
        placement = @{
            buildingId = 'building.skyscraper.v0'
            floorIndex = 0
            slotId = 'f0-s2'
        }
    }
    $swApiCreate = [System.Diagnostics.Stopwatch]::StartNew()
    $c1 = Invoke-JsonRequest -Method 'POST' -Uri "$srvBase/v0/zonio/units" -Body $createPayload -TimeoutSec 10
    $c1Replay = Invoke-JsonRequest -Method 'POST' -Uri "$srvBase/v0/zonio/units" -Body $createPayload -TimeoutSec 10
    $c1Term = if ($c1.statusCode -eq 202 -and $c1.body -and $c1.body.PSObject.Properties['requestId']) { Wait-RequestTerminal -ServerBase $srvBase -RequestId $c1.body.requestId -TimeoutSeconds 30 } else { $null }
    $swApiCreate.Stop()

    $createdUnitId = if ($c1Term) { $c1Term.request.unitId } else { $null }
    $createdSimInst = if ($c1Term) { $c1Term.request.simInstanceId } else { $null }

    # Direct link.create & link.remove on viz/server.mjs (verifies WI-039 live against real twins)
    $linkVizResp = if ($createdSimInst) {
        Invoke-JsonRequest -Method 'POST' -Uri "$vizBase/ai/v1/control" -Body @{
            action = 'link.create'
            sourceInstanceId = $simInstA
            targetInstanceId = $createdSimInst
            trigger = 'presence'
            idempotencyKey = "wi044-link-" + [Guid]::NewGuid().ToString('N').Substring(0, 8)
        } -TimeoutSec 10
    } else { $null }
    $vizLinkId = $null
    if ($linkVizResp -and $linkVizResp.body -and $linkVizResp.body.PSObject.Properties['link'] -and $linkVizResp.body.link -and $linkVizResp.body.link.PSObject.Properties['linkId']) {
        $vizLinkId = $linkVizResp.body.link.linkId
    }
    $unlinkVizResp = if ($vizLinkId) {
        Invoke-JsonRequest -Method 'POST' -Uri "$vizBase/ai/v1/control" -Body @{
            action = 'link.remove'
            linkId = $vizLinkId
        } -TimeoutSec 10
    } else { $null }

    # Server /v0/zonio/links check (expect 202 -> confirmed when canLinkHttp==true)
    $srvLinkResp = if ($createdUnitId -and $simUnitIdA) {
        Invoke-JsonRequest -Method 'POST' -Uri "$srvBase/v0/zonio/links" -Body @{
            idempotencyKey = "wi044-srv-link-" + [Guid]::NewGuid().ToString('N').Substring(0, 8)
            kind = 'link_bridge'
            sourceUnitId = $simUnitIdA
            targetUnitId = $createdUnitId
        } -TimeoutSec 10
    } else { $null }
    $srvLinkTerm = if ($srvLinkResp -and $srvLinkResp.statusCode -eq 202 -and $srvLinkResp.body -and $srvLinkResp.body.PSObject.Properties['requestId']) {
        Wait-RequestTerminal -ServerBase $srvBase -RequestId $srvLinkResp.body.requestId -TimeoutSeconds 20
    } else { $null }

    # Remove created unit via /v0/zonio/units/{id}/remove
    $rmTerm = $null
    $rmStatus = 0
    if ($createdUnitId) {
        $rmResp = Invoke-JsonRequest -Method 'POST' -Uri "$srvBase/v0/zonio/units/$createdUnitId/remove" -Body @{
            idempotencyKey = "wi044-api-rm-" + [Guid]::NewGuid().ToString('N').Substring(0, 8)
            reason = 'wi044-cleanup'
        } -TimeoutSec 10
        $rmStatus = $rmResp.statusCode
        if ($rmStatus -eq 202 -and $rmResp.body -and $rmResp.body.PSObject.Properties['requestId']) {
            $rmTerm = Wait-RequestTerminal -ServerBase $srvBase -RequestId $rmResp.body.requestId -TimeoutSeconds 20
        }
    }

    # Close initial viz unit via fw.close
    $closeAResp = Invoke-JsonRequest -Method 'POST' -Uri "$vizBase/ai/v1/control" -Body @{
        action = 'fw.close'
        instanceId = $simInstA
    } -TimeoutSec 10

    $summary.apiRoundtrip = [ordered]@{
        createHttpStatus = $c1.statusCode
        idempotencyReplayHttpStatus = $c1Replay.statusCode
        idempotencySameRequestId = ($c1.body -and $c1Replay.body -and $c1.body.PSObject.Properties['requestId'] -and $c1Replay.body.PSObject.Properties['requestId'] -and $c1.body.requestId -eq $c1Replay.body.requestId)
        createFinalStatus = if ($c1Term) { $c1Term.request.status } else { 'none' }
        createErrorCode = if ($c1Term -and $c1Term.request.PSObject.Properties['errorCode']) { $c1Term.request.errorCode } else { '' }
        createDurationMs = [Math]::Round($swApiCreate.Elapsed.TotalMilliseconds, 1)
        createdUnitId = $createdUnitId
        createdSimInstanceId = $createdSimInst
        vizLinkCreateHttpStatus = if ($linkVizResp) { $linkVizResp.statusCode } else { 0 }
        vizLinkCreateRaw = if ($linkVizResp) { $linkVizResp.raw } else { '' }
        vizLinkId = $vizLinkId
        vizLinkRemoveHttpStatus = if ($unlinkVizResp) { $unlinkVizResp.statusCode } else { 0 }
        serverLinkBridgeHttpStatus = if ($srvLinkResp) { $srvLinkResp.statusCode } else { 0 }
        serverLinkBridgeFinalStatus = if ($srvLinkTerm) { $srvLinkTerm.request.status } else { 'none' }
        serverLinkBridgeBody = if ($srvLinkResp) { $srvLinkResp.body } else { $null }
        removeHttpStatus = $rmStatus
        removeFinalStatus = if ($rmTerm) { $rmTerm.request.status } else { 'none' }
        vizCloseInitialHttpStatus = $closeAResp.statusCode
    }

    "API roundtrip: create=$($c1.statusCode)/$($summary.apiRoundtrip.createFinalStatus) replay=$($c1Replay.statusCode) vizLink=$($summary.apiRoundtrip.vizLinkCreateHttpStatus)/$($summary.apiRoundtrip.vizLinkRemoveHttpStatus) srvLink=$($summary.apiRoundtrip.serverLinkBridgeHttpStatus)/$($summary.apiRoundtrip.serverLinkBridgeFinalStatus) remove=$($rmStatus)/$($summary.apiRoundtrip.removeFinalStatus) closeA=$($closeAResp.statusCode)"

    $summary.overallOk = (
        $summary.directionA_simToUnity.ok -and
        $summary.directionB_unityToSim.ok -and
        $c1.statusCode -eq 202 -and
        $c1Replay.statusCode -eq 200 -and
        $summary.apiRoundtrip.idempotencySameRequestId -and
        $summary.apiRoundtrip.createFinalStatus -eq 'confirmed' -and
        $summary.apiRoundtrip.vizLinkCreateHttpStatus -eq 200 -and
        $summary.apiRoundtrip.vizLinkRemoveHttpStatus -eq 200 -and
        $summary.apiRoundtrip.serverLinkBridgeHttpStatus -eq 202 -and
        $summary.apiRoundtrip.serverLinkBridgeFinalStatus -eq 'confirmed' -and
        $summary.apiRoundtrip.removeFinalStatus -eq 'confirmed' -and
        $closeAResp.statusCode -eq 200
    )
}
finally {
    if ($srvProc -and -not $srvProc.HasExited) { Stop-Process -Id $srvProc.Id -Force -ErrorAction SilentlyContinue }
    if ($vizProc -and -not $vizProc.HasExited) { Stop-Process -Id $vizProc.Id -Force -ErrorAction SilentlyContinue }
    $summaryPath = Join-Path $art 'live-e2e-summary.json'
    $summary | ConvertTo-Json -Depth 10 | Set-Content -Path $summaryPath -Encoding UTF8
    "Summary written to $summaryPath"
}

if (-not $summary.overallOk) {
    throw "Live E2E check did not meet overallOk; see $art/live-e2e-summary.json"
}
