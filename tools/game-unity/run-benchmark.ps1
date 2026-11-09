# One protocol-1.2 benchmark run of the EXPORTED Godot player. Records command/environment, samples GPU memory and clocks, then summarizes.
# Example: powershell -ExecutionPolicy Bypass -File run-benchmark.ps1 -Series warm -Run 1
# -Precondition runs the same load for 10 min first (thermal prep, not measured). Close browser/IDE/editors; AC power; RTSS overlay OFF.
param(
  [ValidateSet('cold','warm','extended')][string]$Series = 'warm',
  [int]$Run = 1,
  [ValidateSet('Low','Medium','High')][string]$Profile = 'Low',
  [string]$Resolution = '',
  [double]$Warmup = 30, [double]$Duration = 120,
  [string]$OutDir = '',
  [switch]$Precondition,
  [switch]$BackgroundCheck,
  [switch]$AcceptBackground,   # start despite background CPU > 5 % (recorded in command.txt and the environment file as a deviation)
  [switch]$Playground   # RG-036: run the playground (NightRacer.exe --playground-bench) instead of the RG-010 benchmark scene (NightRacerBench.exe)
)
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (-not $Resolution) { $Resolution = if ($Profile -in @('Medium','High')) { '1920x1080' } else { '1280x720' } }
if (-not $OutDir) { $OutDir = "$root/artifacts/rg030/results/$(Get-Date -Format yyyyMMdd)_unity_A_$Profile" }
New-Item -ItemType Directory -Force $OutDir | Out-Null
. "$PSScriptRoot/measure-lock.ps1"
$ownLock = Enter-MeasureLock 'game benchmark run'   # builds/tests in any worktree refuse to start until released
try {
$exe = if ($Playground) { "$root/artifacts/rg030/build/NightRacer.exe" } else { "$root/artifacts/rg030/bench-build/NightRacerBench.exe" }
function Clock { try { (Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation -Filter "Name='_Total'").ProcessorFrequency } catch { '' } }

# environment snapshot (once per call)
$env_ = [ordered]@{
  date_utc = (Get-Date).ToUniversalTime().ToString('s') + 'Z'
  power_plan = ((powercfg /getactivescheme) -join ' ')
  ac_power = ((Get-CimInstance Win32_Battery | Select-Object -First 1 -ExpandProperty BatteryStatus) -in 2, 3, 6, 7, 8, 9, 11)
  battery_status_raw = (Get-CimInstance Win32_Battery | Select-Object -First 1 -ExpandProperty BatteryStatus)
  cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name).Trim()
  gpu = (Get-CimInstance Win32_VideoController | Where-Object Name -like '*Intel*' | Select-Object -First 1 -ExpandProperty Name)
  gpu_driver = (Get-CimInstance Win32_VideoController | Where-Object Name -like '*Intel*' | Select-Object -First 1 -ExpandProperty DriverVersion)
  os = (Get-CimInstance Win32_OperatingSystem).Caption + ' ' + (Get-CimInstance Win32_OperatingSystem).Version
  ram_gib = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 1)
  running_rtss = [bool](Get-Process -Name RTSS, MSIAfterburner -ErrorAction SilentlyContinue)
}
if ($BackgroundCheck) {
  $v = 1..30 | ForEach-Object { (Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime; Start-Sleep -Seconds 1 }
  $env_.background_cpu_pct_avg = [math]::Round(($v | Measure-Object -Average).Average, 2)
  $env_.background_cpu_pct_max = [math]::Round(($v | Measure-Object -Maximum).Maximum, 2)
  $a1 = Get-Process | Select-Object Id, Name, CPU; Start-Sleep -Seconds 15; $a2 = Get-Process | Select-Object Id, Name, CPU
  $env_.background_procs_over_2pct = @($a2 | ForEach-Object { $x = $_; $o = $a1 | Where-Object Id -eq $x.Id; if ($o -and $x.CPU -ne $null) { [pscustomobject]@{ n = $x.Name; pct = [math]::Round(100 * ($x.CPU - $o.CPU) / (15 * [Environment]::ProcessorCount), 2) } } } | Where-Object pct -gt 2)
  $env_.background_method = 'CIM PerfOS_Processor 1 Hz x30 + Get-Process CPU delta 15 s'
}
$bgHigh = $BackgroundCheck -and $env_.background_cpu_pct_avg -gt 5
if ($bgHigh -and $AcceptBackground) { $env_.background_deviation = "accepted: background CPU $($env_.background_cpu_pct_avg) % > 5 % (-AcceptBackground)" }
$env_ | ConvertTo-Json | Set-Content "$OutDir/environment_$(Get-Date -Format HHmmss).json" -Encoding utf8
# protocol 1.2 section 2: background CPU above 5 % postpones the start of the series; the reason is recorded
if ($bgHigh -and -not $AcceptBackground) {
  "${Series}_run$Run postponed $(Get-Date -Format s): background CPU $($env_.background_cpu_pct_avg) % > 5 % (close the listed processes or pass -AcceptBackground)" | Add-Content "$OutDir/command.txt"
  Write-Host "POSTPONED: background CPU $($env_.background_cpu_pct_avg) % > 5 %; processes > 2 %: $(($env_.background_procs_over_2pct | ForEach-Object { "$($_.n) $($_.pct) %" }) -join ', ')"
  exit 3
}

function Invoke-Player($frames, $warm, $dur) {
  $args_ = @('-logFile', "$OutDir/player_$([IO.Path]::GetFileNameWithoutExtension($frames)).log", '--benchmark', '--scene-id', 'nr-bench-playground-v1', '--quality', $Profile, '--resolution', $Resolution,
    '--duration', "$dur", '--warmup', "$warm", '--out', $frames, '--seed', '0')
  if ($Playground) {
    $args_ = @('-logFile', "$OutDir/player_$([IO.Path]::GetFileNameWithoutExtension($frames)).log", '--playground-bench', '--quality', $Profile, '--resolution', $Resolution,
      '--duration', "$dur", '--warmup', "$warm", '--out', $frames, '--seed', '0')
  }
  $cmd = "`"$exe`" $($args_ -join ' ')"
  $p = Start-Process $exe -ArgumentList $args_ -PassThru
  $gpuDed = @(); $gpuSh = @(); $gpu3d = @(); $cpu = @(); $clk = @()
  while (-not $p.HasExited) {
    Start-Sleep -Seconds 2
    try {
      $id = "pid_$($p.Id)_*"
      $ded = (Get-Counter "\GPU Process Memory($id)\Dedicated Usage" -ErrorAction Stop).CounterSamples | Measure-Object CookedValue -Sum
      $sh = (Get-Counter "\GPU Process Memory($id)\Shared Usage" -ErrorAction Stop).CounterSamples | Measure-Object CookedValue -Sum
      $gpuDed += $ded.Sum / 1MB; $gpuSh += $sh.Sum / 1MB
      $g3 = (Get-Counter "\GPU Engine($id*engtype_3D)\Utilization Percentage" -ErrorAction Stop).CounterSamples | Measure-Object CookedValue -Sum
      $gpu3d += $g3.Sum
    } catch { }
    try { $c = (Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "IDProcess=$($p.Id)").PercentProcessorTime; if ($null -ne $c) { $cpu += $c / [Environment]::ProcessorCount } } catch { }
    $f = Clock; if ($f) { $clk += $f }
  }
  $p.WaitForExit()
  [pscustomobject]@{ cmd = $cmd; exit = $p.ExitCode; clk0 = ($clk | Select-Object -First 1); clk1 = ($clk | Select-Object -Last 1); clk_min = ($clk | Measure-Object -Minimum).Minimum; clk_avg = ($clk | Measure-Object -Average).Average
    gpu_ded_peak = ($gpuDed | Measure-Object -Maximum).Maximum; gpu_sh_peak = ($gpuSh | Measure-Object -Maximum).Maximum
    gpu_total_peak = (($gpuDed | ForEach-Object { $_ }) | ForEach-Object -Begin { $i = 0 } -Process { $_ + $gpuSh[$i++] } | Measure-Object -Maximum).Maximum
    avg_gpu = ($gpu3d | Measure-Object -Average).Average; avg_cpu = ($cpu | Measure-Object -Average).Average; samples = $gpuDed.Count }
}

if ($Precondition) {
  $t0 = Get-Date
  while (((Get-Date) - $t0).TotalSeconds -lt 600) { Invoke-Player "$OutDir/precondition_discard.csv" 0 100 | Out-Null }
  "preconditioning done $(Get-Date -Format s)" | Add-Content "$OutDir/command.txt"
}

$runId = "${Series}_run$Run"
$frames = "$OutDir/${runId}_frames.csv"
$r = Invoke-Player $frames $Warmup $Duration
"$runId  exit=$($r.exit)  $($r.cmd)" | Add-Content "$OutDir/command.txt"
$r | ConvertTo-Json | Set-Content "$frames.os.json" -Encoding utf8
python -X utf8 "$PSScriptRoot/summarize.py" --frames $frames --os "$frames.os.json" --env (Get-ChildItem "$OutDir/environment_*.json" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName `
  --series $Series --run_id $runId --exe $exe --root $root --out "$OutDir/summary.csv" --resolution $Resolution --fullscreen ExclusiveFullScreen
exit $r.exit
} finally { if ($ownLock) { Exit-MeasureLock } }
