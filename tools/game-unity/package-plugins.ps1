# RG-022 packaging step: builds first-party physics plugins (Release, netstandard2.1) and installs each next to an exported player as
#   <BuildOut>/Plugins/Physics/<id>/plugin.json + <assembly>.dll (+ handling.default.json)
# plugin.json is written by the plugin CLI (src/NightRacer.Physics.PluginTool) from the plugin's own Info, with the SHA-256 of the copied DLL; then the
# whole folder is checked by the same loader the game uses (CLI `validate`, CoreCLR). Nothing is copied into the Unity project: the game references no plugin.
# Usage: package-plugins.ps1 -BuildOut <player folder> [-Ids dummy,testrig,arcade-u2,sim-lite] [-Clean] [-Stamp <text>]
#   -Clean  empties Plugins/Physics first (the post-build proof starts from an empty folder)
#   -Stamp  AssemblyInformationalVersion for the built plugins (e.g. a time stamp: shows in the player log which build was loaded)
# Ids: dummy, testrig, dummy-3 (test fixtures; dummy-3 = RG-028 third DLL), arcade-u2, sim-lite, carbon-drift (RG-029), probe (RG-022 test plugin from tests/NightRacer.Physics.PluginHost.Fixtures).
# Exit code: 0 packaged and valid, 1 a build/pack/validation failed.
param([Parameter(Mandatory = $true)][string]$BuildOut, [string[]]$Ids = @('dummy', 'testrig', 'arcade-u2', 'sim-lite'), [switch]$Clean, [string]$Stamp = '')
. "$PSScriptRoot/env.ps1"
$table = @{
    'dummy'     = @{ Project = 'src/NightRacer.Physics.Plugins.Dummy'; Name = 'Dummy (test fixture)' }
    'testrig'   = @{ Project = 'src/NightRacer.Physics.Plugins.TestRig'; Name = 'TestRig (test fixture)' }
    'dummy-3'   = @{ Project = 'src/NightRacer.Physics.Plugins.Dummy3'; Name = 'Dummy 3 (RG-028 gate: third DLL)' }
    'arcade-u2' = @{ Project = 'src/NightRacer.Physics.Plugins.ArcadeU2'; Name = 'Arcade U2'; Config = 'src/NightRacer.Physics.Plugins.ArcadeU2/handling.default.json' }
    'sim-lite'  = @{ Project = 'src/NightRacer.Physics.Plugins.SimLite'; Name = 'Simulation Lite'; Config = 'src/NightRacer.Physics.Plugins.SimLite/handling.default.json' }
    'carbon-drift' = @{ Project = 'src/NightRacer.Physics.Plugins.CarbonDrift'; Name = 'Drift (Carbon-style)'; Config = 'src/NightRacer.Physics.Plugins.CarbonDrift/handling.default.json' }   # RG-029
    'probe'     = @{ Project = 'tests/NightRacer.Physics.PluginHost.Fixtures'; Name = 'Probe (RG-022 test plugin)' }
}
$Ids = @($Ids | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$pluginRoot = Join-Path $BuildOut 'Plugins/Physics'
if ($Clean -and (Test-Path $pluginRoot)) { Remove-Item $pluginRoot -Recurse -Force }
New-Item -ItemType Directory -Force $pluginRoot | Out-Null

$toolOut = Join-Path $script:Art 'plugin-tool'
& dotnet build (Join-Path $script:Root 'src/NightRacer.Physics.PluginTool/NightRacer.Physics.PluginTool.csproj') -c Release -o $toolOut --nologo -v q
if ($LASTEXITCODE -ne 0) { "dotnet build failed for the plugin CLI ($LASTEXITCODE)"; exit 1 }
$tool = Join-Path $toolOut 'NightRacer.Physics.PluginTool.dll'

foreach ($id in $Ids) {
    $e = $table[$id]
    if (-not $e) { "unknown plugin id '$id' (known: $($table.Keys -join ', '))"; exit 1 }
    $asm = Split-Path $e.Project -Leaf
    $out = Join-Path $script:Art "plugins/$asm"
    $extra = @(); if ($Stamp) { $extra += "-p:InformationalVersion=$Stamp" }
    & dotnet build (Join-Path $script:Root "$($e.Project)/$asm.csproj") -c Release -o $out --nologo -v q @extra
    if ($LASTEXITCODE -ne 0) { "dotnet build failed for $asm ($LASTEXITCODE)"; exit 1 }
    $a = @('pack', '--dll', (Join-Path $out "$asm.dll"), '--id', $id, '--name', $e.Name, '--out', $pluginRoot)
    if ($e.Config) { $a += @('--config', (Join-Path $script:Root $e.Config)) }
    & dotnet $tool @a
    if ($LASTEXITCODE -ne 0) { "pack failed for $id ($LASTEXITCODE)"; exit 1 }
    # full loader check of this folder only (the root may hold other, deliberately broken folders during the RG-022 player tests)
    & dotnet $tool validate (Join-Path $pluginRoot $id) | Select-Object -Last 1
    if ($LASTEXITCODE -ne 0) { "validate failed for $id ($LASTEXITCODE)"; exit 1 }
}
exit 0
