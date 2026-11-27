# Runs the RG-023 physics scenarios in the exported release Mono player (Mono, no Development flag), one JSON report per scenario and rate.
#   50 Hz: all scenarios;  100 Hz: flat-dummy, flat-testrig, bump, ramp (the brief's minimum repeat set).
# Usage: run-physics-tests.ps1 [-Exe <NightRacer.exe>] [-OutDir <dir>] [-Rates 50,100] [-TimeoutS 900]
# Exit code: 0 all scenarios passed, 1 a scenario failed (or the process timed out), 2 refused data.
param([string]$Exe = '', [string]$OutDir = '', [int[]]$Rates = @(50, 100), [int]$TimeoutS = 900)
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = Join-Path $script:Art 'build/NightRacer.exe' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg023/physics' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$worst = 0
foreach ($hz in $Rates) {
    $tests = if ($hz -eq 50) { 'all' } else { 'flat-dummy,flat-testrig,bump,ramp' }
    $log = Join-Path $OutDir "player-$hz`hz.log"
    $a = @('--physics-test', $tests, '--physics-report', $OutDir, '--physics-hz', "$hz", '-batchmode', '-nographics', '-logFile', $log)
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $sw = [Diagnostics.Stopwatch]::StartNew()
    if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit(); "TIMEOUT after $TimeoutS s at $hz Hz"; $worst = [Math]::Max($worst, 1); continue }
    "$hz Hz: player exit=$($p.ExitCode) wall=$([int]$sw.Elapsed.TotalSeconds) s"
    $worst = [Math]::Max($worst, $p.ExitCode)
    Get-ChildItem $OutDir -Filter "*-$hz`hz.json" | Sort-Object Name | ForEach-Object {
        $r = Get-Content $_.FullName -Raw | ConvertFrom-Json
        $bad = @($r.checks | Where-Object { -not $_.pass })
        "  {0,-15} {1,-7} steps={2} checks={3} failed={4}" -f $r.scenario, $r.status, $r.fixedSteps, $r.checks.Count, $bad.Count
        $bad | ForEach-Object { "    FAIL: $($_.name) :: $($_.detail)" }
    }
}
exit $worst
