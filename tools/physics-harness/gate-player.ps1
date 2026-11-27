# RG-028 packaged-player gate (release Mono player, Windows x64). Prerequisite: a player built WITHOUT plugins:
#   tools/game-unity/build-player.ps1 -BuildOut <Build> -NoPlugins
# Sequence (every "run" is a fresh process = a restart; the player scans Plugins/Physics once at startup):
#   1  package arcade-u2, sim-lite and the fixtures testrig, dummy; hash every core file of the player (all but Plugins/Physics and UserData)
#   2  packaged smoke test per plugin (30 s of simulation, in-engine plugin Step cost in the report): arcade-u2, sim-lite, testrig, dummy
#   3  the THIRD DLL: dummy-3 is built and packaged AFTER the player, smoke with --plugin dummy-3, core hashes unchanged
#   4  settings switch after a restart: UserData/physics.json = sim-lite, then arcade-u2, then dummy-3 (scripted autodrive, no rebuild)
# Holds the measurement lock + notebook slot for the whole script. Output: <OutDir>/{summary.txt, cpu-engine.md, smoke-<id>/, drive-<tag>/, core_hashes_*.txt}.
# Exit code: 0 all expectations met, 1 otherwise.
param([string]$Build = '', [string]$OutDir = '', [double]$SmokeSeconds = 30, [int]$AutoSeconds = 6, [int]$TimeoutS = 240)
. "$PSScriptRoot/../game-unity/env.ps1"
if (-not $Build) { $Build = Join-Path $script:Art 'build' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg028/player' }
$exe = Join-Path $Build 'NightRacer.exe'
if (-not (Test-Path $exe)) { "no player at $exe (build-player.ps1 -BuildOut $Build -NoPlugins first)"; exit 1 }
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$own = Enter-MeasureLock 'RG-028 player gate'
$plugins = Join-Path $Build 'Plugins/Physics'
$userDir = Join-Path $Build 'UserData'
$userFile = Join-Path $userDir 'physics.json'
$lines = New-Object System.Collections.Generic.List[string]
$script:fail = 0
function Say([string]$s) { $lines.Add($s); Write-Host $s }
function Expect([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fail++ }
    Say ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if ($detail) { " :: $detail" } else { '' }))
}
function Core-Hashes {
    Get-ChildItem $Build -Recurse -File | Where-Object { $_.FullName -notlike "$plugins*" -and $_.FullName -notlike "$userDir*" } | Sort-Object FullName |
        ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.FullName.Substring($Build.Length + 1) }
}
function Set-User([string]$json) {
    New-Item -ItemType Directory -Force $userDir | Out-Null
    if ($null -eq $json) { Remove-Item $userFile -ErrorAction SilentlyContinue } else { [IO.File]::WriteAllText($userFile, $json, (New-Object Text.UTF8Encoding($false))) }
}
function Metric($rep, [string]$name) { $m = @($rep.metrics | Where-Object { $_.name -eq $name }); if ($m.Count) { [double]$m[0].value } else { $null } }
function Drive([string]$tag, [string[]]$extra = @(), [int]$seconds = 8) {
    $dir = Join-Path $OutDir "drive-$tag"
    New-Item -ItemType Directory -Force $dir | Out-Null
    $log = Join-Path $dir 'player.log'
    $a = @('--playground-report', $dir, '--playground-seconds', "$seconds", '-screen-width', '640', '-screen-height', '360', '-screen-fullscreen', '0', '-logFile', $log) + $extra
    $p = Start-Process $exe -ArgumentList $a -PassThru
    if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit(); Say "TIMEOUT $tag" }
    $rep = $null
    $json = Join-Path $dir 'manual.json'
    if (Test-Path $json) { $rep = Get-Content $json -Raw | ConvertFrom-Json }
    $text = if (Test-Path $log) { Get-Content $log -Raw } else { '' }
    Say ("drive {0}: exit={1} plugin='{2}' status={3} args=[{4}]" -f $tag, $p.ExitCode, $(if ($rep) { $rep.plugin } else { '' }), $(if ($rep) { $rep.status } else { 'no report' }), ($extra -join ' '))
    return @{ Exit = $p.ExitCode; Rep = $rep; Log = $text }
}
function Smoke([string]$id) {
    $dir = Join-Path $OutDir "smoke-$id"
    New-Item -ItemType Directory -Force $dir | Out-Null
    $rep = Join-Path $dir 'smoke-report.json'
    & "$PSScriptRoot/../game-unity/run-smoke.ps1" -Exe $exe -Report $rep -Seconds $SmokeSeconds -Plugin $id -TimeoutS $TimeoutS | Out-File (Join-Path $dir 'run-smoke.txt') -Encoding utf8
    $code = $LASTEXITCODE
    $r = if (Test-Path $rep) { Get-Content $rep -Raw | ConvertFrom-Json } else { $null }
    return @{ Exit = $code; Rep = $r }
}

try {
    Say "RG-028 player gate; player $exe; $(Get-Date -Format o)"
    Set-User $null
    & "$PSScriptRoot/../game-unity/package-plugins.ps1" -BuildOut $Build -Ids @('arcade-u2', 'sim-lite', 'testrig', 'dummy') -Clean | Out-File (Join-Path $OutDir 'package-initial.txt') -Encoding utf8
    Expect 'packaging arcade-u2, sim-lite, testrig, dummy exits 0' ($LASTEXITCODE -eq 0)
    $before = Core-Hashes
    $before | Set-Content (Join-Path $OutDir 'core_hashes_before.txt') -Encoding ascii
    $playerTime = (Get-Item $exe).LastWriteTimeUtc

    # ---- 2. packaged smoke per plugin
    $cpu = @()
    foreach ($id in 'arcade-u2', 'sim-lite', 'testrig', 'dummy') {
        $s = Smoke $id
        $failedChecks = if ($s.Rep) { @($s.Rep.checks | Where-Object { -not $_.pass }) } else { @() }
        Expect "smoke --plugin ${id}: exit 0, report ok, every check passed ($SmokeSeconds s)" ($s.Exit -eq 0 -and $s.Rep -and $s.Rep.plugin -eq $id -and $failedChecks.Count -eq 0) ("exit $($s.Exit); " + (($failedChecks | ForEach-Object { "$($_.name): $($_.detail)" }) -join ' | '))
        if ($s.Rep) { $cpu += [pscustomobject]@{ Id = $id; R = $s.Rep } }
    }

    # ---- 3. the third DLL, packaged after the player
    $stamp = 'rg028-late-' + (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ')
    & "$PSScriptRoot/../game-unity/package-plugins.ps1" -BuildOut $Build -Ids dummy-3 -Stamp $stamp | Out-File (Join-Path $OutDir 'package-dummy-3.txt') -Encoding utf8
    Expect 'packaging the third DLL dummy-3 after the player exits 0' ($LASTEXITCODE -eq 0)
    $d3dll = Get-Item (Join-Path $plugins 'dummy-3/NightRacer.Physics.Plugins.Dummy3.dll')
    $s3 = Smoke 'dummy-3'
    $f3 = if ($s3.Rep) { @($s3.Rep.checks | Where-Object { -not $_.pass }) } else { @() }
    Expect 'third DLL: a plugin built after the player is discovered and runs the packaged smoke test (--plugin dummy-3)' ($s3.Exit -eq 0 -and $s3.Rep -and $s3.Rep.plugin -eq 'dummy-3' -and $f3.Count -eq 0 -and $d3dll.LastWriteTimeUtc -gt $playerTime) ("exit $($s3.Exit); dll $($d3dll.LastWriteTimeUtc.ToString('o')) vs player $($playerTime.ToString('o')); " + (($f3 | ForEach-Object { "$($_.name): $($_.detail)" }) -join ' | '))
    if ($s3.Rep) { $cpu += [pscustomobject]@{ Id = 'dummy-3'; R = $s3.Rep } }
    $after = Core-Hashes
    $after | Set-Content (Join-Path $OutDir 'core_hashes_after.txt') -Encoding ascii
    Expect 'core files of the player are byte-identical before/after the third DLL (only Plugins/Physics and UserData changed)' (($before -join "`n") -eq ($after -join "`n")) "$($before.Count) files hashed"

    # ---- 4. settings switch after a restart
    Set-User '{ "version": 1, "plugin": "sim-lite" }'
    $r1 = Drive 'user-sim-lite' @('--playground-autodrive', "$AutoSeconds")
    Set-User '{ "version": 1, "plugin": "arcade-u2" }'
    $r2 = Drive 'user-arcade-u2' @('--playground-autodrive', "$AutoSeconds")
    Set-User '{ "version": 1, "plugin": "dummy-3" }'
    $r3 = Drive 'user-dummy-3' @('--playground-autodrive', "$AutoSeconds")
    Set-User '{ "version": 1, "plugin": "sim-lite" }'
    $r4 = Drive 'user-sim-lite-again' @('--playground-autodrive', "$AutoSeconds")
    Set-User $null
    $v1 = Metric $r1.Rep 'autodrive_speed_at_end'; $v2 = Metric $r2.Rep 'autodrive_speed_at_end'; $v3 = Metric $r3.Rep 'autodrive_speed_at_end'; $v4 = Metric $r4.Rep 'autodrive_speed_at_end'
    Expect 'switch: UserData/physics.json = sim-lite selects sim-lite after a restart' ($r1.Exit -eq 0 -and $r1.Rep.plugin -eq 'sim-lite' -and $r1.Log -match "physics plugin: sim-lite \(requested 'sim-lite' from user settings")
    Expect 'switch: UserData/physics.json = arcade-u2 selects arcade-u2 after a restart' ($r2.Exit -eq 0 -and $r2.Rep.plugin -eq 'arcade-u2' -and $r2.Log -match "physics plugin: arcade-u2 \(requested 'arcade-u2' from user settings")
    Expect 'switch: UserData/physics.json = dummy-3 (the third DLL) selects dummy-3 after a restart' ($r3.Exit -eq 0 -and $r3.Rep.plugin -eq 'dummy-3' -and $r3.Log -match "physics plugin: dummy-3 \(requested 'dummy-3' from user settings")
    Expect 'switch: and back to sim-lite (a second restart, same result as the first)' ($r4.Exit -eq 0 -and $r4.Rep.plugin -eq 'sim-lite')
    Expect 'switch: the same scripted input gives measurably different motion for sim-lite and arcade-u2' ($null -ne $v1 -and $null -ne $v2 -and $v1 -gt 1 -and $v2 -gt 1 -and [Math]::Abs($v1 - $v2) -gt 0.5) ("speed after $AutoSeconds s: sim-lite $v1 m/s, arcade-u2 $v2 m/s, dummy-3 $v3 m/s, sim-lite again $v4 m/s")
    Expect 'switch: no plugin step was rejected or threw in any drive' ((@($r1, $r2, $r3, $r4) | Where-Object { (Metric $_.Rep 'adapter_rejected_steps') -ne 0 -or (Metric $_.Rep 'adapter_step_exceptions') -ne 0 }).Count -eq 0)
    $after2 = Core-Hashes
    Expect 'core files of the player unchanged by the whole sequence' (($before -join "`n") -eq ($after2 -join "`n"))

    # ---- in-engine CPU table
    $md = New-Object System.Collections.Generic.List[string]
    $md.Add('# In-engine plugin cost (RG-028)'); $md.Add('')
    $md.Add("Release Mono player, packaged smoke test, $SmokeSeconds s of simulation at 50 Hz on $env:COMPUTERNAME (i3-1215U / Intel UHD notebook). Stopwatch ticks around ``IPhysicsPlugin.Step`` alone (``plugin``) and around the whole adapter FixedUpdate (contacts, validation, plugin, force application). The first 16 384 plugin calls are kept for the percentiles. Smoke car: one 4-wheel car on a flat plane, wheels cast rays against the plane.")
    $md.Add(''); $md.Add('| plugin | steps | plugin mean us | p50 us | p95 us | p99 us | plugin max us | adapter mean us | adapter max us | share of 20 ms (plugin mean) |'); $md.Add('|---|---|---|---|---|---|---|---|---|---|')
    foreach ($c in $cpu) {
        $r = $c.R
        $md.Add([string]::Format([Globalization.CultureInfo]::InvariantCulture, '| {0} | {1} | {2:F2} | {3:F2} | {4:F2} | {5:F2} | {6:F1} | {7:F2} | {8:F1} | {9:F4} % |', $c.Id, $r.pluginStepCalls, $r.pluginStepMeanUs, $r.pluginStepP50Us, $r.pluginStepP95Us, $r.pluginStepP99Us, $r.pluginStepMaxUs, $r.adapterStepMeanUs, $r.adapterStepMaxUs, ($r.pluginStepMeanUs / 20000 * 100)))
    }
    $md | Set-Content (Join-Path $OutDir 'cpu-engine.md') -Encoding utf8
    Say ''; $md | ForEach-Object { Say $_ }
    Say ''; Say "failed expectations: $script:fail"
    $lines | Set-Content (Join-Path $OutDir 'summary.txt') -Encoding utf8
}
finally { Set-User $null; if ($own) { Exit-MeasureLock } }
if ($script:fail -gt 0) { exit 1 }
exit 0
