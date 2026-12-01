# Tests for tools/whatif-workshop/zonio-preflight.ps1 and run-lab.ps1 -Upstream zonio preflight (WI-067).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/test-zonio-preflight.ps1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$preflight = Join-Path $PSScriptRoot 'zonio-preflight.ps1'
$runLab = Join-Path $PSScriptRoot 'run-lab.ps1'
$fixturesDir = Join-Path $PSScriptRoot 'fixtures\zonio-env'
$mismatchEnv = Join-Path $fixturesDir 'mismatch.env.example'
$loopbackEnv = Join-Path $fixturesDir 'loopback.env.example'

$tmpRoot = Join-Path $repoRoot 'artifacts\tmp\test-zonio-preflight'
New-Item -ItemType Directory -Force $tmpRoot | Out-Null

$zonioEnvReal = 'D:\workspace\zonio_app\vanilla_v1.11\.env'
$zonioEnvHashBefore = if (Test-Path -LiteralPath $zonioEnvReal) { (Get-FileHash -LiteralPath $zonioEnvReal -Algorithm SHA256).Hash } else { $null }

$script:passed = 0
$script:failed = 0

function Assert-True([bool]$Cond, [string]$Msg) {
    if ($Cond) { $script:passed++; Write-Host "  PASS: $Msg" }
    else { $script:failed++; Write-Host "  FAIL: $Msg" -ForegroundColor Red }
}

function Get-FreeTcpPort {
    $l = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $l.Start()
    $p = ([System.Net.IPEndPoint]$l.LocalEndpoint).Port
    $l.Stop()
    return $p
}

function Invoke-Preflight([string[]]$ArgsList) {
    $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $preflight @ArgsList 2>&1 | Out-String
    return @{ Code = $LASTEXITCODE; Out = $out }
}

Write-Host '=== WI-067 zonio-preflight tests ==='

# 1. Env mismatch fixture
$r1Dir = Join-Path $tmpRoot 'run-mismatch'
if (Test-Path $r1Dir) { Remove-Item -Recurse -Force $r1Dir }
$r1 = Invoke-Preflight @('-Phase', 'env', '-EnvPath', $mismatchEnv, '-RunDir', $r1Dir, '-WriteJson')
Assert-True ($r1.Code -eq 3) "mismatch fixture exits 3 (got $($r1.Code))"
Assert-True ($r1.Out -match 'INVALID RUN') 'mismatch output contains INVALID RUN'
Assert-True ($r1.Out -match '192\.0\.2\.100') 'mismatch output contains .env IP 192.0.2.100'
Assert-True ($r1.Out -match 'sync-bench-ip\.js --dry-run') 'mismatch output contains sync-bench-ip.js --dry-run'
Assert-True ($r1.Out -match 'sync-bench-ip\.js --ip ') 'mismatch output contains sync-bench-ip.js --ip'
$j1 = Get-Content (Join-Path $r1Dir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
Assert-True ($j1.verdict -eq 'INVALID RUN' -and $j1.diagnosis -eq 'env_ip_mismatch') "preflight.json records env_ip_mismatch"

# 2. Env loopback fixture & real local IPv4 fixture
$r2 = Invoke-Preflight @('-Phase', 'env', '-EnvPath', $loopbackEnv)
Assert-True ($r2.Code -eq 0) "loopback fixture exits 0 (got $($r2.Code))"

$localIp = ([System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
    Where-Object { $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' } |
    ForEach-Object { $_.GetIPProperties().UnicastAddresses } |
    Where-Object { $_.Address.AddressFamily -eq 'InterNetwork' -and -not $_.Address.IPAddressToString.StartsWith('169.254.') } |
    Select-Object -First 1).Address.IPAddressToString
if ($localIp) {
    $matchEnv = Join-Path $tmpRoot 'local-match.env.example'
    "MQTT_BROKER_URL=$localIp" | Set-Content -Encoding utf8 $matchEnv
    $r2b = Invoke-Preflight @('-Phase', 'env', '-EnvPath', $matchEnv)
    Assert-True ($r2b.Code -eq 0) "local IPv4 ($localIp) fixture exits 0 (got $($r2b.Code))"
}

# 3. run-lab.ps1 -DryRun -Upstream zonio with mismatch vs match
$dlBadOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -Upstream zonio -ZonioEnvPath $mismatchEnv 2>&1 | Out-String
$dlBadCode = $LASTEXITCODE
Assert-True ($dlBadCode -eq 3) "run-lab -DryRun -Upstream zonio mismatch exits 3 (got $dlBadCode)"
Assert-True ($dlBadOut -match '192\.0\.2\.100' -and $dlBadOut -match 'sync-bench-ip\.js') 'run-lab -DryRun mismatch prints IP and sync-bench-ip.js'

$dlOkOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -Upstream zonio -ZonioEnvPath $loopbackEnv 2>&1 | Out-String
$dlOkCode = $LASTEXITCODE
Assert-True ($dlOkCode -eq 0) "run-lab -DryRun -Upstream zonio match exits 0 (got $dlOkCode)"

# 4. Post-start: closed port on localhost (IPv4 vs ::1 per-address diagnosis)
$closedPort = Get-FreeTcpPort
$r4Dir = Join-Path $tmpRoot 'run-tcp'
if (Test-Path $r4Dir) { Remove-Item -Recurse -Force $r4Dir }
$r4 = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://localhost:$closedPort/api/app-mode", '-SkipVizProbe', '-RunDir', $r4Dir, '-TimeoutMs', '600')
Assert-True ($r4.Code -eq 3) "closed port exits 3 (got $($r4.Code))"
$j4 = Get-Content (Join-Path $r4Dir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
Assert-True ($j4.diagnosis -in @('tcp_refused', 'tcp_timeout')) "closed port diagnosis is tcp_refused/tcp_timeout (got $($j4.diagnosis))"
$families = @($j4.probes.appReady.addresses | ForEach-Object { $_.family })
Assert-True (($families -contains 'IPv4') -and ($families -contains 'IPv6')) "localhost probe records both IPv4 and IPv6 addresses ($($families -join ','))"

# 5. Post-start: TLS error (plain TCP server sending non-TLS bytes to https://)
$tlsPort = Get-FreeTcpPort
$nodeTlsScript = Join-Path $tmpRoot 'mock-bad-tls.js'
@"
const net = require('net');
const s = net.createServer((sock) => { sock.write('HTTP/1.1 400 Bad Request\r\n\r\n'); sock.destroy(); });
s.listen($tlsPort, '127.0.0.1', () => console.log('READY'));
"@ | Set-Content -Encoding utf8 $nodeTlsScript
$pTls = Start-Process 'node' -ArgumentList @("`"$nodeTlsScript`"") -WindowStyle Hidden -PassThru
try {
    Start-Sleep -Milliseconds 400
    $r5Dir = Join-Path $tmpRoot 'run-tls'
    if (Test-Path $r5Dir) { Remove-Item -Recurse -Force $r5Dir }
    $r5 = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "https://127.0.0.1:$tlsPort/api/app-mode", '-SkipVizProbe', '-RunDir', $r5Dir, '-TimeoutMs', '1500')
    Assert-True ($r5.Code -eq 3) "bad TLS exits 3 (got $($r5.Code))"
    $j5 = Get-Content (Join-Path $r5Dir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
    Assert-True ($j5.diagnosis -eq 'tls_error') "bad TLS diagnosis is tls_error (got $($j5.diagnosis))"
} finally {
    if ($null -ne $pTls -and -not $pTls.HasExited) { Stop-Process -Id $pTls.Id -Force -ErrorAction SilentlyContinue }
}

# 6. Post-start: HTTP 401, HTTP 403, and HTTP 200 ready
$httpPort = Get-FreeTcpPort
$nodeHttpScript = Join-Path $tmpRoot 'mock-http.js'
@"
const http = require('http');
const s = http.createServer((req, res) => {
  if (req.url === '/status/401') { res.writeHead(401, {'Content-Type':'application/json'}); res.end('{"message":"Login required"}'); return; }
  if (req.url === '/status/403') { res.writeHead(403, {'Content-Type':'application/json'}); res.end('{"message":"Invalid session"}'); return; }
  if (req.url === '/api/app-mode') { res.writeHead(200, {'Content-Type':'application/json'}); res.end('{"mode":"dev"}'); return; }
  res.writeHead(404); res.end();
});
s.listen($httpPort, '127.0.0.1', () => console.log('READY'));
"@ | Set-Content -Encoding utf8 $nodeHttpScript
$pHttp = Start-Process 'node' -ArgumentList @("`"$nodeHttpScript`"") -WindowStyle Hidden -PassThru
try {
    Start-Sleep -Milliseconds 400
    $r6a = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/status/401", '-SkipVizProbe')
    Assert-True ($r6a.Code -eq 3 -and $r6a.Out -match 'http_auth') "HTTP 401 classified as http_auth (code=$($r6a.Code))"

    $r6b = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/status/403", '-SkipVizProbe')
    Assert-True ($r6b.Code -eq 3 -and $r6b.Out -match 'http_auth') "HTTP 403 classified as http_auth (code=$($r6b.Code))"

    $r6cDir = Join-Path $tmpRoot 'run-ready'
    if (Test-Path $r6cDir) { Remove-Item -Recurse -Force $r6cDir }
    $r6c = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/api/app-mode", '-SkipVizProbe', '-RunDir', $r6cDir)
    Assert-True ($r6c.Code -eq 0) "HTTP 200 /api/app-mode exits 0 (got $($r6c.Code))"
    $j6c = Get-Content (Join-Path $r6cDir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
    Assert-True ($j6c.verdict -eq 'PASS' -and $j6c.diagnosis -eq 'ready') "preflight.json records PASS/ready"
} finally {
    if ($null -ne $pHttp -and -not $pHttp.HasExited) { Stop-Process -Id $pHttp.Id -Force -ErrorAction SilentlyContinue }
}

# 7. zonio_app .env untouched
if ($zonioEnvHashBefore) {
    $zonioEnvHashAfter = (Get-FileHash -LiteralPath $zonioEnvReal -Algorithm SHA256).Hash
    Assert-True ($zonioEnvHashBefore -eq $zonioEnvHashAfter) 'zonio_app vanilla_v1.11/.env SHA-256 unchanged'
}

Write-Host "Summary: $script:passed passed, $script:failed failed."
if ($script:failed -gt 0) { exit 1 }
exit 0
