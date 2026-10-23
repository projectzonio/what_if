# Runs the exported player's spawn smoke test and samples its network connections.
# Usage: run-smoke.ps1 [-Exe <NightRacer.exe>] [-Report <json>] [-DataDir <dir>] [-Seconds 5] [-Plugin <id>]
#   -Plugin passes `--plugin <id>` (RG-028 gate: smoke of each packaged plugin; default = SmokeTest's fixture testrig). The report carries the in-engine plugin Step cost (pluginStep*Us).
# The player writes the smoke report; this script adds process_exit_code and network evidence (Get-NetTCPConnection / Get-NetUDPEndpoint
# for the player's PID every 250 ms; any non-loopback remote endpoint = failure) into <Report>.network.json and merges the verdict.
param([string]$Exe = '', [string]$Report = '', [string]$DataDir = '', [double]$Seconds = 5, [int]$TimeoutS = 120, [string]$Plugin = '')
. "$PSScriptRoot/env.ps1"
if (-not $Exe) { $Exe = Join-Path $script:Art 'build/NightRacer.exe' }
if (-not $Report) { $Report = Join-Path $script:Art 'smoke/smoke-report.json' }
New-Item -ItemType Directory -Force (Split-Path $Report) | Out-Null
Remove-Item $Report -ErrorAction SilentlyContinue
$args_ = @('--smoke', $Report, '--smoke-seconds', "$Seconds", '-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0', '-logFile', "$Report.player.log")
if ($DataDir) { $args_ += @('--smoke-data', $DataDir) }
if ($Plugin) { $args_ += @('--plugin', $Plugin) }
$p = Start-Process $Exe -ArgumentList $args_ -PassThru
$tcp = @{}; $udp = @{}; $samples = 0
$sw = [Diagnostics.Stopwatch]::StartNew()
while (-not $p.HasExited -and $sw.Elapsed.TotalSeconds -lt $TimeoutS) {
    foreach ($c in Get-NetTCPConnection -OwningProcess $p.Id -ErrorAction SilentlyContinue) {
        $tcp["$($c.LocalAddress):$($c.LocalPort)->$($c.RemoteAddress):$($c.RemotePort) $($c.State)"] = @{ remote = "$($c.RemoteAddress)"; port = $c.RemotePort; state = "$($c.State)" }
    }
    foreach ($u in Get-NetUDPEndpoint -OwningProcess $p.Id -ErrorAction SilentlyContinue) { $udp["$($u.LocalAddress):$($u.LocalPort)"] = 1 }
    $samples++
    Start-Sleep -Milliseconds 250
}
if (-not $p.HasExited) { $p.Kill(); $timedOut = $true } else { $timedOut = $false }
$p.WaitForExit()
$loop = @('127.0.0.1', '::1', '0.0.0.0', '::')
$remote = @($tcp.GetEnumerator() | Where-Object { $_.Value.remote -notin $loop } | ForEach-Object { $_.Key })
$net = [ordered]@{
    pid = $p.Id; samples = $samples; interval_ms = 250
    tcp_connections_seen = @($tcp.Keys); udp_endpoints_seen = @($udp.Keys)
    non_loopback_remote_tcp = $remote; pass = ($remote.Count -eq 0)
    method = 'Get-NetTCPConnection / Get-NetUDPEndpoint -OwningProcess <pid> polled every 250 ms for the whole run'
}
$net | ConvertTo-Json -Depth 4 | Set-Content "$Report.network.json" -Encoding utf8
$exit = $p.ExitCode
"player exit=$exit timed_out=$timedOut samples=$samples non_loopback_remote_tcp=$($remote.Count) tcp_seen=$($tcp.Count) udp_seen=$($udp.Count)"
if (Test-Path $Report) {
    $r = Get-Content $Report -Raw | ConvertFrom-Json
    "report status=$($r.status) checks=$($r.checks.Count) failed=$(@($r.checks | Where-Object { -not $_.pass }).Count)"
    $r.checks | Where-Object { -not $_.pass } | ForEach-Object { "FAIL: $($_.name) :: $($_.detail)" }
} else { 'no report written' }
if ($timedOut -or $remote.Count -gt 0) { exit 1 }
exit $exit
