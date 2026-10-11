# Runs the RG-033 HUD tests in the exported release Mono player (build-player.ps1 first), one JSON report per test and plugin.
# Usage: run-hud-tests.ps1 [-Exe <NightRacer.exe>] [-OutDir <dir>] [-Plugins testrig,dummy] [-Resolutions 1280x720,1920x1080] [-TimeoutS 900] [-SkipGraphics]
#        run-hud-tests.ps1 -Manual [-DemoGearbox] [-Tach dial|bar] [-Plugin testrig|dummy] [-OutDir <dir>]
#            windowed drive of the playground with the real devices and the real HUD. -DemoGearbox adds a SCRIPTED gear / rpm (tachometer review, until RG-025).
# Batch part (-batchmode -nographics): unit, telemetry, gearbox, overlay. Graphics part (windowed, borderless, GPU): alloc, shots per plugin and resolution.
# Exit code: 0 all tests passed, 1 a test failed (or a process timed out or a report is missing).
param([string]$Exe = '', [string]$OutDir = '', [string[]]$Plugins = @('testrig', 'dummy'), [string[]]$Resolutions = @('1280x720', '1920x1080'),
      [int]$TimeoutS = 900, [switch]$SkipGraphics, [switch]$Manual, [switch]$DemoGearbox, [string]$Tach = '', [string]$Plugin = 'testrig')
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = Join-Path $script:Art 'build/NightRacer.exe' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg033/hud' }
if (-not (Test-Path $Exe)) { "player not built: $Exe"; exit 2 }
New-Item -ItemType Directory -Force $OutDir | Out-Null
if (-not $Manual) { Get-ChildItem $OutDir -Filter "*.json" -ErrorAction SilentlyContinue | Remove-Item }   # no stale reports in the summary

if ($Manual) {
    $a = @('--playground-report', $OutDir, '--plugin', $Plugin, '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', (Join-Path $OutDir 'manual-player.log'))
    if ($DemoGearbox) { $a += '--hud-demo-gearbox' }
    if ($Tach) { $a += @('--hud-tach', $Tach) }
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $p.WaitForExit()
    "manual drive ended, exit=$($p.ExitCode); report: $(Join-Path $OutDir 'manual.json')"
    exit $p.ExitCode
}

$script:worst = 0
function Run-Player([string]$Label, [string[]]$Args2, [bool]$Batch) {
    $log = Join-Path $OutDir "player-$Label.log"
    $a = $Args2 + @('--hud-report', $OutDir, '-logFile', $log)
    if ($Batch) { $a += @('-batchmode', '-nographics') } else { $a += @('-screen-fullscreen', '0', '-popupwindow') }
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $sw = [Diagnostics.Stopwatch]::StartNew()
    if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit(); "TIMEOUT $Label after $TimeoutS s"; $script:worst = 1; return }
    "{0,-26} exit={1} wall={2} s" -f $Label, $p.ExitCode, [int]$sw.Elapsed.TotalSeconds
    if ($p.ExitCode -gt $script:worst) { $script:worst = $p.ExitCode }
}

$first = $true
foreach ($pl in $Plugins) {
    $tests = if ($first) { 'unit,telemetry,gearbox,overlay' } else { 'telemetry,gearbox' }
    Run-Player "batch-$pl" @('--hud-test', $tests, '--plugin', $pl) $true
    $first = $false
}
if (-not $SkipGraphics) {
    foreach ($pl in $Plugins) {
        foreach ($res in $Resolutions) {
            $wh = $res.Split('x')
            $tests = if ($res -eq $Resolutions[0]) { 'alloc,shots' } else { 'shots' }
            $a = @('--hud-test', $tests, '--plugin', $pl, '--hud-expect', $res, '-screen-width', $wh[0], '-screen-height', $wh[1])
            if ($res -eq $Resolutions[0] -and $pl -eq $Plugins[0]) { $a += '--hud-gearbox-shots' }
            Run-Player "gfx-$pl-$res" $a $false
        }
    }
}

Get-ChildItem $OutDir -Filter '*.json' | Where-Object { $_.Name -ne 'manual.json' } | Sort-Object Name | ForEach-Object {
    $r = Get-Content $_.FullName -Raw | ConvertFrom-Json
    if ($r.schema -ne 'nr-hud-test-1') { return }
    $bad = @($r.checks | Where-Object { -not $_.pass })
    "  {0,-34} {1,-7} checks={2} failed={3}" -f $_.BaseName, $r.status, $r.checks.Count, $bad.Count
    $bad | ForEach-Object { "    FAIL: $($_.name) :: $($_.detail)" }
    if ($r.status -ne 'pass') { $script:worst = 1 }
}
exit $script:worst
