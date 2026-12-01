# Zonio preflight & readiness diagnosis (WI-067).
# Reads ONLY MQTT_BROKER_URL from zonio_app .env (never modifies .env, never logs secrets).
# Phases:
#   -Phase env  : compare .env MQTT_BROKER_URL host against local IPv4s (also in -DryRun).
#   -Phase post : after stack start, classify TCP (per-address IPv4 vs ::1), TLS, HTTP 401/403, or ready.
#   -Phase all  : env + post (unless -DryRun, which runs env only).
# Exit codes: 0 = PASS, 3 = INVALID RUN (matches lab-oracle.ps1).
param(
    [ValidateSet('env', 'post', 'all')]
    [string]$Phase = 'all',
    [string]$EnvPath = 'D:\workspace\zonio_app\vanilla_v1.11\.env',
    [string]$AppUrl = 'https://127.0.0.1:3000',
    [string]$ReadyUrl = '',
    [string]$AuthProbePath = '/api/user-info',
    [int]$VizPort = 4175,
    [switch]$SkipVizProbe,
    [string]$AuthToken = '',
    [string]$RunDir = '',
    [switch]$DryRun,
    [switch]$WriteJson,
    [int]$TimeoutMs = 2000,
    [string[]]$LocalIpv4Override = @()
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Net.Http

$SYNC_IP_SCRIPT = 'D:/workspace/zonio_app/tools/maintenance/sync-bench-ip.js'
$APP_READY_PATH = '/api/app-mode'   # vanilla_v1.11/src/server/blocks/09c-api-mounts.js:258 (public, no auth)

function Get-LocalIpv4Addresses {
    if ($LocalIpv4Override.Count -gt 0) {
        return @($LocalIpv4Override | ForEach-Object { [ordered]@{ interface = 'override'; address = $_; virtual = $false } })
    }
    $list = @()
    foreach ($nic in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($nic.OperationalStatus -ne [System.Net.NetworkInformation.OperationalStatus]::Up) { continue }
        if ($nic.NetworkInterfaceType -eq [System.Net.NetworkInformation.NetworkInterfaceType]::Loopback) { continue }
        $isVirtual = ($nic.Name -match 'vEthernet|WSL|Hyper-V|Loopback|Virtual|Docker') -or ($nic.Description -match 'Hyper-V|Virtual|WSL')
        foreach ($ua in $nic.GetIPProperties().UnicastAddresses) {
            if ($ua.Address.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) { continue }
            $ip = $ua.Address.IPAddressToString
            if ($ip.StartsWith('169.254.')) { continue }
            $list += [ordered]@{ interface = $nic.Name; address = $ip; virtual = $isVirtual }
        }
    }
    return @($list)
}

function Read-MqttBrokerHost([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        return [ordered]@{ exists = $false; host = ''; rawRedacted = '<missing>' }
    }
    $rawVal = $null
    foreach ($line in (Get-Content -LiteralPath $Path -Encoding utf8)) {
        if ($line -match '^\s*MQTT_BROKER_URL\s*=\s*(.*)$') {
            $rawVal = $Matches[1].Trim().Trim('"', "'")
            break
        }
    }
    if ($null -eq $rawVal -or $rawVal -eq '') {
        return [ordered]@{ exists = $true; host = ''; rawRedacted = '<not-set>' }
    }
    $hostOnly = $rawVal
    if ($rawVal -match '^[a-zA-Z][a-zA-Z0-9+.-]*://') {
        try { $hostOnly = ([uri]$rawVal).Host } catch { $hostOnly = $rawVal }
    } elseif ($rawVal -match '^([^:]+):\d+$') {
        $hostOnly = $Matches[1]
    }
    return [ordered]@{ exists = $true; host = $hostOnly; rawRedacted = $hostOnly }
}

function Test-TcpAddress([System.Net.IPAddress]$Addr, [int]$Port, [int]$Ms) {
    $family = if ($Addr.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetworkV6) { 'IPv6' } else { 'IPv4' }
    $sock = $null
    try {
        $sock = New-Object System.Net.Sockets.Socket($Addr.AddressFamily, [System.Net.Sockets.SocketType]::Stream, [System.Net.Sockets.ProtocolType]::Tcp)
        $iar = $sock.BeginConnect($Addr, $Port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne($Ms, $false)) {
            return [ordered]@{ address = $Addr.ToString(); family = $family; tcp = $false; status = 'timeout'; error = "timeout (${Ms}ms)" }
        }
        $sock.EndConnect($iar)
        return [ordered]@{ address = $Addr.ToString(); family = $family; tcp = $true; status = 'ok'; error = '' }
    } catch [System.Net.Sockets.SocketException] {
        $code = $_.Exception.SocketErrorCode.ToString()
        $st = if ($code -eq 'ConnectionRefused') { 'refused' } elseif ($code -eq 'TimedOut') { 'timeout' } else { $code }
        return [ordered]@{ address = $Addr.ToString(); family = $family; tcp = $false; status = $st; error = $code }
    } catch {
        return [ordered]@{ address = $Addr.ToString(); family = $family; tcp = $false; status = 'error'; error = $_.Exception.Message }
    } finally {
        if ($null -ne $sock) { $sock.Dispose() }
    }
}

function Test-TlsHandshake([System.Net.IPAddress]$Addr, [int]$Port, [string]$TargetHost, [bool]$IsLoopback, [int]$Ms) {
    $tcp = $null
    $ssl = $null
    $policyErr = 'None'
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient($Addr.AddressFamily)
        $iar = $tcp.BeginConnect($Addr, $Port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne($Ms, $false)) {
            return [ordered]@{ ok = $false; selfSigned = $false; error = "tls tcp timeout (${Ms}ms)" }
        }
        $tcp.EndConnect($iar)
        $stream = $tcp.GetStream()
        $stream.ReadTimeout = $Ms
        $stream.WriteTimeout = $Ms
        $cb = [System.Net.Security.RemoteCertificateValidationCallback]{
            param($sender, $cert, $chain, $sslPolicyErrors)
            $script:lastPolicyErr = $sslPolicyErrors.ToString()
            if ($IsLoopback) { return $true }
            return ($sslPolicyErrors -eq [System.Net.Security.SslPolicyErrors]::None)
        }
        $script:lastPolicyErr = 'None'
        $ssl = New-Object System.Net.Security.SslStream($stream, $false, $cb)
        $ssl.AuthenticateAsClient($TargetHost)
        $policyErr = $script:lastPolicyErr
        return [ordered]@{ ok = $true; selfSigned = ($policyErr -ne 'None'); policyErrors = $policyErr; error = '' }
    } catch {
        $msg = if ($null -ne $_.Exception.InnerException) { $_.Exception.InnerException.Message } else { $_.Exception.Message }
        return [ordered]@{ ok = $false; selfSigned = $false; policyErrors = $policyErr; error = $msg }
    } finally {
        if ($null -ne $ssl) { $ssl.Dispose() }
        if ($null -ne $tcp) { $tcp.Dispose() }
    }
}

function Invoke-EndpointProbe([string]$Url, [int]$Ms, [string]$BearerToken = '') {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $uri = [uri]$Url
    $port = if ($uri.IsDefaultPort) { if ($uri.Scheme -eq 'https') { 443 } else { 80 } } else { $uri.Port }
    $addrs = @()
    $parsedIp = $null
    if ([System.Net.IPAddress]::TryParse($uri.DnsSafeHost, [ref]$parsedIp)) {
        $addrs = @($parsedIp)
    } else {
        try {
            $addrs = @([System.Net.Dns]::GetHostAddresses($uri.DnsSafeHost))
        } catch {
            return [ordered]@{
                url = $Url; state = 'dns_error'; ready = $false; httpStatus = 0; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
                addresses = @(); tls = $null; error = "DNS failed for $($uri.DnsSafeHost): $($_.Exception.Message)"
            }
        }
    }

    $isLoopback = ($addrs.Count -gt 0) -and (@($addrs | Where-Object { -not [System.Net.IPAddress]::IsLoopback($_) }).Count -eq 0)
    $addrProbes = @()
    $firstOkIp = $null
    foreach ($a in $addrs) {
        $p = Test-TcpAddress $a $port $Ms
        $addrProbes += $p
        if ($p.tcp -and $null -eq $firstOkIp) { $firstOkIp = $a }
    }

    if ($null -eq $firstOkIp) {
        $hasRefused = @($addrProbes | Where-Object { $_.status -eq 'refused' }).Count -gt 0
        $state = if ($hasRefused) { 'tcp_refused' } else { 'tcp_timeout' }
        $summary = ($addrProbes | ForEach-Object { "$($_.address)($($_.family)):$($_.status)" }) -join ', '
        return [ordered]@{
            url = $Url; state = $state; ready = $false; httpStatus = 0; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            addresses = $addrProbes; tls = $null; error = "TCP connect failed [$summary]"
        }
    }

    $tlsInfo = $null
    if ($uri.Scheme -eq 'https') {
        $tlsInfo = Test-TlsHandshake $firstOkIp $port $uri.DnsSafeHost $isLoopback $Ms
        if (-not $tlsInfo.ok) {
            return [ordered]@{
                url = $Url; state = 'tls_error'; ready = $false; httpStatus = 0; elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
                addresses = $addrProbes; tls = $tlsInfo; error = "TLS handshake failed: $($tlsInfo.error)"
            }
        }
    }

    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.AllowAutoRedirect = $false
    if ($isLoopback -and $uri.Scheme -eq 'https') {
        $handler.ServerCertificateCustomValidationCallback = [System.Func[System.Net.Http.HttpRequestMessage, System.Security.Cryptography.X509Certificates.X509Certificate2, System.Security.Cryptography.X509Certificates.X509Chain, System.Net.Security.SslPolicyErrors, bool]]{
            param($req, $cert, $chain, $errs) return $true
        }
    }
    $http = New-Object System.Net.Http.HttpClient($handler)
    $http.Timeout = [TimeSpan]::FromMilliseconds($Ms)
    try {
        $reqUri = if ($uri.DnsSafeHost -ne $firstOkIp.ToString()) {
            $b = New-Object System.UriBuilder($uri)
            $b.Host = $firstOkIp.ToString()
            $b.Uri
        } else { $uri }
        $req = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Get, $reqUri)
        $req.Headers.Host = $uri.Authority
        if ($BearerToken) {
            $req.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $BearerToken)
        }
        $resp = $http.SendAsync($req).GetAwaiter().GetResult()
        $code = [int]$resp.StatusCode
        $state = if ($code -ge 200 -and $code -lt 300) { 'ready' }
            elseif ($code -eq 401 -or $code -eq 403) { 'http_auth' }
            else { 'http_error' }
        $err = if ($state -eq 'ready') { '' }
            elseif ($state -eq 'http_auth') { "HTTP $code (auth/token rejected or missing)" }
            else { "HTTP $code ($($resp.ReasonPhrase))" }
        return [ordered]@{
            url = $Url; state = $state; ready = ($state -eq 'ready'); httpStatus = $code
            elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            addresses = $addrProbes; tls = $tlsInfo; error = $err
        }
    } catch [System.Net.Http.HttpRequestException] {
        $msg = if ($null -ne $_.Exception.InnerException) { $_.Exception.InnerException.Message } else { $_.Exception.Message }
        $isTls = $msg -match 'SSL|TLS|certificate|Authentication|decrypt'
        return [ordered]@{
            url = $Url; state = $(if ($isTls) { 'tls_error' } else { 'http_error' }); ready = $false; httpStatus = 0
            elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            addresses = $addrProbes; tls = $tlsInfo; error = $msg
        }
    } catch {
        return [ordered]@{
            url = $Url; state = 'http_error'; ready = $false; httpStatus = 0
            elapsedMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            addresses = $addrProbes; tls = $tlsInfo; error = $_.Exception.Message
        }
    } finally {
        $http.Dispose()
        $handler.Dispose()
    }
}

$runEnv = ($Phase -eq 'env' -or $Phase -eq 'all')
$runPost = ($Phase -eq 'post' -or $Phase -eq 'all') -and (-not $DryRun)

$result = [ordered]@{
    schema = 'wi067-preflight-1'
    phase = $Phase
    dryRun = $DryRun.IsPresent
    verdict = 'PASS'
    diagnosis = 'ready'
    message = ''
    commands = @()
    env = $null
    probes = [ordered]@{}
    checkedUtc = (Get-Date).ToUniversalTime().ToString('o')
}

# 1. Pre-start .env IP check
if ($runEnv) {
    $localIps = @(Get-LocalIpv4Addresses)
    $localAddrs = @($localIps | ForEach-Object { $_.address })
    $preferred = ($localIps | Where-Object { -not $_.virtual } | Select-Object -First 1)
    if ($null -eq $preferred) { $preferred = ($localIps | Select-Object -First 1) }
    $recIp = if ($null -ne $preferred) { $preferred.address } else { '<local-ipv4>' }

    $envInfo = Read-MqttBrokerHost $EnvPath
    $envHost = $envInfo.host
    $isMatch = ($envHost -ne '') -and (($localAddrs -contains $envHost) -or ($envHost -eq '127.0.0.1'))

    $result.env = [ordered]@{
        envPath = $EnvPath
        exists = $envInfo.exists
        mqttBrokerHost = $envHost
        localIpv4s = @($localIps)
        recommendedIp = $recIp
        match = $isMatch
    }

    if (-not $envInfo.exists) {
        $result.verdict = 'INVALID RUN'
        $result.diagnosis = 'env_missing'
        $result.message = "INVALID RUN: Zonio .env not found at $EnvPath"
    } elseif (-not $isMatch) {
        $localDesc = if ($localIps.Count -gt 0) { ($localIps | ForEach-Object { "$($_.address) ($($_.interface))" }) -join ', ' } else { 'none' }
        $cmdDry = "node $SYNC_IP_SCRIPT --dry-run"
        $cmdFix = "node $SYNC_IP_SCRIPT --ip $recIp"
        $result.verdict = 'INVALID RUN'
        $result.diagnosis = 'env_ip_mismatch'
        $result.commands = @($cmdDry, $cmdFix)
        $result.message = "INVALID RUN: Zonio .env MQTT_BROKER_URL='$envHost' does not match any local IPv4 [$localDesc]. Run: $cmdDry  or  $cmdFix"
    } else {
        $result.diagnosis = 'env_ok'
        $result.message = "Zonio .env MQTT_BROKER_URL='$envHost' matches local IPv4."
    }
}

# 2. Post-start readiness & diagnosis
if ($runPost -and $result.verdict -eq 'PASS') {
    $token = if ($AuthToken) { $AuthToken } elseif ($env:ZONIO_UPSTREAM_TOKEN) { $env:ZONIO_UPSTREAM_TOKEN } else { '' }
    $targetReadyUrl = if ($ReadyUrl) { $ReadyUrl } else { ($AppUrl.TrimEnd('/') + $APP_READY_PATH) }
    $appProbe = Invoke-EndpointProbe -Url $targetReadyUrl -Ms $TimeoutMs -BearerToken $token
    $result.probes.appReady = $appProbe

    # Optional auth probe when no custom ReadyUrl override was passed (or when token is supplied)
    $authProbe = $null
    if (-not $ReadyUrl -and $appProbe.state -eq 'ready' -and $token) {
        $authUrl = $AppUrl.TrimEnd('/') + $AuthProbePath
        $authProbe = Invoke-EndpointProbe -Url $authUrl -Ms $TimeoutMs -BearerToken $token
        $result.probes.appAuth = $authProbe
    }

    if (-not $SkipVizProbe) {
        $vizUrl = "http://127.0.0.1:$VizPort/ai/v1/health"
        $vizProbe = Invoke-EndpointProbe -Url $vizUrl -Ms $TimeoutMs
        $result.probes.fwLab = $vizProbe
    }

    if ($appProbe.state -ne 'ready') {
        $result.verdict = 'INVALID RUN'
        $result.diagnosis = $appProbe.state
        $result.message = "INVALID RUN: Zonio app not ready ($($appProbe.state)): $($appProbe.error)"
    } elseif ($null -ne $authProbe -and $authProbe.state -ne 'ready') {
        $result.verdict = 'INVALID RUN'
        $result.diagnosis = $authProbe.state
        $result.message = "INVALID RUN: Zonio app auth failed ($($authProbe.state)): $($authProbe.error)"
    } elseif (-not $SkipVizProbe -and $result.probes.fwLab.state -ne 'ready') {
        $result.verdict = 'INVALID RUN'
        $result.diagnosis = "fwlab_$($result.probes.fwLab.state)"
        $result.message = "INVALID RUN: Zonio fw-lab not ready ($($result.probes.fwLab.state)): $($result.probes.fwLab.error)"
    } else {
        $result.verdict = 'PASS'
        $result.diagnosis = 'ready'
        $result.message = "Zonio stack ready ($targetReadyUrl -> HTTP $($appProbe.httpStatus))."
    }
}

if ($RunDir -and ((-not $DryRun) -or $WriteJson)) {
    if ($RunDir.StartsWith('C:', [StringComparison]::OrdinalIgnoreCase)) { throw "RunDir on C: is forbidden (PD-007): $RunDir" }
    New-Item -ItemType Directory -Force $RunDir | Out-Null
    $result | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 (Join-Path $RunDir 'preflight.json')
}

Write-Host "[zonio-preflight] $($result.verdict) ($($result.diagnosis)): $($result.message)"
foreach ($c in $result.commands) { Write-Host "[zonio-preflight]   $c" }
if ($result.verdict -ne 'PASS') { exit 3 }
exit 0
