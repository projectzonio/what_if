# RG-232: runs a batch of the veg-lab audit matrix sequentially (each bench takes the notebook slot itself via run-kn5.ps1).
# Usage: run-matrix.ps1 -Batch trees|grass|repeat   (start it with tools/review/run-bg.ps1; one line per run in artifacts/veg-lab/runs/matrix-<batch>.log)
# Raw output of every run: artifacts/veg-lab/runs/m-<name>/veglab-*.csv|json, shots-*/ (git-ignored).
param([Parameter(Mandatory)][ValidateSet('trees', 'grass', 'repeat', 'shots')][string]$Batch)
$root = (Resolve-Path "$PSScriptRoot/../../..").Path
$runs = New-Object System.Collections.Generic.List[object]
function Add-Run($name, $lab, $preset, $extra) { $runs.Add([pscustomobject]@{ Name = $name; Lab = $lab; Preset = $preset; Extra = $extra }) }
switch ($Batch) {
    'trees' { foreach ($p in 'max', 'low') { foreach ($v in 'A', 'B', 'C') { Add-Run "tree-$v-$p" "tools/veg-lab/matrix/lab-tree-$v.json" $p '' } } }
    'grass' {
        foreach ($q in 'low', 'medium', 'high', 'ultra') { Add-Run "grass-base-$q" 'tools/veg-lab/matrix/lab-grass-base.json' 'max' "--grass-quality $q" }
        foreach ($v in 'A', 'G') { foreach ($d in 'd1', 'd2') { Add-Run "grass-$v-$d-medium" "tools/veg-lab/matrix/lab-grass-$v-$d.json" 'max' '--grass-quality medium' } }
        foreach ($v in 'A', 'G') { Add-Run "grass-$v-d2-ultra" "tools/veg-lab/matrix/lab-grass-$v-d2.json" 'max' '--grass-quality ultra' }
    }
    'shots' { foreach ($v in 'A', 'B', 'C') { Add-Run "shots-$v-max" "tools/veg-lab/matrix/lab-shots-$v.json" 'max' '' } }
    'repeat' { foreach ($v in 'A', 'B', 'C') { Add-Run "tree-$v-max-r2" "tools/veg-lab/matrix/lab-tree-$v.json" 'max' '' } }
}
$log = Join-Path $root "artifacts/veg-lab/runs/matrix-$Batch.log"; New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
$t0 = Get-Date; $bad = 0
foreach ($r in $runs) {
    $s = Get-Date
    $stamp = "m-$($r.Name)"
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $root 'tools/veg-lab/run-lab.ps1'), '-Mode', 'bench', '-Preset', $r.Preset, '-Lab', $r.Lab, '-Stamp', $stamp)
    if ($r.Extra) { $a += @('-Extra', $r.Extra) }
    & powershell @a *> (Join-Path $root "artifacts/veg-lab/runs/$stamp.out.txt")
    $ec = $LASTEXITCODE; if ($ec -ne 0) { $bad++ }
    ("{0} exit={1} {2:N0}s" -f $r.Name, $ec, ((Get-Date) - $s).TotalSeconds) | Add-Content -Path $log
}
("batch {0} done: {1} runs, {2} non-zero, {3:N0} s" -f $Batch, $runs.Count, $bad, ((Get-Date) - $t0).TotalSeconds) | Add-Content -Path $log
exit ([int]($bad -gt 0))
