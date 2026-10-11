# Runs the RG-032 camera tests in the exported release Mono player (build-player.ps1 first), one JSON report per test.
# Usage: run-camera-tests.ps1 [-Exe <NightRacerCamera.exe>] [-OutDir <dir>] [-Tests all|name,name] [-TimeoutS 1800]
#        run-camera-tests.ps1 -Manual [-OutDir <dir>]   (windowed manual drive with the real devices and the real camera settings; Esc quits and writes manual.json)
# Exit code: 0 all tests passed, 1 a test failed (or the process timed out), 2 refused data.
param([string]$Exe = '', [string]$OutDir = '', [string]$Tests = 'all', [int]$TimeoutS = 1800, [switch]$Manual)
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = $script:Exe }
if (-not $OutDir) { $OutDir = Join-Path $script:Art 'camera' }
if (-not (Test-Path $Exe)) { "player not built: $Exe"; exit 2 }
New-Item -ItemType Directory -Force $OutDir | Out-Null
if ($Manual) {
    $a = @('--camera-manual', '--camera-report', $OutDir, '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', (Join-Path $OutDir 'manual-player.log'))
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $p.WaitForExit()
    "manual drive ended, exit=$($p.ExitCode); report: $(Join-Path $OutDir 'manual.json')"
    exit $p.ExitCode
}
$log = Join-Path $OutDir 'player-camera.log'
$a = @('--camera-test', $Tests, '--camera-report', $OutDir, '-batchmode', '-nographics', '-logFile', $log)
$p = Start-Process $Exe -ArgumentList $a -PassThru
$sw = [Diagnostics.Stopwatch]::StartNew()
if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit(); "TIMEOUT after $TimeoutS s"; exit 1 }
"player exit=$($p.ExitCode) wall=$([int]$sw.Elapsed.TotalSeconds) s"
$worst = $p.ExitCode
Get-ChildItem $OutDir -Filter '*.json' | Where-Object { $_.Name -ne 'manual.json' } | Sort-Object Name | ForEach-Object {
    $r = Get-Content $_.FullName -Raw | ConvertFrom-Json
    if ($r.schema -ne 'nr-camera-test-1') { return }
    $bad = @($r.checks | Where-Object { -not $_.pass })
    "  {0,-22} {1,-7} checks={2} failed={3}" -f $r.scenario, $r.status, $r.checks.Count, $bad.Count
    $bad | ForEach-Object { "    FAIL: $($_.name) :: $($_.detail)" }
    $r.segments | ForEach-Object { "    seg {0,-14} triples={1,6} M1={2,8:N2} mm  M2={3,7:N4} deg  M3={4,8:N2} mm  (car {5:N2} mm)" -f $_.segment, $_.triples, $_.carInCameraRmsMm, $_.cameraYawRmsDeg, $_.cameraWorldRmsMm, $_.carWorldRmsMm }
}
exit $worst
