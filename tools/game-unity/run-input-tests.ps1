# Runs the RG-031 input tests in the exported release Mono player (build-player.ps1 first), one JSON report per test.
# Usage: run-input-tests.ps1 [-Exe <NightRacer.exe>] [-OutDir <dir>] [-Tests all|name,name] [-TimeoutS 1500]
#        run-input-tests.ps1 -Manual [-Device auto|keyboard|gamepad] [-OutDir <dir>]   (windowed manual lap with the real devices; Esc quits and writes manual.json)
# Exit code: 0 all tests passed, 1 a test failed (or the process timed out), 2 refused data.
param([string]$Exe = '', [string]$OutDir = '', [string]$Tests = 'all', [int]$TimeoutS = 1500, [switch]$Manual, [string]$Device = '')
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = Join-Path $script:Art 'build/NightRacer.exe' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg031/input' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
if ($Manual) {
    $a = @('--input-manual', '--input-report', $OutDir, '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', (Join-Path $OutDir 'manual-player.log'))
    if ($Device) { $a += @('--input-device', $Device) }
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $p.WaitForExit()
    "manual drive ended, exit=$($p.ExitCode); report: $(Join-Path $OutDir 'manual.json')"
    exit $p.ExitCode
}
$log = Join-Path $OutDir 'player-input.log'
$a = @('--input-test', $Tests, '--input-report', $OutDir, '-batchmode', '-nographics', '-logFile', $log)
$p = Start-Process $Exe -ArgumentList $a -PassThru
$sw = [Diagnostics.Stopwatch]::StartNew()
if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit(); "TIMEOUT after $TimeoutS s"; exit 1 }
"player exit=$($p.ExitCode) wall=$([int]$sw.Elapsed.TotalSeconds) s"
$worst = $p.ExitCode
Get-ChildItem $OutDir -Filter '*.json' | Where-Object { $_.Name -ne 'manual.json' } | Sort-Object Name | ForEach-Object {
    $r = Get-Content $_.FullName -Raw | ConvertFrom-Json
    if ($r.schema -ne 'nr-input-test-1') { return }
    $bad = @($r.checks | Where-Object { -not $_.pass })
    "  {0,-16} {1,-7} checks={2} failed={3}" -f $r.scenario, $r.status, $r.checks.Count, $bad.Count
    $bad | ForEach-Object { "    FAIL: $($_.name) :: $($_.detail)" }
    $r.laps | ForEach-Object { "    lap [{0}] completed={1} time={2:N1} s wall contacts={3} max offset={4:N1} m switches={5}" -f $_.label, $_.completed, $_.lapTimeS, $_.wallEnters, $_.maxOffsetM, $_.deviceSwitches }
}
exit $worst
