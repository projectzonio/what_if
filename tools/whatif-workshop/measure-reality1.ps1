# Verifies Reality 1 kill/restart recovery (NEW_RUN + CURSOR_EVICTED + 0 upstream writes) and measures 1080p frametime/RAM/GC/latency (WI-032).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/measure-reality1.ps1 [-MeasureSeconds 35] [-ServerPort 5285]
param(
    [int]$MeasureSeconds = 35,
    [int]$ServerPort = 5285,
    [switch]$AllowStaleBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. "$PSScriptRoot/env.ps1"
if (-not (Test-Path $script:Exe)) { throw "player not built: $script:Exe (run build-client.ps1)" }
. "$PSScriptRoot/build-stamp.ps1"
$stampCheck = Test-ClientBuildStamp -Root $script:Root -BuildDir (Split-Path -Parent $script:Exe)
if ($stampCheck.status -eq 'ok') {
    "Build stamp: $($stampCheck.expectedStamp) ok"
}
elseif ($AllowStaleBuild) {
    Write-Warning (Format-ClientBuildStampMessage $stampCheck)
    "Build stamp: $($stampCheck.expectedStamp) stale-allowed ($($stampCheck.status))"
}
else {
    throw (Format-ClientBuildStampMessage $stampCheck)
}

$art = Join-Path $script:Root 'artifacts/wi032'
$tempDir = Join-Path $script:Root 'artifacts/tmp/temp'
New-Item -ItemType Directory -Force $art, $tempDir, (Join-Path $art 'server-state'), (Join-Path $art 'recovery'), (Join-Path $art 'measure') | Out-Null
$env:TEMP = $tempDir; $env:TMP = $tempDir; $env:TMPDIR = $tempDir

$controlFile = Join-Path $art 'mock-control.json'
$statsFile = Join-Path $art 'mock-stats.json'
$mockLog = Join-Path $art 'mock.log'
$serverLog = Join-Path $art 'server.log'

# Ensure port 4174 (ZonioObserverOptions.DefaultUpstreamUrl) is free
$busy4174 = Get-NetTCPConnection -LocalPort 4174 -State Listen -ErrorAction SilentlyContinue
if ($busy4174) { throw "Port 4174 is already in use; stop the existing process before running mock Reality 1 verification." }

function Set-MockPhase([string]$phase) {
    [System.IO.File]::WriteAllText($controlFile, "{`"phase`":`"$phase`"}")
}

Set-MockPhase 'run1'

$serverProj = Join-Path $script:Root 'src/WhatIf.Workshop.Server/WhatIf.Workshop.Server.csproj'
& dotnet build $serverProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw "WhatIf.Workshop.Server build failed" }

$mockProc = $null
$srvProc = $null

try {
    $env:MOCK_ZONIO_PORT = '4174'
    $env:MOCK_CONTROL_FILE = $controlFile
    $env:MOCK_STATS_FILE = $statsFile
    $env:MOCK_READONLY = '1'
    $mockProc = Start-Process 'node' -ArgumentList @((Join-Path $PSScriptRoot 'mock-zonio-upstream.mjs')) -RedirectStandardOutput $mockLog -RedirectStandardError (Join-Path $art 'mock.err.log') -PassThru -NoNewWindow

    $srvArgs = @(
        'run', '--no-build', '--no-launch-profile', '--project', $serverProj, '-c', 'Release', '--',
        '--port', "$ServerPort",
        '--state-dir', (Join-Path $art 'server-state'),
        '--data-dir', (Join-Path $script:Root 'data/workshop'),
        '--modules-file', (Join-Path $script:Root 'data/workshop/modules.reality1.v0.json')
    )
    $srvProc = Start-Process 'dotnet' -ArgumentList $srvArgs -RedirectStandardOutput $serverLog -RedirectStandardError (Join-Path $art 'server.err.log') -PassThru -NoNewWindow

    $baseUrl = "http://127.0.0.1:$ServerPort"
    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        try {
            $st = Invoke-RestMethod -Uri "$baseUrl/v0/zonio/state" -TimeoutSec 2
            if ($st.runId -eq 'run_001' -and $st.connectionState -eq 'live') { $ready = $true; break }
        } catch {}
    }
    if (-not $ready) { throw "Workshop server did not become ready with run_001" }
    "Server ready with run_001"

    # 1. Start Unity -> wait 4s -> Kill Unity (Stop-Process)
    $unityKillProc = Start-Process $script:Exe -ArgumentList @('--workshop-server', $baseUrl, '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0', '-popupwindow', '-logFile', (Join-Path $art 'player-kill.log')) -PassThru
    Start-Sleep -Seconds 4
    if (-not $unityKillProc.HasExited) {
        Stop-Process -Id $unityKillProc.Id -Force
        $unityKillProc.WaitForExit()
    }
    "Killed Unity client (pid=$($unityKillProc.Id))"

    # 2. Advance mock through NEW_RUN (run_002) and CURSOR_EVICTED (gapCount >= 1)
    Set-MockPhase 'run2_start'
    Start-Sleep -Seconds 2
    Set-MockPhase 'run2_evicted'
    $evictedOk = $false
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        $st = Invoke-RestMethod -Uri "$baseUrl/v0/zonio/state" -TimeoutSec 2
        if ($st.runId -eq 'run_002' -and $st.gapCount -ge 1) { $evictedOk = $true; break }
    }
    if (-not $evictedOk) { throw "Server did not observe NEW_RUN (run_002) + CURSOR_EVICTED (gapCount >= 1)" }
    "Server observed run_002 + gapCount=$($st.gapCount)"

    # 3. Restart Unity and verify recovery + screenshots
    $recDir = Join-Path $art 'recovery'
    $recProc = Start-Process $script:Exe -ArgumentList @('--workshop-server', $baseUrl, '--workshop-reality1-test', $recDir, '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0', '-popupwindow', '-logFile', (Join-Path $art 'player-recovery.log')) -PassThru
    $recProc.WaitForExit()
    if ($recProc.ExitCode -ne 0) { throw "Unity recovery test exited $($recProc.ExitCode)" }
    $recJson = Get-Content (Join-Path $recDir 'reality1-test.json') -Raw | ConvertFrom-Json
    if (-not $recJson.enabled -or $recJson.runId -ne 'run_002' -or $recJson.gapCount -lt 1 -or $recJson.seriesCount -le 0) {
        throw "Recovery JSON validation failed: $(Get-Content (Join-Path $recDir 'reality1-test.json') -Raw)"
    }
    if ($recJson.dashboardUrl -ne 'https://localhost:3000/home.html') {
        throw "HTTPS-only dashboardUrl check failed: $(Get-Content (Join-Path $recDir 'reality1-test.json') -Raw)"
    }
    "Recovery verified: runId=$($recJson.runId) gapCount=$($recJson.gapCount) seriesCount=$($recJson.seriesCount) dashboardUrl=$($recJson.dashboardUrl) rejected=$($recJson.dashboardUrlRejected)"

    # 4. 1080p steady-state measurement (>= 30 s)
    Set-MockPhase 'stream'
    $measDir = Join-Path $art 'measure'
    $measProc = Start-Process $script:Exe -ArgumentList @('--workshop-server', $baseUrl, '--workshop-measure', $measDir, '--workshop-measure-seconds', "$MeasureSeconds", '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0', '-popupwindow', '-logFile', (Join-Path $art 'player-measure.log')) -PassThru
    [long]$peakWsBytes = 0
    while (-not $measProc.HasExited) {
        try {
            $measProc.Refresh()
            if ($measProc.PeakWorkingSet64 -gt $peakWsBytes) { $peakWsBytes = $measProc.PeakWorkingSet64 }
        } catch {}
        Start-Sleep -Milliseconds 500
    }
    $measProc.WaitForExit()
    if ($measProc.ExitCode -ne 0) { throw "Unity measure exited $($measProc.ExitCode)" }

    $stats = Get-Content $statsFile -Raw | ConvertFrom-Json
    if ($stats.writeCount -ne 0 -or $stats.getCount -le 0) {
        throw "Upstream read-only check failed: getCount=$($stats.getCount) writeCount=$($stats.writeCount)"
    }
    "Upstream read-only verified: getCount=$($stats.getCount) writeCount=$($stats.writeCount)"
    "Process PeakWorkingSet64: $peakWsBytes bytes ($([Math]::Round($peakWsBytes / 1MB, 2)) MB)"
    Get-Content (Join-Path $measDir 'frametime.json') -Raw
}
finally {
    if ($srvProc -and -not $srvProc.HasExited) { Stop-Process -Id $srvProc.Id -Force -ErrorAction SilentlyContinue }
    if ($mockProc -and -not $mockProc.HasExited) { Stop-Process -Id $mockProc.Id -Force -ErrorAction SilentlyContinue }
}
