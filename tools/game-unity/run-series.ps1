# Protocol 1.2 S1 series on the exported Unity player: background check + cold diagnostic, 10 min preconditioning, four warm runs (30 s warmup + 120 s measure).
# Preconditioning = consecutive 100 s player processes until 600 s elapsed (same method as RG-012). Every attempt is recorded in summary.csv.
param([string]$OutDir = '', [ValidateSet('Low', 'Medium')][string]$Profile = 'Low', [switch]$Playground, [switch]$AcceptBackground)   # -AcceptBackground: start despite background CPU > 5 % (recorded deviation); -Playground (RG-036): the series on NightRacer.exe --playground-bench
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $OutDir) { $OutDir = if ($Playground) { "$root/artifacts/rg036/results/S1" } else { "$root/artifacts/rg030/results/S1" } }
$pg = @(if ($Playground) { '-Playground' }) + @(if ($AcceptBackground) { '-AcceptBackground' })
New-Item -ItemType Directory -Force $OutDir | Out-Null
. "$PSScriptRoot/measure-lock.ps1"
$ownLock = Enter-MeasureLock 'game S1 series'   # builds/tests in any worktree refuse to start until released
try {
$rb = "$PSScriptRoot/run-benchmark.ps1"
$log = "$OutDir/series.log"
"series start $(Get-Date -Format s)" | Set-Content $log
& powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','cold','-Run','1','-Profile',$Profile,'-OutDir',$OutDir,'-BackgroundCheck') + $pg); "cold exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
if ($LASTEXITCODE -eq 3) { "series postponed: background CPU > 5 % (see command.txt)" | Add-Content $log; exit 3 }
& powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','warm','-Run','1','-Profile',$Profile,'-OutDir',$OutDir,'-Precondition','-BackgroundCheck') + $pg); "warm1 (after preconditioning) exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
if ($LASTEXITCODE -eq 3) { "series postponed: background CPU > 5 % (see command.txt)" | Add-Content $log; exit 3 }
foreach ($i in 2, 3, 4) { & powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','warm','-Run',"$i",'-Profile',$Profile,'-OutDir',$OutDir) + $pg); "warm$i exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log }
"series done $(Get-Date -Format s)" | Add-Content $log
} finally { if ($ownLock) { Exit-MeasureLock } }
