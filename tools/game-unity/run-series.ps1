# Protocol 1.2 S1 series on the exported Unity player: background check + cold diagnostic, 10 min preconditioning, four warm runs (30 s warmup + 120 s measure).
# Preconditioning = consecutive 100 s player processes until 600 s elapsed (same method as RG-012). Every attempt is recorded in summary.csv.
param([string]$OutDir = '', [ValidateSet('Low', 'Medium')][string]$Profile = 'Low')
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $OutDir) { $OutDir = "$root/artifacts/rg030/results/S1" }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$rb = "$PSScriptRoot/run-benchmark.ps1"
$log = "$OutDir/series.log"
"series start $(Get-Date -Format s)" | Set-Content $log
& powershell -ExecutionPolicy Bypass -File $rb -Series cold -Run 1 -Profile $Profile -OutDir $OutDir -BackgroundCheck; "cold exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
& powershell -ExecutionPolicy Bypass -File $rb -Series warm -Run 1 -Profile $Profile -OutDir $OutDir -Precondition -BackgroundCheck; "warm1 (after preconditioning) exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
foreach ($i in 2, 3, 4) { & powershell -ExecutionPolicy Bypass -File $rb -Series warm -Run $i -Profile $Profile -OutDir $OutDir; "warm$i exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log }
"series done $(Get-Date -Format s)" | Add-Content $log
