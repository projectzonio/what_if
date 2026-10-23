# RG-028 headless gate evidence on the notebook: harness (strict, determinism) for arcade-u2 and sim-lite at 50 and 100 Hz, their comparison on the
# same scenarios, and the plugin Step cost (CoreCLR) for arcade-u2, sim-lite and the third DLL dummy-3. Holds the measurement lock + notebook slot.
# Usage: gate-headless.ps1 [-OutDir benchmarks/physics-harness/results/gate] [-Rounds 20]
# Output: <OutDir>/{arcade-u2,sim-lite}/ (harness summary + CSV), comparison-{50,100}hz.md, step-cost-{50,100}hz.md, gate-headless.txt (exit codes). Exit 0 = every harness run passed.
param([string]$OutDir = '', [int]$Rounds = 20)
. "$PSScriptRoot/../benchmark-godot/env-d.ps1"
. "$PSScriptRoot/../game-unity/measure-lock.ps1"
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (-not $OutDir) { $OutDir = Join-Path $root 'benchmarks/physics-harness/results/gate' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$own = Enter-MeasureLock 'RG-028 headless gate'
$log = New-Object System.Collections.Generic.List[string]
function Say([string]$s) { $log.Add($s); Write-Host $s }
try {
    foreach ($p in 'Sdk', 'Harness', 'StepTiming', 'Plugins.ArcadeU2', 'Plugins.SimLite', 'Plugins.Dummy3') {
        dotnet build (Join-Path $root "src/NightRacer.Physics.$p") -c Release --nologo -v q
        if ($LASTEXITCODE -ne 0) { Say "build failed: $p"; exit 1 }
    }
    $bin = Join-Path $root 'artifacts/bin'
    $dll = @{
        'arcade-u2' = "$bin/NightRacer.Physics.Plugins.ArcadeU2/release/NightRacer.Physics.Plugins.ArcadeU2.dll"
        'sim-lite'  = "$bin/NightRacer.Physics.Plugins.SimLite/release/NightRacer.Physics.Plugins.SimLite.dll"
        'dummy-3'   = "$bin/NightRacer.Physics.Plugins.Dummy3/release/NightRacer.Physics.Plugins.Dummy3.dll"
    }
    $harness = "$bin/NightRacer.Physics.Harness/release/NightRacer.Physics.Harness.dll"
    $vehicle = Join-Path $root 'benchmarks/physics-harness/vehicles/reference-car.json'
    $limits = Join-Path $root 'benchmarks/physics-harness/limits.json'
    $worst = 0
    foreach ($id in 'arcade-u2', 'sim-lite') {
        dotnet $harness --plugin $dll[$id] --vehicle $vehicle --limits $limits --out (Join-Path $OutDir $id) --hz 50,100 --determinism --strict
        $e = $LASTEXITCODE
        Say "harness $id (50+100 Hz, --determinism --strict): exit $e"
        $worst = [Math]::Max($worst, $e)
    }
    foreach ($hz in 50, 100) {
        python -X utf8 (Join-Path $PSScriptRoot 'compare.py') (Join-Path $OutDir 'arcade-u2') (Join-Path $OutDir 'sim-lite') --hz $hz --out (Join-Path $OutDir "comparison-${hz}hz.md")
        Say "compare.py arcade-u2 vs sim-lite @${hz} Hz: exit $LASTEXITCODE"
        $worst = [Math]::Max($worst, $LASTEXITCODE)
        $timing = "$bin/NightRacer.Physics.StepTiming/release/NightRacer.Physics.StepTiming.dll"
        dotnet $timing --plugin $dll['arcade-u2'] --plugin $dll['sim-lite'] --plugin $dll['dummy-3'] --vehicle $vehicle --hz $hz --rounds $Rounds --out (Join-Path $OutDir "step-cost-${hz}hz.md") | Out-Null
        Say "StepTiming @${hz} Hz ($Rounds rounds): exit $LASTEXITCODE"
        $worst = [Math]::Max($worst, $LASTEXITCODE)
    }
    Say "worst exit: $worst"
    $log | Set-Content (Join-Path $OutDir 'gate-headless.txt') -Encoding utf8
    exit $worst
}
finally { if ($own) { Exit-MeasureLock } }
