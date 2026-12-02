# Canonical Workshop lab launcher (WI-055): repo version of the user's local_tools/workshop-lab/play.ps1.
# Starts the Zonio upstream (whole Zonio sim stack, fw_twin viz/server.mjs, the What If mock, or nothing), WhatIf.Workshop.Server with the
# right modules file + upstream URL + request log, then WhatIfWorkshop.exe with -logFile in the run directory. Stops ONLY the processes it
# started itself (PIDs recorded in run-info.json; the Zonio stack via its own token-matched `down`).
# With -Oracle <scenario.json> the client walks the scenario along the player's path (WorkshopAutomation --oracle-scenario) and
# tools/whatif-workshop/lab-oracle.ps1 turns the evidence into oracle-result.json: PASS | FAIL | INVALID RUN. Exit code 0 | 1 | 3.
#
# Usage (from the repo root or anywhere):
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -DryRun
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle tools/whatif-workshop/oracle/create-link-remove.json
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream viz -Oracle ... -OracleMutant create-no-listener   # must FAIL
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-lab.ps1 -Upstream none -Oracle ...                                  # must be INVALID RUN
#
# Ports (nothing guessed, everything passed explicitly): Zonio viz/server.mjs defaults to 4173, the Workshop server's default upstream and the
# What If mock to 4174, play.ps1 used 4175. Here ONE parameter -VizPort (default 4175, as play.ps1) is handed to the upstream process
# (PORT / MOCK_ZONIO_PORT / ZONIO_STACK_FW_LAB_PORT) AND to the server (--zonio-upstream-url); the plan prints every port.
param(
    [ValidateSet('reality1', 'reality2')]
    [string]$Mode = 'reality1',
    [ValidateSet('zonio', 'viz', 'mock', 'none')]
    [string]$Upstream = 'zonio',
    [ValidateSet('', 'none', 'weather-only', 'weather-contact-light')]
    [string]$Preset = '',                 # '' = weather-contact-light for a manual run, none for an oracle run (the scenario owns its state)
    [int]$Floor = 0,
    [string]$Resolution = '1280x720',
    [switch]$Windowed,                    # oracle runs are always windowed
    [switch]$OpenViewer,
    [int]$VizPort = 4175,
    [int]$ServerPort = 5280,
    [string]$Exe = '',                    # default <repo>/artifacts/wi015/build/WhatIfWorkshop.exe (tools/whatif-workshop/build-client.ps1)
    [switch]$DryRun,
    [string]$RunDir = '',                 # default <repo>/artifacts/workshop-lab/runs/<runId> (git-ignored)
    [string]$Oracle = '',                 # scenario JSON (tools/whatif-workshop/oracle/*.json)
    # Any client mutant name (WI-076). Arg mutants (WorkshopAutomation.ApplyMutant): create-no-listener, cover-build-panel, spawn-broken, cover-popup;
    # every other name (also kart-track-none, kart-enter-ignored, kart-autopilot-off) reaches the client via WHATIF_ORACLE_MUTANT; no ValidateSet here (WI-082: the client
    # validates, so a new mutant needs no edit of this script). Unknown name: the client reports it readably (INVALID RUN).
    [string]$OracleMutant = '',
    [int]$OracleTimeoutS = 300,           # whole client run; exceeded = player killed, INVALID RUN
    [string]$DashboardUrl = '',           # server --zonio-dashboard-url (default of the server: https://localhost:3000/home.html)
    [ValidateSet('debug', 'info', 'warn', 'error')]
    [string]$LogLevel = 'info',           # server request log and client UI log
    [switch]$NoBuild,
    [switch]$AllowStaleBuild,
    [switch]$MockReadOnly,                # run mock-zonio-upstream.mjs with MOCK_READONLY=1
    [string]$RepoRoot = '',               # default: the repo this script lives in
    [string]$ZonioEnvPath = '',           # optional override for zonio_app .env (WI-067 preflight)
    [switch]$FunctionsOnly                # dot-source helper functions only (used by tests)
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-HttpOk([string]$Url) {
    try { return (Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { return $false }
}

function Get-UpstreamHealthUrl([string]$UpstreamKind, [string]$VizBaseUrl) {
    return "$($VizBaseUrl.TrimEnd('/'))/ai/v1/health"
}

if ($FunctionsOnly) { return }

. (Join-Path $PSScriptRoot 'build-stamp.ps1')

if (-not $RepoRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path }
$zonioRoot = 'D:\workspace\zonio_app'
$zonioStackScript = Join-Path $zonioRoot 'tools\stack\zonio-stack.js'
$vizScript = Join-Path $zonioRoot 'simulace\fw_twin_cpp\viz\server.mjs'
$mockScript = Join-Path $RepoRoot 'tools\whatif-workshop\mock-zonio-upstream.mjs'
$serverProj = Join-Path $RepoRoot 'src\WhatIf.Workshop.Server\WhatIf.Workshop.Server.csproj'
$serverDll = Join-Path $RepoRoot 'artifacts\bin\WhatIf.Workshop.Server\release\WhatIf.Workshop.Server.dll'
$dataDir = Join-Path $RepoRoot 'data\workshop'
$modFile = if ($Mode -eq 'reality1') { Join-Path $dataDir 'modules.reality1.v0.json' } else { Join-Path $dataDir 'modules.v0.json' }
if (-not $Exe) { $Exe = Join-Path $RepoRoot 'artifacts\wi015\build\WhatIfWorkshop.exe' }
$buildDir = Split-Path -Parent $Exe
$exeExists = Test-Path $Exe
$stampCheck = if ($exeExists) { Test-ClientBuildStamp -Root $RepoRoot -BuildDir $buildDir } else { $null }
$isOracle = [bool]$Oracle
if ($isOracle) { $Oracle = (Resolve-Path $Oracle).Path; $Windowed = $true }
if (-not $Preset) { $Preset = if ($isOracle) { 'none' } else { 'weather-contact-light' } }
if ($OracleMutant -and -not $isOracle) { throw "-OracleMutant needs -Oracle" }
# Measured 2026-12-01 (WI-055, zonio-stack sim): the Zonio app answers on 127.0.0.1:3000 only; "localhost" resolves to ::1 first, whose
# TCP connect times out (~2 s on Windows), so the server's default https://localhost:3000/home.html probes as unreachable. Use IPv4 here.
if (-not $DashboardUrl -and $Upstream -eq 'zonio') { $DashboardUrl = 'https://127.0.0.1:3000/home.html' }

$resParts = $Resolution -split 'x'
if ($resParts.Count -ne 2) { throw "Invalid resolution: $Resolution" }

$runId = Get-Date -Format 'yyyyMMdd-HHmmss'
if ($isOracle) { $runId += '-' + [IO.Path]::GetFileNameWithoutExtension($Oracle) }
if ($OracleMutant) { $runId += '-mut-' + $OracleMutant }
if (-not $RunDir) { $RunDir = Join-Path $RepoRoot "artifacts\workshop-lab\runs\$runId" }
$RunDir = [IO.Path]::GetFullPath($RunDir)
$stateDir = Join-Path $RunDir 'server-state'
$tempDir = Join-Path $RepoRoot 'artifacts\tmp\temp'
$vizBase = "http://127.0.0.1:$VizPort"
$srvBase = "http://127.0.0.1:$ServerPort"
$playerLog = Join-Path $RunDir 'player.log'
$serverLog = Join-Path $RunDir 'server-requests.log'
if ($RunDir.StartsWith('C:', [StringComparison]::OrdinalIgnoreCase)) { throw "RunDir on C: is forbidden (PD-007): $RunDir" }

$upstreamWhat = switch ($Upstream) {
    'zonio' { "zonio-stack up --profile sim (app 3000, solax 3002/3003, home-sim 5204, fw-lab $VizPort, MQTT 1883)" }
    'viz'   { "node $vizScript (PORT=$VizPort)" }
    'mock'  { "node $mockScript (MOCK_ZONIO_PORT=$VizPort$(if ($MockReadOnly) { ', MOCK_READONLY=1' }))" }
    'none'  { "nothing; server still points at $vizBase, which must be free" }
}
$plan = @(
    "PLAN Workshop lab (run-lab.ps1, WI-055)",
    "  RepoRoot:   $RepoRoot",
    "  RunDir:     $RunDir",
    "  Mode:       $Mode  (modules $modFile)",
    "  Upstream:   $Upstream -> $upstreamWhat",
    "  Ports:      server $srvBase | upstream $vizBase (prefix /ai/v1) | Zonio app https://127.0.0.1:3000 (zonio only)",
    ("  Server:     dotnet $serverDll --port $ServerPort --state-dir $stateDir --data-dir $dataDir --modules-file $modFile" + $(if ($Mode -eq 'reality1') { " --zonio-upstream-url $vizBase --zonio-upstream-prefix /ai/v1" } else { '' }) + " --log-dir $RunDir --log-level $LogLevel" + $(if ($DashboardUrl) { " --zonio-dashboard-url $DashboardUrl" } else { '' })),
    "  Preset:     $Preset   Floor: $Floor",
    "  Client:     $Exe (exists=$exeExists) -logFile $playerLog (UI log player.ui.log) ${Resolution} windowed=$($Windowed.IsPresent)",
    "  BuildStamp: $(if (-not $exeExists) { 'skipped (client not built)' } elseif ($stampCheck.status -eq 'ok') { "$($stampCheck.expectedStamp) ok" } elseif ($AllowStaleBuild) { "stale-allowed ($($stampCheck.status))" } else { "$($stampCheck.status) (expected $($stampCheck.expectedStamp))" })",
    "  Oracle:     $(if ($isOracle) { "$Oracle mutant=$(if ($OracleMutant) { $OracleMutant } else { '-' }) timeout=${OracleTimeoutS}s -> lab-oracle.ps1 -> $RunDir\oracle-result.json" } else { '-' })",
    "  Logs:       $serverLog | $(Join-Path $RunDir 'player.ui.log') | $playerLog | server.out.log | upstream logs",
    "  TEMP:       $tempDir (PD-007)",
    "  Cleanup:    only PIDs started by this run (+ zonio-stack down if this run started it)"
)
$zonioPreflightScript = Join-Path $PSScriptRoot 'zonio-preflight.ps1'
if ($DryRun) {
    $plan
    if ($exeExists -and $stampCheck.status -ne 'ok') {
        $stampMsg = Format-ClientBuildStampMessage $stampCheck
        if ($AllowStaleBuild) {
            Write-Warning "[lab] $stampMsg"
        } else {
            Write-Host $stampMsg
            exit 3
        }
    }
    if ($Mode -eq 'reality1' -and $Upstream -eq 'zonio') {
        $pfArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $zonioPreflightScript, '-Phase', 'env', '-DryRun')
        if ($ZonioEnvPath) { $pfArgs += @('-EnvPath', $ZonioEnvPath) }
        & powershell @pfArgs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    exit 0
}

if (-not (Test-Path $Exe)) { throw "WhatIfWorkshop.exe not found: $Exe (tools/whatif-workshop/build-client.ps1, or -Exe)" }
if ($Mode -eq 'reality1' -and $Upstream -eq 'zonio' -and -not (Test-Path $zonioStackScript)) { throw "Zonio stack script not found: $zonioStackScript" }
if ($Mode -eq 'reality1' -and $Upstream -eq 'viz' -and -not (Test-Path $vizScript)) { throw "Zonio viz/server.mjs not found: $vizScript" }

New-Item -ItemType Directory -Force $RunDir, $stateDir, $tempDir | Out-Null
$env:TEMP = $tempDir; $env:TMP = $tempDir; $env:TMPDIR = $tempDir
$plan | Set-Content -Encoding utf8 (Join-Path $RunDir 'plan.txt')
$plan | Out-Host

function Test-TcpPort([string]$HostName, [int]$Port) {
    $client = $null
    try {
        $client = New-Object System.Net.Sockets.TcpClient
        $iar = $client.BeginConnect($HostName, $Port, $null, $null)
        if ($iar.AsyncWaitHandle.WaitOne(400, $false) -and $client.Connected) { $client.EndConnect($iar); return $true }
        return $false
    } catch { return $false } finally { if ($null -ne $client) { $client.Dispose() } }
}

function Wait-Until([scriptblock]$Cond, [int]$Tries = 40, [int]$SleepMs = 250) {
    for ($i = 0; $i -lt $Tries; $i++) { if (& $Cond) { return $true }; Start-Sleep -Milliseconds $SleepMs }
    return $false
}

$info = [ordered]@{
    schema = 'wi055-lab-run-1'; runId = $runId; runDir = $RunDir; mode = $Mode; upstream = $Upstream; mockReadOnly = $MockReadOnly.IsPresent; vizPort = $VizPort; serverPort = $ServerPort
    preset = $Preset; oracle = $Oracle; oracleMutant = $OracleMutant; exe = $Exe; startedUtc = (Get-Date).ToUniversalTime().ToString('o')
    buildStamp = $null; buildStampHash = $null; buildStampActual = $null; buildStampChanged = @()
    upstreamReady = $false; serverReady = $false; started = @(); notes = @(); playerExit = $null; playerTimedOut = $false
}
function Save-Info { $info | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 (Join-Path $RunDir 'run-info.json') }
function Add-Started([System.Diagnostics.Process]$p, [string]$what) {
    $script:startedProcs += $p
    $info.started += [ordered]@{ pid = $p.Id; what = $what }
    Save-Info
}

$script:startedProcs = @()
$zonioRuntimeDir = Join-Path $RunDir 'zonio-stack'
$zonioStackStarted = $false
$exitCode = 0
Save-Info

try {
    # 0. Build stamp check (WI-073)
    $info.buildStampHash = $stampCheck.expectedStamp
    $info.buildStampActual = $stampCheck.actualStamp
    $info.buildStampChanged = @($stampCheck.changedFiles)
    if ($stampCheck.status -eq 'ok') {
        $info.buildStamp = 'ok'
        Write-Host "[lab] Build stamp: $($stampCheck.expectedStamp) ok"
    }
    elseif ($AllowStaleBuild) {
        $info.buildStamp = 'stale-allowed'
        $stampMsg = Format-ClientBuildStampMessage $stampCheck
        $info.notes += "WARNING: $stampMsg"
        Write-Warning "[lab] $stampMsg"
    }
    else {
        $info.buildStamp = $stampCheck.status
        Save-Info
        throw (Format-ClientBuildStampMessage $stampCheck)
    }
    Save-Info

    # 1. Upstream (Reality 1 only)
    if ($Mode -eq 'reality1' -and $Upstream -eq 'none') {
        if (Test-TcpPort '127.0.0.1' $VizPort) { throw "-Upstream none but $vizBase is listening: the run would not be 'without upstream'. Stop it or choose -VizPort." }
        $info.notes += "upstream none: $vizBase free at start"
    }
    elseif ($Mode -eq 'reality1' -and $Upstream -eq 'zonio') {
        $pfEnvArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $zonioPreflightScript, '-Phase', 'env', '-RunDir', $RunDir)
        if ($ZonioEnvPath) { $pfEnvArgs += @('-EnvPath', $ZonioEnvPath) }
        & powershell @pfEnvArgs
        if ($LASTEXITCODE -ne 0) { throw "Zonio preflight INVALID RUN (see $RunDir\preflight.json)" }

        if (-not (Test-TcpPort '127.0.0.1' 1883)) {
            $mosq = Get-Command 'mosquitto' -ErrorAction SilentlyContinue
            $mosqExe = if ($mosq) { $mosq.Source } elseif (Test-Path 'C:\Program Files\mosquitto\mosquitto.exe') { 'C:\Program Files\mosquitto\mosquitto.exe' } else { $null }
            if (-not $mosqExe) { throw "MQTT broker not on 127.0.0.1:1883 and mosquitto.exe not found" }
            Write-Host "[lab] starting MQTT broker ($mosqExe -p 1883)"
            $mp = Start-Process $mosqExe -ArgumentList @('-p', '1883') -RedirectStandardOutput (Join-Path $RunDir 'mosquitto.log') -RedirectStandardError (Join-Path $RunDir 'mosquitto.err.log') -WindowStyle Minimized -PassThru
            Add-Started $mp 'mosquitto'
            if (-not (Wait-Until { Test-TcpPort '127.0.0.1' 1883 })) { throw "MQTT broker does not answer on 127.0.0.1:1883 (logs in $RunDir)" }
        } else { $info.notes += 'MQTT broker already running on 1883 (not ours)' }

        $targets = @(@{ id = 'app'; port = 3000 }, @{ id = 'solax-physics'; port = 3002 }, @{ id = 'solax-cloud'; port = 3003 }, @{ id = 'home-sim'; port = 5204 }, @{ id = 'fw-lab'; port = $VizPort })
        $toStart = @()
        foreach ($svc in $targets) {
            if (Test-TcpPort '127.0.0.1' $svc.port) { $info.notes += "zonio '$($svc.id)' already on port $($svc.port) (not ours)" } else { $toStart += $svc.id }
        }
        if ($toStart.Count -gt 0) {
            $saved = @{}; foreach ($n in 'PORT', 'MQTT_BROKER_URL', 'MQTT_BROKER_PORT', 'ZONIO_STACK_FW_LAB_PORT', 'ZONIO_STACK_APP_PORT') { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
            Remove-Item Env:PORT -ErrorAction SilentlyContinue
            $env:MQTT_BROKER_URL = '127.0.0.1'; $env:MQTT_BROKER_PORT = '1883'; $env:ZONIO_STACK_APP_PORT = '3000'; $env:ZONIO_STACK_FW_LAB_PORT = "$VizPort"
            try {
                Write-Host "[lab] zonio-stack up --profile sim --only $($toStart -join ',')"
                & node $zonioStackScript 'up' '--profile' 'sim' '--only' ($toStart -join ',') '--runtime-dir' $zonioRuntimeDir '--timeout-ms' '25000' 2>&1 | Tee-Object -FilePath (Join-Path $RunDir 'zonio-stack-up.log') | Out-Host
                if ($LASTEXITCODE -ne 0) { throw "zonio-stack up failed ($LASTEXITCODE); logs in $zonioRuntimeDir\logs" }
                $zonioStackStarted = $true
                $info.notes += "zonio-stack started: $($toStart -join ',') runtime=$zonioRuntimeDir"
            } finally {
                foreach ($n in $saved.Keys) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
            }
        }
        if (-not (Wait-Until { Test-HttpOk "$vizBase/ai/v1/health" } 40 250)) { throw "Zonio fw-lab does not answer on $vizBase/ai/v1/health" }
        $pfPostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $zonioPreflightScript, '-Phase', 'post', '-RunDir', $RunDir, '-VizPort', "$VizPort")
        if ($ZonioEnvPath) { $pfPostArgs += @('-EnvPath', $ZonioEnvPath) }
        & powershell @pfPostArgs
        if ($LASTEXITCODE -ne 0) { throw "Zonio post-start readiness INVALID RUN (see $RunDir\preflight.json)" }
    }
    elseif ($Mode -eq 'reality1') {
        $healthUrl = Get-UpstreamHealthUrl $Upstream $vizBase
        if (Test-HttpOk $healthUrl) { $info.notes += "upstream already answers on $vizBase (not ours)" }
        else {
            $saved = @{}; foreach ($n in 'PORT', 'MQTT_BROKER_URL', 'MQTT_BROKER_PORT', 'MOCK_ZONIO_PORT', 'MOCK_READONLY') { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
            try {
                if ($Upstream -eq 'viz') {
                    $env:PORT = "$VizPort"; $env:MQTT_BROKER_URL = '127.0.0.1'; $env:MQTT_BROKER_PORT = '1883'
                    Write-Host "[lab] starting Zonio viz/server.mjs on $vizBase"
                    $vp = Start-Process 'node' -ArgumentList @("`"$vizScript`"") -WorkingDirectory (Split-Path $vizScript -Parent) -RedirectStandardOutput (Join-Path $RunDir 'upstream-viz.log') -RedirectStandardError (Join-Path $RunDir 'upstream-viz.err.log') -WindowStyle Minimized -PassThru
                    Add-Started $vp 'viz/server.mjs'
                } else {
                    # the mock reads its port ONLY from MOCK_ZONIO_PORT (mock-zonio-upstream.mjs:4); a --port argument is ignored
                    $env:MOCK_ZONIO_PORT = "$VizPort"
                    if ($MockReadOnly) { $env:MOCK_READONLY = '1' } else { Remove-Item Env:MOCK_READONLY -ErrorAction SilentlyContinue }
                    Write-Host "[lab] starting mock-zonio-upstream.mjs on $vizBase$(if ($MockReadOnly) { ' (read-only)' })"
                    $vp = Start-Process 'node' -ArgumentList @("`"$mockScript`"") -WorkingDirectory $RepoRoot -RedirectStandardOutput (Join-Path $RunDir 'upstream-mock.log') -RedirectStandardError (Join-Path $RunDir 'upstream-mock.err.log') -WindowStyle Minimized -PassThru
                    Add-Started $vp 'mock-zonio-upstream.mjs'
                }
            } finally {
                foreach ($n in $saved.Keys) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
            }
            if (-not (Wait-Until { Test-HttpOk $healthUrl } 60 250)) { throw "upstream does not answer on $healthUrl (logs in $RunDir)" }
        }
    }
    if ($Mode -eq 'reality1' -and $Upstream -ne 'none') { $info.upstreamReady = $true }
    Save-Info

    # 2. WhatIf.Workshop.Server (own process, own log dir)
    if (Test-HttpOk "$srvBase/v0/health") { throw "port $ServerPort already serves a Workshop server; stop it or choose -ServerPort (this run would test someone else's server)" }
    if (-not $NoBuild -or -not (Test-Path $serverDll)) {
        Write-Host "[lab] dotnet build WhatIf.Workshop.Server (Release)"
        & dotnet build $serverProj -c Release --nologo -v q 2>&1 | Out-File -Encoding utf8 (Join-Path $RunDir 'server-build.log')
        if ($LASTEXITCODE -ne 0) { throw "build WhatIf.Workshop.Server failed ($LASTEXITCODE), see server-build.log" }
    }
    $srvArgs = @("`"$serverDll`"", '--port', "$ServerPort", '--state-dir', "`"$stateDir`"", '--data-dir', "`"$dataDir`"", '--modules-file', "`"$modFile`"",
        '--log-dir', "`"$RunDir`"", '--log-level', $LogLevel)
    if ($Mode -eq 'reality1') { $srvArgs += @('--zonio-upstream-url', $vizBase, '--zonio-upstream-prefix', '/ai/v1') }
    if ($DashboardUrl) { $srvArgs += @('--zonio-dashboard-url', $DashboardUrl) }
    Write-Host "[lab] starting WhatIf.Workshop.Server ($Mode) on $srvBase"
    $sp = Start-Process 'dotnet' -ArgumentList $srvArgs -WorkingDirectory $RepoRoot -RedirectStandardOutput (Join-Path $RunDir 'server.out.log') -RedirectStandardError (Join-Path $RunDir 'server.err.log') -WindowStyle Minimized -PassThru
    Add-Started $sp 'WhatIf.Workshop.Server'
    if (-not (Wait-Until { Test-HttpOk "$srvBase/v0/health" } 80 250)) { throw "WhatIf.Workshop.Server does not answer on $srvBase (server.err.log in $RunDir)" }
    $info.serverReady = $true

    if ($Mode -eq 'reality1') {
        try {
            $dash = Invoke-RestMethod "$srvBase/v0/zonio/dashboard" -TimeoutSec 10
            $info.notes += "dashboard probe $($dash.url) reachable=$($dash.reachable) error=$($dash.error)"
            Write-Host "[lab] dashboard $($dash.url) reachable=$($dash.reachable) $($dash.error)"
            if ($Upstream -eq 'zonio') {
                # env-gaps 20261129 §1 hypothesis: the app listens on IPv4 only and "localhost" (::1 first) is refused; probe both names
                foreach ($u in 'https://localhost:3000/home.html', 'https://127.0.0.1:3000/home.html') {
                    $p = Invoke-RestMethod "$srvBase/v0/zonio/dashboard?url=$([uri]::EscapeDataString($u))" -TimeoutSec 10
                    $addrs = ($p.addresses | ForEach-Object { "$($_.address)=$(if ($_.tcp) { 'ok' } else { $_.error })" }) -join ','
                    $info.notes += "dashboard variant $u reachable=$($p.reachable) http=$($p.httpStatus) tcp[$addrs] error=$($p.error)"
                    Write-Host "[lab] dashboard variant $u reachable=$($p.reachable) http=$($p.httpStatus) tcp[$addrs] $($p.error)"
                }
            }
        } catch { $info.notes += "dashboard probe failed: $($_.Exception.Message)" }
    }
    Save-Info

    # 3. Optional initial twin preset (manual runs; an oracle scenario owns its own state)
    if ($Mode -eq 'reality1' -and $Preset -ne 'none' -and $Upstream -ne 'none') {
        $ready = Wait-Until { try { (Invoke-RestMethod "$srvBase/v0/zonio/units" -TimeoutSec 2).capabilities.canAssemble } catch { $false } } 20 250
        if ($ready) {
            Write-Host "[lab] building preset '$Preset'"
            function New-Unit([string]$fam, [string]$slot) {
                $body = @{ idempotencyKey = "lab-$runId-$fam"; family = $fam; provision = $false; autoGateConfig = $false
                    placement = @{ buildingId = 'building.skyscraper.v0'; floorIndex = $Floor; slotId = "f${Floor}-$slot" } } | ConvertTo-Json -Depth 5
                Invoke-RestMethod -Method Post -Uri "$srvBase/v0/zonio/units" -ContentType 'application/json' -Body $body
            }
            $null = New-Unit 'weather' 's0'
            if ($Preset -eq 'weather-contact-light') {
                $rc = New-Unit 'contact_c3' 's2'; $rl = New-Unit 'light' 's3'
                Start-Sleep -Seconds 2
                $cReq = Invoke-RestMethod "$srvBase/v0/zonio/requests/$($rc.requestId)"; $lReq = Invoke-RestMethod "$srvBase/v0/zonio/requests/$($rl.requestId)"
                if ($cReq.unitId -and $lReq.unitId) {
                    $lnk = @{ idempotencyKey = "lab-$runId-link"; kind = 'link_bridge'; sourceUnitId = $cReq.unitId; targetUnitId = $lReq.unitId } | ConvertTo-Json
                    $null = Invoke-RestMethod -Method Post -Uri "$srvBase/v0/zonio/links" -ContentType 'application/json' -Body $lnk
                }
            }
        } else { $info.notes += 'preset skipped: canAssemble never true' }
    }
    if ($OpenViewer -and $Mode -eq 'reality1') { Start-Process "$srvBase/viewer/" | Out-Null }

    # 4. Unity client
    $cargs = @('--workshop-server', $srvBase, '--floor', "$Floor", '-logFile', "`"$playerLog`"", '--workshop-log-level', $LogLevel,
        '-screen-width', $resParts[0], '-screen-height', $resParts[1], '-screen-fullscreen', $(if ($Windowed) { '0' } else { '1' }))
    if ($isOracle) {
        $cargs += @('--oracle-scenario', "`"$Oracle`"", '--oracle-out', "`"$RunDir`"", '--oracle-server-log', "`"$serverLog`"")
        if ($OracleMutant) {
            # env is read by ZonioUnitAssembler/ZonioWorkshopClient/ZonioDashboardScreen; the arg only by WorkshopAutomation.ApplyMutant (it rejects env-only names as INVALID)
            $env:WHATIF_ORACLE_MUTANT = $OracleMutant
            if ($OracleMutant -in @('create-no-listener', 'cover-build-panel', 'spawn-broken', 'cover-popup')) { $cargs += @('--oracle-mutant', $OracleMutant) }
        }
    }
    Write-Host "[lab] starting WhatIfWorkshop.exe $(if ($isOracle) { '(oracle)' } else { '(close with Alt+F4)' })"
    $player = Start-Process $Exe -ArgumentList $cargs -WindowStyle Normal -PassThru
    Add-Started $player 'WhatIfWorkshop.exe'
    if ($isOracle) {
        if (-not $player.WaitForExit($OracleTimeoutS * 1000)) {
            $info.playerTimedOut = $true
            Stop-Process -Id $player.Id -Force -ErrorAction SilentlyContinue
            Write-Host "[lab] client exceeded ${OracleTimeoutS}s, killed"
        }
    } else { $player.WaitForExit() }
    try { $info.playerExit = $player.ExitCode } catch { $info.playerExit = $null }
    Write-Host "[lab] client exited ($($info.playerExit))"
    Save-Info
}
catch {
    $info.notes += "ERROR: $($_.Exception.Message)"
    Write-Host "[lab] ERROR: $($_.Exception.Message)"
    $exitCode = 3
}
finally {
    if ($zonioStackStarted) {
        Write-Host "[lab] zonio-stack down"
        try { & node $zonioStackScript 'down' '--runtime-dir' $zonioRuntimeDir 2>&1 | Out-File -Encoding utf8 (Join-Path $RunDir 'zonio-stack-down.log') } catch {}
    }
    foreach ($proc in $script:startedProcs) {
        if ($null -ne $proc -and -not $proc.HasExited) { try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {} }
    }
    $info.finishedUtc = (Get-Date).ToUniversalTime().ToString('o')
    Save-Info
}

if ($isOracle) {
    # the verdict comes from the evidence on disk, also when the launcher failed (that is an INVALID RUN, never PASS)
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'lab-oracle.ps1') -RunDir $RunDir
    exit $LASTEXITCODE
}
exit $exitCode
