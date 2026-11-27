# One run of the exported What If planet player (RG-237, ADR-042 K8): the stream part of the KN5 test player wrapper, without fixture, worldgen and summarize.py.
#   - network sampling: Get-NetTCPConnection / Get-NetUDPEndpoint for the player's PID every 250 ms; any non-loopback remote = failure
#   - OS-side peak private bytes (Process.PeakPagedMemorySize64 = peak commit) and GPU memory (\GPU Process Memory(pid_*), dedicated + shared, 2 s samples)
# Usage: run-player.ps1 -Series <label> -ReportDir <dir> -PlayerExtra '--stream-run fly ...' [-Exe <player>] [-Windowed] [-Resolution 1280x720] [-TimeoutS 300] [-Warmup 30] [-Duration 120]
#   -Exe: default artifacts/whatif/build/WhatIf.exe. Any player that takes the same arguments works (A/B against an older build).
#   Measured runs (every --stream-run except manual | none | agent) get environment_*.json, --duration/--warmup/--out/--resolution and CPU clock samples.
# The player writes kn5-stream-<series>.json into ReportDir (file name kept from the previous host, open WI item); this script adds run-stream-<series>.os.json.
# Exit code: the player's, or 1 on a timeout / network contact, 2 on a bad call.
param(
    [string]$Series = 'run1', [string]$ReportDir = '', [string]$Exe = '', [switch]$Windowed, [int]$TimeoutS = 300,
    [double]$Warmup = 30, [double]$Duration = 120, [string]$Resolution = '1280x720',
    [string]$PlayerExtra = ''   # player arguments as ONE string
)
. "$PSScriptRoot/../game-unity/env.ps1"   # TEMP on D:, notebook slot
if (-not $Exe) { $Exe = Join-Path $script:Root 'artifacts/whatif/build/WhatIf.exe' }
if (-not $ReportDir) { $ReportDir = Join-Path $script:Root 'artifacts/whatif/runs' }
if (-not (Test-Path -LiteralPath $Exe)) { "player not built: $Exe (tools/whatif-viewer/build-player.ps1)"; exit 2 }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
New-Item -ItemType Directory -Force $ReportDir | Out-Null
$ReportDir = (Resolve-Path -LiteralPath $ReportDir).Path
$isBench = $PlayerExtra -notmatch '--stream-run\s+(manual|none|agent)(\s|$)'

function Get-Clock { try { (Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation -Filter "Name='_Total'").ProcessorFrequency } catch { '' } }
$id = "stream-$Series"
if ($isBench) {
    $e = [ordered]@{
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
    $e | ConvertTo-Json | Set-Content (Join-Path $ReportDir "environment_$(Get-Date -Format HHmmss).json") -Encoding utf8
}

# the same fixed arguments the planet got from the previous wrapper (minus the KN5 root, optimizer and surface table)
$playerArgs = @('--kn5-hold', '0', '--kn5-test', '--kn5-report', $ReportDir, '--kn5-mode', 'stream', '--kn5-series', $Series, '-logFile', (Join-Path $ReportDir "player-$id.log"))
$playerArgs += @($PlayerExtra -split '\s+' | Where-Object { $_ })
if ($Windowed) { $wh = $Resolution -split 'x'; $playerArgs += @('-screen-width', $wh[0], '-screen-height', $wh[1], '-screen-fullscreen', '0') }   # -Resolution (default 1280x720) also sizes the window
if ($isBench) { $playerArgs += @('--duration', "$Duration", '--warmup', "$Warmup", '--out', (Join-Path $ReportDir "$($Series)_frames.csv"), '--resolution', $Resolution) }
$clk0 = if ($isBench) { Get-Clock } else { '' }
$clkSamples = @()
$t0 = Get-Date
$p = Start-Process $Exe -ArgumentList $playerArgs -PassThru
$tcp = @{}; $udp = @{}; $samples = 0; $peakCommitMiB = 0.0; $gpu = @(); $nextGpu = 0
$sw = [Diagnostics.Stopwatch]::StartNew()
while (-not $p.HasExited -and $sw.Elapsed.TotalSeconds -lt $TimeoutS) {
    foreach ($c in Get-NetTCPConnection -OwningProcess $p.Id -ErrorAction SilentlyContinue) {
        $tcp["$($c.LocalAddress):$($c.LocalPort)->$($c.RemoteAddress):$($c.RemotePort) $($c.State)"] = @{ remote = "$($c.RemoteAddress)"; port = $c.RemotePort; state = "$($c.State)" }
    }
    foreach ($u in Get-NetUDPEndpoint -OwningProcess $p.Id -ErrorAction SilentlyContinue) { $udp["$($u.LocalAddress):$($u.LocalPort)"] = 1 }
    if ($isBench -and ($samples % 2) -eq 0) { $c_ = Get-Clock; if ($c_) { $clkSamples += $c_ } }
    try { $p.Refresh(); $peakCommitMiB = [math]::Max($peakCommitMiB, $p.PeakPagedMemorySize64 / 1MB) } catch { }
    if ($sw.Elapsed.TotalSeconds -ge $nextGpu) {
        $nextGpu = $sw.Elapsed.TotalSeconds + 2
        try {
            $ded = (Get-Counter "\GPU Process Memory(pid_$($p.Id)_*)\Dedicated Usage" -ErrorAction Stop).CounterSamples | Measure-Object CookedValue -Sum
            $sh = (Get-Counter "\GPU Process Memory(pid_$($p.Id)_*)\Shared Usage" -ErrorAction Stop).CounterSamples | Measure-Object CookedValue -Sum
            $gpu += [pscustomobject]@{ dedicated = $ded.Sum / 1MB; shared = $sh.Sum / 1MB }
        } catch { }
    }
    $samples++
    Start-Sleep -Milliseconds 250
}
if (-not $p.HasExited) { $p.Kill(); $timedOut = $true } else { $timedOut = $false }
$p.WaitForExit()
$exit = $p.ExitCode
$wall = ((Get-Date) - $t0).TotalSeconds

$loop = @('127.0.0.1', '::1', '0.0.0.0', '::')
$remote = @($tcp.GetEnumerator() | Where-Object { $_.Value.remote -notin $loop } | ForEach-Object { $_.Key })
$gpuPeak = $null
if ($gpu.Count -gt 0) { $gpuPeak = ($gpu | ForEach-Object { $_.dedicated + $_.shared } | Measure-Object -Maximum).Maximum }
$os = [ordered]@{
    mode = 'stream'; series = $Series; player_exit_code = $exit; timed_out = $timedOut; wall_seconds = [math]::Round($wall, 2); pid = $p.Id
    start_utc = $t0.ToUniversalTime().ToString('s') + 'Z'
    network = [ordered]@{ samples = $samples; interval_ms = 250; tcp_connections_seen = @($tcp.Keys); udp_endpoints_seen = @($udp.Keys); non_loopback_remote_tcp = $remote; pass = ($remote.Count -eq 0)
        method = 'Get-NetTCPConnection / Get-NetUDPEndpoint -OwningProcess <pid> polled every 250 ms for the whole run' }
    os_peak_commit_mib = [math]::Round($peakCommitMiB, 1)
    gpu_memory = [ordered]@{ samples = $gpu.Count; peak_dedicated_plus_shared_mib = $(if ($null -ne $gpuPeak) { [math]::Round($gpuPeak, 1) } else { $null })
        peak_dedicated_mib = $(if ($gpu.Count) { [math]::Round(($gpu | Measure-Object dedicated -Maximum).Maximum, 1) } else { $null }); peak_shared_mib = $(if ($gpu.Count) { [math]::Round(($gpu | Measure-Object shared -Maximum).Maximum, 1) } else { $null })
        method = '\GPU Process Memory(pid_<pid>_*) Dedicated Usage + Shared Usage, 2 s samples' }
}
$os.avg_gpu_note = 'not sampled in this script (context only)'
$os.cpu_clock_start_mhz = $clk0; $os.cpu_clock_end_mhz = ($clkSamples | Select-Object -Last 1); $os.clk_min = ($clkSamples | Measure-Object -Minimum).Minimum; $os.clk_avg = ($clkSamples | Measure-Object -Average).Average
$os.exit = $exit; $os.gpu_total_peak = $gpuPeak; $os.samples = $gpu.Count
$os | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $ReportDir "run-$id.os.json") -Encoding utf8
"player exit=$exit timed_out=$timedOut wall=$([math]::Round($wall,1)) s  non_loopback_tcp=$($remote.Count)  os_peak_commit=$([math]::Round($peakCommitMiB,0)) MiB  gpu_peak=$(if ($null -ne $gpuPeak) { [math]::Round($gpuPeak,0) } else { 'n/a' }) MiB"
$rp = Join-Path $ReportDir "kn5-$id.json"
if (Test-Path -LiteralPath $rp) {
    $r = Get-Content -LiteralPath $rp -Raw | ConvertFrom-Json
    "report status=$($r.status) checks=$($r.checks.Count) failed=$(@($r.checks | Where-Object { -not $_.pass }).Count)"
    $r.checks | Where-Object { -not $_.pass } | ForEach-Object { "FAIL: $($_.name) :: $($_.detail)" }
} else { 'no report written' }
if ($timedOut -or $remote.Count -gt 0) { exit 1 }
exit $exit
