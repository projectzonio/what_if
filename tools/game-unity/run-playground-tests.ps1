# Runs the RG-036 playground tests in the exported release Mono player (build-player.ps1 first), one JSON report per test.
# Usage: run-playground-tests.ps1 [-Exe <NightRacer.exe>] [-OutDir <dir>] [-Tests all|name,name] [-TimeoutS 1800] [-Hz 50]
#        run-playground-tests.ps1 -Manual [-OutDir <dir>]   (windowed drive of the playground with the real devices; Esc quits and writes manual.json)
# Tests: world, surface, friction, drop, lap, reset.
# Exit code: 0 all tests passed, 1 a test failed (or the process timed out), 2 refused data.
param([string]$Exe = '', [string]$OutDir = '', [string]$Tests = 'all', [int]$TimeoutS = 1800, [switch]$Manual)
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = Join-Path $script:Art 'build/NightRacer.exe' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg036/playground' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
if ($Manual) {
    $a = @('--playground-report', $OutDir, '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', (Join-Path $OutDir 'manual-player.log'))
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $p.WaitForExit()
    "manual drive ended, exit=$($p.ExitCode); report: $(Join-Path $OutDir 'manual.json')"
    exit $p.ExitCode
}
$log = Join-Path $OutDir 'player-playground.log'
$a = @('--playground-test', $Tests, '--playground-report', $OutDir, '-batchmode', '-nographics', '-logFile', $log)
$p = Start-Process $Exe -ArgumentList $a -PassThru
$sw = [Diagnostics.Stopwatch]::StartNew()
if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit(); "TIMEOUT after $TimeoutS s"; exit 1 }
"player exit=$($p.ExitCode) wall=$([int]$sw.Elapsed.TotalSeconds) s"
$worst = $p.ExitCode
Get-ChildItem $OutDir -Filter '*.json' | Where-Object { $_.Name -ne 'manual.json' } | Sort-Object Name | ForEach-Object {
    $r = Get-Content $_.FullName -Raw | ConvertFrom-Json
    if ($r.schema -ne 'nr-playground-test-1') { return }
    $bad = @($r.checks | Where-Object { -not $_.pass })
    "  {0,-10} {1,-7} checks={2} failed={3}" -f $r.scenario, $r.status, $r.checks.Count, $bad.Count
    $bad | ForEach-Object { "    FAIL: $($_.name) :: $($_.detail)" }
}
exit $worst
