# RG-022 player evidence: post-build plugin loading, settings selection, fallbacks and the broken-folder table in the exported release Mono player.
# Prerequisite: a player built WITHOUT plugins:  build-player.ps1 -BuildOut <ProofBuild> -NoPlugins
# Usage: run-plugin-tests.ps1 [-ProofBuild <dir>] [-OutDir <dir>] [-DriveSeconds 8] [-AutoSeconds 4]
# Sequence (each "run" is a fresh process = a restart; the player scans Plugins/Physics once at startup):
#   A  run0 empty folder -> the drive refuses (exit 3) | +arcade-u2 -> run1 | +sim-lite -> run2 (both offered)
#      UserData/physics.json = sim-lite -> run3 (scripted autodrive) | = arcade-u2 -> run4 (same script): selection without rebuild, behaviour differs
#      +probe built AFTER the player (time stamp) -> run5 --plugin probe | core files of the build unchanged
#   B  broken-folder table (plugin CLI make-broken) next to the good plugins -> run6 user selects fault-init (Initialize throws -> fallback),
#      run7 --plugin nope (fallback notice), run8 --plugin fault-step (Step throws -> rejected steps / fault latch, no crash),
#      run9 broken UserData/physics.json (layer rejected), run10 handling override from UserData, physics scenarios plugin-settings + plugin-exceptions
# Exit code: 0 all expectations met, 1 otherwise. Summary: <OutDir>/summary.txt
param([string]$ProofBuild = '', [string]$OutDir = '', [int]$DriveSeconds = 8, [int]$AutoSeconds = 4, [int]$TimeoutS = 180)
. "$PSScriptRoot/env.ps1"
if (-not $ProofBuild) { $ProofBuild = Join-Path $script:Root 'artifacts/rg022/proof-build' }
if (-not $OutDir) { $OutDir = Join-Path $script:Root 'artifacts/rg022/player' }
$exe = Join-Path $ProofBuild 'NightRacer.exe'
if (-not (Test-Path $exe)) { "no player at $exe (build-player.ps1 -BuildOut $ProofBuild -NoPlugins first)"; exit 1 }
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$plugins = Join-Path $ProofBuild 'Plugins/Physics'
$userDir = Join-Path $ProofBuild 'UserData'
$userFile = Join-Path $userDir 'physics.json'
$lines = New-Object System.Collections.Generic.List[string]
$script:fail = 0
function Say([string]$s) { $lines.Add($s); Write-Host $s }   # never to the pipeline: Drive returns a hashtable
function Expect([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fail++ }
    Say ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if ($detail) { " :: $detail" } else { '' }))
}
function Core-Hashes {
    Get-ChildItem $ProofBuild -Recurse -File | Where-Object { $_.FullName -notlike "$plugins*" -and $_.FullName -notlike "$userDir*" } | Sort-Object FullName |
        ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.FullName.Substring($ProofBuild.Length + 1) }
}
function Set-User([string]$json) {
    New-Item -ItemType Directory -Force $userDir | Out-Null
    if ($null -eq $json) { Remove-Item $userFile -ErrorAction SilentlyContinue } else { [IO.File]::WriteAllText($userFile, $json, (New-Object Text.UTF8Encoding($false))) }
}
function Metric($rep, [string]$name) { $m = @($rep.metrics | Where-Object { $_.name -eq $name }); if ($m.Count) { [double]$m[0].value } else { $null } }
function Drive([string]$tag, [string[]]$extra = @(), [int]$seconds = $DriveSeconds) {
    $dir = Join-Path $OutDir $tag
    New-Item -ItemType Directory -Force $dir | Out-Null
    $log = Join-Path $dir 'player.log'
    $a = @('--playground-report', $dir, '--playground-seconds', "$seconds", '-screen-width', '640', '-screen-height', '360', '-screen-fullscreen', '0', '-logFile', $log) + $extra
    $p = Start-Process $exe -ArgumentList $a -PassThru
    if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit(); Say "TIMEOUT $tag" }
    $rep = $null
    $json = Join-Path $dir 'manual.json'
    if (Test-Path $json) { $rep = Get-Content $json -Raw | ConvertFrom-Json }
    $text = if (Test-Path $log) { Get-Content $log -Raw } else { '' }
    Say ("{0}: exit={1} plugin='{2}' status={3} args=[{4}]" -f $tag, $p.ExitCode, $(if ($rep) { $rep.plugin } else { '' }), $(if ($rep) { $rep.status } else { 'no report' }), ($extra -join ' '))
    return @{ Exit = $p.ExitCode; Rep = $rep; Log = $text }
}

$tool = Join-Path $script:Art 'plugin-tool/NightRacer.Physics.PluginTool.dll'
Say "RG-022 player plugin tests; player $exe; $(Get-Date -Format o)"
Set-User $null
if (Test-Path $plugins) { Remove-Item $plugins -Recurse -Force }
New-Item -ItemType Directory -Force $plugins | Out-Null
$before = Core-Hashes
$before | Set-Content (Join-Path $OutDir 'core_hashes_before.txt') -Encoding ascii
$playerTime = (Get-Item $exe).LastWriteTimeUtc

# ---------------------------------------------------------------- A. post-build loading proof
$r0 = Drive 'run0-empty'
Expect 'run0: empty Plugins/Physics -> the drive refuses cleanly (exit 3, report status refused)' ($r0.Exit -eq 3 -and $r0.Rep -and $r0.Rep.status -eq 'refused')
Expect 'run0: the log says why' ($r0.Log -match 'the drive cannot start' -and $r0.Log -match 'no valid physics plugin is installed')

& "$PSScriptRoot/package-plugins.ps1" -BuildOut $ProofBuild -Ids arcade-u2 | Out-File (Join-Path $OutDir 'package-arcade-u2.txt') -Encoding utf8
$r1 = Drive 'run1-arcade-u2'
Expect 'run1: arcade-u2 copied in after the build -> discovered and used' ($r1.Exit -eq 0 -and $r1.Rep.plugin -eq 'arcade-u2' -and $r1.Log -match 'offered arcade-u2')

& "$PSScriptRoot/package-plugins.ps1" -BuildOut $ProofBuild -Ids sim-lite | Out-File (Join-Path $OutDir 'package-sim-lite.txt') -Encoding utf8
$r2 = Drive 'run2-both'
Expect 'run2: both offered after a restart, the shipped default arcade-u2 is used' ($r2.Exit -eq 0 -and $r2.Rep.plugin -eq 'arcade-u2' -and $r2.Log -match '2 offered, 0 failure' -and $r2.Log -match 'offered sim-lite')

Set-User '{ "version": 1, "plugin": "sim-lite" }'
$r3 = Drive 'run3-user-sim-lite' @('--playground-autodrive', "$AutoSeconds")
Set-User '{ "version": 1, "plugin": "arcade-u2" }'
$r4 = Drive 'run4-user-arcade-u2' @('--playground-autodrive', "$AutoSeconds")
$v3 = Metric $r3.Rep 'autodrive_speed_at_end'; $v4 = Metric $r4.Rep 'autodrive_speed_at_end'
$d3 = Metric $r3.Rep 'autodrive_distance_at_end'; $d4 = Metric $r4.Rep 'autodrive_distance_at_end'
Expect 'run3: UserData/physics.json = sim-lite selects sim-lite (no rebuild)' ($r3.Exit -eq 0 -and $r3.Rep.plugin -eq 'sim-lite' -and $r3.Log -match "physics plugin: sim-lite \(requested 'sim-lite' from user settings")
Expect 'run4: UserData/physics.json = arcade-u2 selects arcade-u2 (no rebuild)' ($r4.Exit -eq 0 -and $r4.Rep.plugin -eq 'arcade-u2' -and $r4.Log -match "physics plugin: arcade-u2 \(requested 'arcade-u2' from user settings")
Expect 'run3/run4: the same scripted input gives measurably different motion' ($null -ne $v3 -and $null -ne $v4 -and $v3 -gt 1 -and $v4 -gt 1 -and [Math]::Abs($v3 - $v4) -gt 0.5) ("speed after $AutoSeconds s: sim-lite $v3 m/s, arcade-u2 $v4 m/s; distance: sim-lite $d3 m, arcade-u2 $d4 m")
Expect 'run3: the handling carrier gave sim-lite its manifest config' ($r3.Log -match "physics plugin 'sim-lite' handling: plugin manifest config")

Set-User $null
$stamp = 'rg022-late-' + (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ')
& "$PSScriptRoot/package-plugins.ps1" -BuildOut $ProofBuild -Ids probe -Stamp $stamp | Out-File (Join-Path $OutDir 'package-probe.txt') -Encoding utf8
$probeDll = Get-Item (Join-Path $plugins 'probe/NightRacer.Physics.PluginHost.Fixtures.dll')
$r5 = Drive 'run5-late-probe' @('--plugin', 'probe', '--playground-autodrive', "$AutoSeconds")
Expect 'run5: a plugin built after the player is discovered and used (--plugin probe)' ($r5.Exit -eq 0 -and $r5.Rep.plugin -eq 'probe' -and $r5.Log -match [regex]::Escape("build $stamp") -and $probeDll.LastWriteTimeUtc -gt $playerTime) ("probe dll $($probeDll.LastWriteTimeUtc.ToString('o')) vs player exe $($playerTime.ToString('o'))")
# probe has no suspension (the car rests on its hull, 600 N cannot overcome the hull friction): "used" = stepped without rejection; the speed is information only
Expect 'run5: the probe ran every step without rejection or exception' ((Metric $r5.Rep 'adapter_rejected_steps') -eq 0 -and (Metric $r5.Rep 'adapter_step_exceptions') -eq 0) ("speed $(Metric $r5.Rep 'autodrive_speed_at_end') m/s (no suspension, rests on the hull)")

$after = Core-Hashes
$after | Set-Content (Join-Path $OutDir 'core_hashes_after.txt') -Encoding ascii
Expect 'core files of the build unchanged by adding plugins (only Plugins/Physics and UserData changed)' (($before -join "`n") -eq ($after -join "`n")) "$($before.Count) files"

# ---------------------------------------------------------------- B. broken folders, fallbacks, exceptions
$fixtures = Join-Path $script:Art 'plugins/NightRacer.Physics.PluginHost.Fixtures/NightRacer.Physics.PluginHost.Fixtures.dll'
$sdk = Join-Path $script:Art 'sdk/NightRacer.Physics.Sdk.dll'
& dotnet $tool make-broken $plugins --fixtures-dll $fixtures --sdk-dll $sdk --table (Join-Path $OutDir 'broken-table.tsv') | Out-Null
$table = @(Get-Content (Join-Path $OutDir 'broken-table.tsv') | Select-Object -Skip 1 | Where-Object { $_ })

Set-User '{ "version": 1, "plugin": "fault-init" }'
$r6 = Drive 'run6-fault-init'
Expect 'run6: user selects fault-init -> Initialize throws, plugin withdrawn, fallback to the default arcade-u2 with a notice' ($r6.Exit -eq 0 -and $r6.Rep.plugin -eq 'arcade-u2' -and $r6.Log -match "Initialize/Reset of 'fault-init' threw" -and (@($r6.Rep.notes) -join ' ') -match 'failed to start')
foreach ($row in $table) {
    $f = $row -split "`t"
    if ($f[2] -eq 'Runtime') { Expect "table: $($f[0]) ($($f[1])) offered at startup" ($r6.Log -match "offered $([regex]::Escape($f[0])) ") ; continue }
    Expect "table: $($f[0]) ($($f[1])) -> $($f[2])/$($f[3]), not offered, logged" ($r6.Log -match "not offered $([regex]::Escape($f[0])): $($f[2])/$($f[3])")
}
Expect 'run6: the good plugins stay offered next to the broken folders' ($r6.Log -match 'offered arcade-u2 ' -and $r6.Log -match 'offered sim-lite ' -and $r6.Log -match 'offered probe ')

Set-User $null
$r7 = Drive 'run7-unknown' @('--plugin', 'nope')
Expect "run7: --plugin nope -> fallback to arcade-u2 with a notice" ($r7.Exit -eq 0 -and $r7.Rep.plugin -eq 'arcade-u2' -and $r7.Log -match "physics plugin 'nope' \(command line\) is not available; using the default 'arcade-u2'")

$r8 = Drive 'run8-fault-step' @('--plugin', 'fault-step', '--playground-autodrive', '3')
$ex = Metric $r8.Rep 'adapter_step_exceptions'
Expect 'run8: Step throws every step -> caught, counted as rejected, fault latch, the game keeps running (exit 0)' ($r8.Exit -eq 0 -and $r8.Rep.plugin -eq 'fault-step' -and $ex -gt 0 -and (Metric $r8.Rep 'adapter_faulted_at_end') -eq 1 -and $r8.Log -match "Step threw InvalidOperationException") "step exceptions $ex"

Set-User '{ "version": 1, "plugin": '
$r9 = Drive 'run9-broken-user-file'
Expect 'run9: a broken UserData/physics.json is rejected as a whole, the shipped default is used' ($r9.Exit -eq 0 -and $r9.Rep.plugin -eq 'arcade-u2' -and $r9.Log -match 'physics settings: user file: not valid JSON')

$bad = Join-Path $userDir 'sim-bad.json'
[IO.File]::WriteAllText($bad, '{ "schemaVersion": 1, "nonsense": {} }', (New-Object Text.UTF8Encoding($false)))
Set-User '{ "version": 1, "plugin": "sim-lite", "handling": [ { "plugin": "sim-lite", "file": "sim-bad.json" } ] }'
$r10 = Drive 'run10-handling-override'
Expect 'run10: a handling override from UserData reaches the selected plugin (carrier source = user settings)' ($r10.Exit -eq 0 -and $r10.Rep.plugin -eq 'sim-lite' -and $r10.Log -match "physics plugin 'sim-lite' handling: user settings")
Set-User $null
Remove-Item $bad -ErrorAction SilentlyContinue

$pdir = Join-Path $OutDir 'physics'
New-Item -ItemType Directory -Force $pdir | Out-Null
$plog = Join-Path $pdir 'player.log'
$p = Start-Process $exe -ArgumentList @('--physics-test', 'plugin-settings,plugin-exceptions', '--physics-report', $pdir, '-batchmode', '-nographics', '-logFile', $plog) -PassThru
if (-not $p.WaitForExit($TimeoutS * 1000)) { $p.Kill(); $p.WaitForExit() }
foreach ($j in Get-ChildItem $pdir -Filter '*.json') {
    $r = Get-Content $j.FullName -Raw | ConvertFrom-Json
    $badc = @($r.checks | Where-Object { -not $_.pass })
    Expect "physics scenario $($r.scenario): $($r.checks.Count) checks" ($r.status -eq 'pass') (($badc | ForEach-Object { $_.name + ' :: ' + $_.detail }) -join ' | ')
}
Expect 'physics scenarios: player exit 0' ($p.ExitCode -eq 0) "exit $($p.ExitCode)"

Say "RESULT: $(if ($script:fail -eq 0) { 'ALL PASSED' } else { "$($script:fail) FAILED" })"
$lines | Set-Content (Join-Path $OutDir 'summary.txt') -Encoding utf8
exit $(if ($script:fail -eq 0) { 0 } else { 1 })
