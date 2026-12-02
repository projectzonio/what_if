# Verifies Reality 1 bidirectional unit assembly (sim -> Unity, Unity -> sim, NEW_RUN re-sync),
# Reality 2 isolation (modules.v0.json -> 404), and 1080p frametime/RAM/GC against WI-032 baseline (WI-040).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/measure-reality1-assembly.ps1 [-MeasureSeconds 35] [-ServerPort 5286]
param(
    [int]$MeasureSeconds = 35,
    [int]$ServerPort = 5286,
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

$art = Join-Path $script:Root 'artifacts/wi040'
$tempDir = Join-Path $script:Root 'artifacts/tmp/temp'
New-Item -ItemType Directory -Force $art, $tempDir, (Join-Path $art 'server-state'), (Join-Path $art 'server-state-r2'), (Join-Path $art 'assembly'), (Join-Path $art 'resync'), (Join-Path $art 'reality2'), (Join-Path $art 'measure') | Out-Null
$env:TEMP = $tempDir; $env:TMP = $tempDir; $env:TMPDIR = $tempDir

$controlFile = Join-Path $art 'mock-control.json'
$statsFile = Join-Path $art 'mock-stats.json'
$mockLog = Join-Path $art 'mock.log'
$serverLog = Join-Path $art 'server.log'

$busy4174 = Get-NetTCPConnection -LocalPort 4174 -State Listen -ErrorAction SilentlyContinue
if ($busy4174) { throw "Port 4174 is already in use; stop the existing process before running Reality 1 assembly verification." }

function Set-MockPhase([string]$phase) {
    [System.IO.File]::WriteAllText($controlFile, "{`"phase`":`"$phase`"}")
}

Set-MockPhase 'run1'

$serverProj = Join-Path $script:Root 'src/WhatIf.Workshop.Server/WhatIf.Workshop.Server.csproj'
& dotnet build $serverProj -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw "WhatIf.Workshop.Server build failed" }

$mockProc = $null
$srvProc = $null
$srvR2Proc = $null

try {
    $env:MOCK_ZONIO_PORT = '4174'
    $env:MOCK_CONTROL_FILE = $controlFile
    $env:MOCK_STATS_FILE = $statsFile
    $env:MOCK_READONLY = '0'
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
            $u = Invoke-RestMethod -Uri "$baseUrl/v0/zonio/units" -TimeoutSec 2
            if ($u.runId -eq 'run_001' -and $u.capabilities.canAssemble -and $u.units.Count -ge 1) { $ready = $true; break }
        } catch {}
    }
    if (-not $ready) { throw "Workshop server did not become ready with run_001 + assembly capabilities" }
    "Server ready with run_001 + assembly capabilities"

    # 1 & 2. sim -> Unity + Unity -> sim (create, link, remove)
    $asmDir = Join-Path $art 'assembly'
    $asmProc = Start-Process $script:Exe -ArgumentList @('--workshop-server', $baseUrl, '--workshop-reality1-assembly', $asmDir, '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0', '-popupwindow', '-logFile', (Join-Path $art 'player-assembly.log')) -PassThru
    $asmProc.WaitForExit()
    if ($asmProc.ExitCode -ne 0) { throw "Unity assembly test exited $($asmProc.ExitCode)" }
    $asmJson = Get-Content (Join-Path $asmDir 'reality1-assembly.json') -Raw | ConvertFrom-Json
    if (-not $asmJson.ok -or $asmJson.initialUnits -lt 1 -or $asmJson.afterCreateUnits -le $asmJson.initialUnits -or $asmJson.createStatus -ne 'confirmed' -or $asmJson.linkStatus -ne 'confirmed' -or $asmJson.removeStatus -ne 'confirmed') {
        throw "Assembly JSON validation failed: $(Get-Content (Join-Path $asmDir 'reality1-assembly.json') -Raw)"
    }
    "Assembly verified: initialUnits=$($asmJson.initialUnits) afterCreate=$($asmJson.afterCreateUnits) visuals=$($asmJson.visualsAfterCreate) key=$($asmJson.createIdempotencyKey)"

    # 3. NEW_RUN re-sync (run_002, clean reset without duplicates)
    Set-MockPhase 'run2_start'
    $run2Ready = $false
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        try {
            $u2 = Invoke-RestMethod -Uri "$baseUrl/v0/zonio/units" -TimeoutSec 2
            if ($u2.runId -eq 'run_002' -and $u2.units.Count -eq 1) { $run2Ready = $true; break }
        } catch {}
    }
    if (-not $run2Ready) { throw "Server did not re-sync cleanly on NEW_RUN run_002" }

    $resyncDir = Join-Path $art 'resync'
    $resyncProc = Start-Process $script:Exe -ArgumentList @('--workshop-server', $baseUrl, '--workshop-reality1-test', $resyncDir, '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0', '-popupwindow', '-logFile', (Join-Path $art 'player-resync.log')) -PassThru
    $resyncProc.WaitForExit()
    if ($resyncProc.ExitCode -ne 0) { throw "Unity NEW_RUN resync test exited $($resyncProc.ExitCode)" }
    $resyncJson = Get-Content (Join-Path $resyncDir 'reality1-test.json') -Raw | ConvertFrom-Json
    if (-not $resyncJson.enabled -or $resyncJson.runId -ne 'run_002' -or $resyncJson.unitsCount -ne 1) {
        throw "NEW_RUN resync validation failed: $(Get-Content (Join-Path $resyncDir 'reality1-test.json') -Raw)"
    }
    "NEW_RUN re-sync verified: runId=$($resyncJson.runId) unitsCount=$($resyncJson.unitsCount) unitVisualCount=$($resyncJson.unitVisualCount)"

    # 4. 1080p steady-state measurement (>= 30 s) in Reality 1 with unit visuals active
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

    # Stop Reality 1 server before Reality 2 check
    Stop-Process -Id $srvProc.Id -Force -ErrorAction SilentlyContinue
    $srvProc.WaitForExit()
    $srvProc = $null

    # 5. Reality 2 check (modules.v0.json -> 404, panels & assembler hidden)
    $r2Port = $ServerPort + 1
    $r2Args = @(
        'run', '--no-build', '--no-launch-profile', '--project', $serverProj, '-c', 'Release', '--',
        '--port', "$r2Port",
        '--state-dir', (Join-Path $art 'server-state-r2'),
        '--data-dir', (Join-Path $script:Root 'data/workshop'),
        '--modules-file', (Join-Path $script:Root 'data/workshop/modules.v0.json')
    )
    $srvR2Proc = Start-Process 'dotnet' -ArgumentList $r2Args -RedirectStandardOutput (Join-Path $art 'server-r2.log') -RedirectStandardError (Join-Path $art 'server-r2.err.log') -PassThru -NoNewWindow
    $r2Url = "http://127.0.0.1:$r2Port"
    $r2Ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        try {
            $h = Invoke-RestMethod -Uri "$r2Url/v0/health" -TimeoutSec 2
            if ($h.ok) { $r2Ready = $true; break }
        } catch {}
    }
    if (-not $r2Ready) { throw "Reality 2 server did not become ready" }

    $r2Dir = Join-Path $art 'reality2'
    $r2Proc = Start-Process $script:Exe -ArgumentList @('--workshop-server', $r2Url, '--workshop-reality1-test', $r2Dir, '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0', '-popupwindow', '-logFile', (Join-Path $art 'player-r2.log')) -PassThru
    $r2Proc.WaitForExit()
    if ($r2Proc.ExitCode -ne 0) { throw "Unity Reality 2 test exited $($r2Proc.ExitCode)" }
    $r2Json = Get-Content (Join-Path $r2Dir 'reality1-test.json') -Raw | ConvertFrom-Json
    if ($r2Json.enabled) {
        throw "Reality 2 check failed: enabled=$($r2Json.enabled)"
    }
    "Reality 2 verified: enabled=$($r2Json.enabled) (panels and assembler hidden)"

    $stats = Get-Content $statsFile -Raw | ConvertFrom-Json
    "Upstream mock stats: getCount=$($stats.getCount) writeCount=$($stats.writeCount) actions=$($stats.controlActions -join ',')"
    "Process PeakWorkingSet64: $peakWsBytes bytes ($([Math]::Round($peakWsBytes / 1MB, 2)) MB)"
    Get-Content (Join-Path $measDir 'frametime.json') -Raw
}
finally {
    if ($srvProc -and -not $srvProc.HasExited) { Stop-Process -Id $srvProc.Id -Force -ErrorAction SilentlyContinue }
    if ($srvR2Proc -and -not $srvR2Proc.HasExited) { Stop-Process -Id $srvR2Proc.Id -Force -ErrorAction SilentlyContinue }
    if ($mockProc -and -not $mockProc.HasExited) { Stop-Process -Id $mockProc.Id -Force -ErrorAction SilentlyContinue }
}
