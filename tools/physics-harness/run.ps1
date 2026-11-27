# Runs the RG-024 headless physics harness for the TestRig (suspension fixture) and the Dummy (planar fixture) at 50 and 100 Hz,
# with the two-run determinism check. Output: <OutDir>/<plugin>/summary.json and one CSV per scenario and rate.
# Usage: run.ps1 [-OutDir <dir>] [-Plugin <dll>] [-Support suspension|planar] [-Extra <harness args>]
#   Without -Plugin both built-in test plugins run. With -Plugin only that DLL runs (its limits are looked up by plugin name or "default").
# Exit code: worst harness exit code (0 pass, 1 fail, 2 refused input).
param([string]$OutDir = '', [string]$Plugin = '', [string]$Support = 'suspension', [string[]]$Extra = @())
. "$PSScriptRoot/../benchmark-godot/env-d.ps1"
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (-not $OutDir) { $OutDir = Join-Path $root 'artifacts/physics-harness' }
foreach ($p in 'Sdk', 'Plugins.TestRig', 'Plugins.Dummy', 'Harness') {
    dotnet build (Join-Path $root "src/NightRacer.Physics.$p") -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { exit 1 }
}
$bin = Join-Path $root 'artifacts/bin'
$common = @('--vehicle', (Join-Path $root 'tools/physics-harness/fixtures/vehicles/reference-car.json'),
            '--limits', (Join-Path $root 'tools/physics-harness/fixtures/limits.json'), '--determinism')
$runs = if ($Plugin) { @(@{ Name = 'custom'; Dll = $Plugin; Support = $Support }) }
        else { @(@{ Name = 'testrig'; Dll = "$bin/NightRacer.Physics.Plugins.TestRig/release/NightRacer.Physics.Plugins.TestRig.dll"; Support = 'suspension' },
                 @{ Name = 'dummy'; Dll = "$bin/NightRacer.Physics.Plugins.Dummy/release/NightRacer.Physics.Plugins.Dummy.dll"; Support = 'planar' }) }
$worst = 0
foreach ($r in $runs) {
    "== $($r.Name) ($($r.Support)) =="
    dotnet (Join-Path $bin 'NightRacer.Physics.Harness/release/NightRacer.Physics.Harness.dll') --plugin $r.Dll --support $r.Support --out (Join-Path $OutDir $r.Name) @common @Extra
    "exit=$LASTEXITCODE"
    $worst = [Math]::Max($worst, $LASTEXITCODE)
}
exit $worst
