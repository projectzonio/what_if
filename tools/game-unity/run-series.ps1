# S1 series on the exported Unity player. -Protocol 1.3 (default, ADR-034): background check + cold diagnostic, 120 s preconditioning, two warm runs (30 s warmup + 120 s measure),
# a third warm run when the two P95 differ by more than 3 %. -Protocol 1.2: cold, 10 min preconditioning (consecutive 100 s player processes until 600 s elapsed, same method as RG-012), four warm runs.
# Every attempt is recorded in summary.csv (protocol_version column = NR_PROTOCOL, set here for the children).
# 1.3 preconditioning = one discarded 120 s run of the same load, summarised into <OutDir>/precondition/summary.csv so it never mixes with the series rows.
param([string]$OutDir = '', [ValidateSet('Low', 'Medium')][string]$Profile = 'Low', [switch]$Playground, [switch]$AcceptBackground, [ValidateSet('1.2', '1.3')][string]$Protocol = '1.3')   # -AcceptBackground: start despite background CPU > 5 % (recorded deviation); -Playground (RG-036): the series on NightRacer.exe --playground-bench
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $OutDir) { $OutDir = if ($Playground) { "$root/artifacts/rg036/results/S1" } else { "$root/artifacts/rg030/results/S1" } }
$pg = @(if ($Playground) { '-Playground' }) + @(if ($AcceptBackground) { '-AcceptBackground' })
New-Item -ItemType Directory -Force $OutDir | Out-Null
. "$PSScriptRoot/measure-lock.ps1"
$ownLock = Enter-MeasureLock 'game S1 series'   # builds/tests in any worktree refuse to start until released
try {
$env:NR_PROTOCOL = $Protocol
$rb = "$PSScriptRoot/run-benchmark.ps1"
$log = "$OutDir/series.log"
"series start $(Get-Date -Format s) protocol=$Protocol" | Set-Content $log
function Get-WarmP95([int]$i) {
    $r = Import-Csv "$OutDir/summary.csv" | Where-Object { $_.run_id -eq "warm_run$i" } | Select-Object -Last 1
    if ($r -and $r.valid -eq 'true' -and $r.p95_ms) { [double]$r.p95_ms } else { $null }
}
& powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','cold','-Run','1','-Profile',$Profile,'-OutDir',$OutDir,'-BackgroundCheck') + $pg); "cold exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
if ($LASTEXITCODE -eq 3) { "series postponed: background CPU > 5 % (see command.txt)" | Add-Content $log; exit 3 }
if ($Protocol -eq '1.2') {
    & powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','warm','-Run','1','-Profile',$Profile,'-OutDir',$OutDir,'-Precondition','-BackgroundCheck') + $pg); "warm1 (after preconditioning) exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
    if ($LASTEXITCODE -eq 3) { "series postponed: background CPU > 5 % (see command.txt)" | Add-Content $log; exit 3 }
    foreach ($i in 2, 3, 4) { & powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','warm','-Run',"$i",'-Profile',$Profile,'-OutDir',$OutDir) + $pg); "warm$i exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log }
} else {
    $pre = Join-Path $OutDir 'precondition'
    & powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','extended','-Run','1','-Profile',$Profile,'-OutDir',$pre,'-Warmup','0','-Duration','120') + $pg); "precondition 120 s exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
    foreach ($i in 1, 2) { & powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','warm','-Run',"$i",'-Profile',$Profile,'-OutDir',$OutDir) + $pg); "warm$i exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log }
    $p1 = Get-WarmP95 1; $p2 = Get-WarmP95 2
    if ($p1 -and $p2 -and ([math]::Abs($p1 - $p2) / [math]::Min($p1, $p2) * 100) -gt 3) {
        "warm P95 $p1 / $p2 ms differ > 3 %: third warm run (protocol 1.3)" | Add-Content $log
        & powershell @(@('-ExecutionPolicy','Bypass','-File',$rb,'-Series','warm','-Run','3','-Profile',$Profile,'-OutDir',$OutDir) + $pg); "warm3 exit=$LASTEXITCODE $(Get-Date -Format s)" | Add-Content $log
    } elseif (-not ($p1 -and $p2)) { "a warm run is missing or invalid: no third run decided (see summary.csv)" | Add-Content $log }
}
"series done $(Get-Date -Format s)" | Add-Content $log
} finally { if ($ownLock) { Exit-MeasureLock } }
