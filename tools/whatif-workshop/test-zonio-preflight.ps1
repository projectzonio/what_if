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
$dlBadOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -AllowStaleBuild -Upstream zonio -ZonioEnvPath $mismatchEnv 2>&1 | Out-String
$dlBadCode = $LASTEXITCODE
Assert-True ($dlBadCode -eq 3) "run-lab -DryRun -Upstream zonio mismatch exits 3 (got $dlBadCode)"
Assert-True ($dlBadOut -match '192\.0\.2\.100' -and $dlBadOut -match 'sync-bench-ip\.js') 'run-lab -DryRun mismatch prints IP and sync-bench-ip.js'

$dlOkOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -AllowStaleBuild -Upstream zonio -ZonioEnvPath $loopbackEnv 2>&1 | Out-String
$dlOkCode = $LASTEXITCODE
Assert-True ($dlOkCode -eq 0) "run-lab -DryRun -Upstream zonio match exits 0 (got $dlOkCode)"

# 4. Post-start: closed port on localhost with DEFAULT timeouts -> exact tcp_refused (IPv4 vs ::1)
$closedPort = Get-FreeTcpPort
$r4Dir = Join-Path $tmpRoot 'run-tcp'
if (Test-Path $r4Dir) { Remove-Item -Recurse -Force $r4Dir }
$r4 = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://localhost:$closedPort/api/app-mode", '-SkipVizProbe', '-SkipMqttProbe', '-RunDir', $r4Dir)
Assert-True ($r4.Code -eq 3) "closed port exits 3 (got $($r4.Code))"
$j4 = Get-Content (Join-Path $r4Dir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
Assert-True ($j4.diagnosis -eq 'tcp_refused') "closed port with default timeouts diagnosis is tcp_refused (got $($j4.diagnosis))"
$families = @($j4.probes.appReady.addresses | ForEach-Object { $_.family })
Assert-True (($families -contains 'IPv4') -and ($families -contains 'IPv6')) "localhost probe records both IPv4 and IPv6 addresses ($($families -join ','))"
$allListenerRefused = (@($j4.probes.appReady.addresses | Where-Object { $_.status -ne 'refused' -or $_.source -ne 'listener-table' }).Count -eq 0)
Assert-True $allListenerRefused 'closed loopback addresses classified as refused via listener-table'

# 4b. Post-start: non-routable 192.0.2.1 with short ConnectTimeoutMs -> tcp_timeout (or tcp_unreachable)
$r4bDir = Join-Path $tmpRoot 'run-timeout'
if (Test-Path $r4bDir) { Remove-Item -Recurse -Force $r4bDir }
$r4b = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', 'http://192.0.2.1:3000/api/app-mode', '-SkipVizProbe', '-SkipMqttProbe', '-RunDir', $r4bDir, '-ConnectTimeoutMs', '300')
Assert-True ($r4b.Code -eq 3) "non-routable 192.0.2.1 exits 3 (got $($r4b.Code))"
$j4b = Get-Content (Join-Path $r4bDir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
Assert-True ($j4b.diagnosis -in @('tcp_timeout', 'tcp_unreachable')) "non-routable 192.0.2.1 diagnosis is tcp_timeout/tcp_unreachable (got $($j4b.diagnosis))"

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
    $r5 = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "https://127.0.0.1:$tlsPort/api/app-mode", '-SkipVizProbe', '-SkipMqttProbe', '-RunDir', $r5Dir, '-TimeoutMs', '1500')
    Assert-True ($r5.Code -eq 3) "bad TLS exits 3 (got $($r5.Code))"
    $j5 = Get-Content (Join-Path $r5Dir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
    Assert-True ($j5.diagnosis -eq 'tls_error') "bad TLS diagnosis is tls_error (got $($j5.diagnosis))"
} finally {
    if ($null -ne $pTls -and -not $pTls.HasExited) { Stop-Process -Id $pTls.Id -Force -ErrorAction SilentlyContinue }
}

# 6. Post-start: HTTP 401, HTTP 403, HTTP 200 ready, and MQTT broker readiness
$httpPort = Get-FreeTcpPort
$mqttPort = Get-FreeTcpPort
$mqttClosedPort = Get-FreeTcpPort
$nodeHttpScript = Join-Path $tmpRoot 'mock-http.js'
@"
const http = require('http');
const net = require('net');
const s = http.createServer((req, res) => {
  if (req.url === '/status/401') { res.writeHead(401, {'Content-Type':'application/json'}); res.end('{"message":"Login required"}'); return; }
  if (req.url === '/status/403') { res.writeHead(403, {'Content-Type':'application/json'}); res.end('{"message":"Invalid session"}'); return; }
  if (req.url === '/api/app-mode') { res.writeHead(200, {'Content-Type':'application/json'}); res.end('{"mode":"dev"}'); return; }
  res.writeHead(404); res.end();
});
s.listen($httpPort, '127.0.0.1', () => console.log('READY'));
const m = net.createServer((sock) => { sock.end(); });
m.listen($mqttPort, '127.0.0.1');
"@ | Set-Content -Encoding utf8 $nodeHttpScript
$pHttp = Start-Process 'node' -ArgumentList @("`"$nodeHttpScript`"") -WindowStyle Hidden -PassThru
try {
    Start-Sleep -Milliseconds 400
    $r6a = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/status/401", '-SkipVizProbe', '-SkipMqttProbe')
    Assert-True ($r6a.Code -eq 3 -and $r6a.Out -match 'http_auth') "HTTP 401 classified as http_auth (code=$($r6a.Code))"

    $r6b = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/status/403", '-SkipVizProbe', '-SkipMqttProbe')
    Assert-True ($r6b.Code -eq 3 -and $r6b.Out -match 'http_auth') "HTTP 403 classified as http_auth (code=$($r6b.Code))"

    $r6cDir = Join-Path $tmpRoot 'run-ready'
    if (Test-Path $r6cDir) { Remove-Item -Recurse -Force $r6cDir }
    $r6c = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/api/app-mode", '-SkipVizProbe', '-SkipMqttProbe', '-RunDir', $r6cDir)
    Assert-True ($r6c.Code -eq 0) "HTTP 200 /api/app-mode exits 0 (got $($r6c.Code))"
    $j6c = Get-Content (Join-Path $r6cDir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
    Assert-True ($j6c.verdict -eq 'PASS' -and $j6c.diagnosis -eq 'ready') "preflight.json records PASS/ready"

    # 6d. MQTT broker unreachable -> INVALID RUN mqtt_unreachable with sync-bench-ip.js
    $mqttBadEnv = Join-Path $tmpRoot 'mqtt-bad.env'
    "MQTT_BROKER_URL=mqtt://127.0.0.1:$mqttClosedPort" | Set-Content -Encoding utf8 $mqttBadEnv
    $r6dDir = Join-Path $tmpRoot 'run-mqtt-bad'
    if (Test-Path $r6dDir) { Remove-Item -Recurse -Force $r6dDir }
    $r6d = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/api/app-mode", '-SkipVizProbe', '-EnvPath', $mqttBadEnv, '-RunDir', $r6dDir)
    Assert-True ($r6d.Code -eq 3) "closed MQTT broker exits 3 (got $($r6d.Code))"
    Assert-True ($r6d.Out -match 'mqtt_unreachable' -and $r6d.Out -match 'sync-bench-ip\.js --dry-run') 'closed MQTT broker prints mqtt_unreachable and sync-bench-ip.js'
    $j6d = Get-Content (Join-Path $r6dDir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
    Assert-True ($j6d.diagnosis -eq 'mqtt_unreachable') "preflight.json records mqtt_unreachable (got $($j6d.diagnosis))"

    # 6e. MQTT broker reachable -> PASS
    $mqttOkEnv = Join-Path $tmpRoot 'mqtt-ok.env'
    "MQTT_BROKER_URL=127.0.0.1:$mqttPort" | Set-Content -Encoding utf8 $mqttOkEnv
    $r6eDir = Join-Path $tmpRoot 'run-mqtt-ok'
    if (Test-Path $r6eDir) { Remove-Item -Recurse -Force $r6eDir }
    $r6e = Invoke-Preflight @('-Phase', 'post', '-ReadyUrl', "http://127.0.0.1:$httpPort/api/app-mode", '-SkipVizProbe', '-EnvPath', $mqttOkEnv, '-RunDir', $r6eDir)
    Assert-True ($r6e.Code -eq 0) "reachable MQTT broker exits 0 (got $($r6e.Code))"
    $j6e = Get-Content (Join-Path $r6eDir 'preflight.json') -Raw -Encoding utf8 | ConvertFrom-Json
    Assert-True ($j6e.probes.mqttBroker.state -eq 'ready') "preflight.json records mqttBroker ready"
} finally {
    if ($null -ne $pHttp -and -not $pHttp.HasExited) { Stop-Process -Id $pHttp.Id -Force -ErrorAction SilentlyContinue }
}

# 7. run-lab.ps1 -Upstream mock probe (normal & MOCK_READONLY=1) + -MockReadOnly + -OracleMutant
. $runLab -FunctionsOnly
$workDir = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$mockScript = Join-Path $PSScriptRoot 'mock-zonio-upstream.mjs'
foreach ($ro in @($false, $true)) {
    $mockPort = Get-FreeTcpPort
    $savedPort = $env:MOCK_ZONIO_PORT; $savedRo = $env:MOCK_READONLY
    $env:MOCK_ZONIO_PORT = "$mockPort"
    if ($ro) { $env:MOCK_READONLY = '1' } else { Remove-Item Env:MOCK_READONLY -ErrorAction SilentlyContinue }
    $pMock = Start-Process 'node' -ArgumentList @("`"$mockScript`"") -WorkingDirectory $workDir -WindowStyle Hidden -PassThru
    $env:MOCK_ZONIO_PORT = $savedPort; $env:MOCK_READONLY = $savedRo
    try {
        $healthUrl = Get-UpstreamHealthUrl 'mock' "http://127.0.0.1:$mockPort"
        Assert-True ($healthUrl -eq "http://127.0.0.1:$mockPort/ai/v1/health") "run-lab mock health URL is /ai/v1/health (ro=$ro)"
        $ok = $false
        for ($i = 0; $i -lt 25; $i++) { if (Test-HttpOk $healthUrl) { $ok = $true; break }; Start-Sleep -Milliseconds 150 }
        Assert-True $ok "run-lab Test-HttpOk succeeds against mock-zonio-upstream.mjs (ro=$ro)"
    } finally {
        if ($null -ne $pMock -and -not $pMock.HasExited) { Stop-Process -Id $pMock.Id -Force -ErrorAction SilentlyContinue }
    }
}

$dummyOracle = Join-Path $tmpRoot 'dummy-oracle.json'
'{"name":"dummy","steps":[]}' | Set-Content -Encoding utf8 $dummyOracle
$roDryOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -AllowStaleBuild -Upstream mock -MockReadOnly -Oracle $dummyOracle -OracleMutant spawn-broken 2>&1 | Out-String
Assert-True ($LASTEXITCODE -eq 0 -and $roDryOut -match 'MOCK_READONLY=1' -and $roDryOut -match 'mutant=spawn-broken') 'run-lab -DryRun accepts -MockReadOnly and -OracleMutant spawn-broken'
$cpDryOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -AllowStaleBuild -Upstream mock -Oracle $dummyOracle -OracleMutant cover-popup 2>&1 | Out-String
Assert-True ($LASTEXITCODE -eq 0 -and $cpDryOut -match 'mutant=cover-popup') 'run-lab -DryRun accepts -OracleMutant cover-popup'
# WI-076: env-only mutants pass -OracleMutant (no ValidateSet); the selftest does not depend on artifacts/wi015/build (-AllowStaleBuild in every DryRun above)
foreach ($m in @('placement-ignore-slot', 'values-ignore-telemetry', 'dash-empty')) {
    $mOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -AllowStaleBuild -Upstream mock -Oracle $dummyOracle -OracleMutant $m 2>&1 | Out-String
    Assert-True ($LASTEXITCODE -eq 0 -and $mOut -match "mutant=$m") "run-lab -DryRun accepts -OracleMutant $m"
}


# 8. lab-oracle.ps1 reality2 + upstream=none -> PASS (whereas reality1 + upstream=none -> INVALID RUN), plus expectUpstream=none rules (WI-076)
$labOracle = Join-Path $PSScriptRoot 'lab-oracle.ps1'
foreach ($modeCase in @(@{ mode = 'reality2'; expect = 0 }, @{ mode = 'reality1'; expect = 3 })) {
    $oDir = Join-Path $tmpRoot "oracle-$($modeCase.mode)"
    if (Test-Path $oDir) { Remove-Item -Recurse -Force $oDir }
    New-Item -ItemType Directory -Force $oDir | Out-Null
    @{ verdict = 'PASS'; reason = 'ok'; scenario = 'test'; posts = 0; steps = @(@{ type = 'click'; detail = 'clicked btn' }) } | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 (Join-Path $oDir 'oracle-client.json')
    @{ mode = $modeCase.mode; upstream = 'none'; notes = @(); playerTimedOut = $false } | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $oDir 'run-info.json')
    'placeholder' | Set-Content -Encoding utf8 (Join-Path $oDir 'oracle-final.png')
    'placeholder' | Set-Content -Encoding utf8 (Join-Path $oDir 'player.log')
    '2026-12-01 ui    click btn' | Set-Content -Encoding utf8 (Join-Path $oDir 'player.ui.log')
    '2026-12-01 http  GET /v0/health' | Set-Content -Encoding utf8 (Join-Path $oDir 'server-requests.log')
    $oOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $labOracle -RunDir $oDir 2>&1 | Out-String
    Assert-True ($LASTEXITCODE -eq $modeCase.expect) "lab-oracle $($modeCase.mode) + upstream=none exits $($modeCase.expect) (got $LASTEXITCODE)"
}

$scWithExpect = Join-Path $tmpRoot 'sc-expect-none.json'
@{ schema = 'wi055-oracle-1'; name = 'sc-expect-none'; expectUpstream = 'none'; steps = @() } | ConvertTo-Json | Set-Content -Encoding utf8 $scWithExpect
$scNoExpect = Join-Path $tmpRoot 'sc-no-expect.json'
@{ schema = 'wi055-oracle-1'; name = 'sc-no-expect'; steps = @() } | ConvertTo-Json | Set-Content -Encoding utf8 $scNoExpect
$offlineCases = @(
    @{ name = 'expect-none-upstream-none'; sc = $scWithExpect; upstream = 'none'; posts = 0; expect = 0 },
    @{ name = 'no-expect-upstream-none'; sc = $scNoExpect; upstream = 'none'; posts = 0; expect = 3 },
    @{ name = 'expect-none-upstream-viz'; sc = $scWithExpect; upstream = 'viz'; posts = 0; expect = 3 },
    @{ name = 'expect-none-posts-gt0'; sc = $scWithExpect; upstream = 'none'; posts = 1; expect = 3 }
)
foreach ($oc in $offlineCases) {
    $oDir = Join-Path $tmpRoot "oracle-$($oc.name)"
    if (Test-Path $oDir) { Remove-Item -Recurse -Force $oDir }
    New-Item -ItemType Directory -Force $oDir | Out-Null
    @{ verdict = 'PASS'; reason = 'ok'; scenario = $oc.name; scenarioFile = $oc.sc; posts = $oc.posts; steps = @() } | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 (Join-Path $oDir 'oracle-client.json')
    @{ mode = 'reality1'; upstream = $oc.upstream; oracle = $oc.sc; notes = @(); playerTimedOut = $false } | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $oDir 'run-info.json')
    'placeholder' | Set-Content -Encoding utf8 (Join-Path $oDir 'oracle-final.png')
    'placeholder' | Set-Content -Encoding utf8 (Join-Path $oDir 'player.log')
    '2026-12-01 ui    dashboard open' | Set-Content -Encoding utf8 (Join-Path $oDir 'player.ui.log')
    $srvLog = if ($oc.posts -gt 0) { '2026-12-01 http  POST /v0/zonio/units' } else { '2026-12-01 http  GET /v0/health' }
    $srvLog | Set-Content -Encoding utf8 (Join-Path $oDir 'server-requests.log')
    $oOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $labOracle -RunDir $oDir 2>&1 | Out-String
    Assert-True ($LASTEXITCODE -eq $oc.expect) "lab-oracle $($oc.name) exits $($oc.expect) (got $LASTEXITCODE)"
}

# 9. zonio_app .env untouched
if ($zonioEnvHashBefore) {
    $zonioEnvHashAfter = (Get-FileHash -LiteralPath $zonioEnvReal -Algorithm SHA256).Hash
    Assert-True ($zonioEnvHashBefore -eq $zonioEnvHashAfter) 'zonio_app vanilla_v1.11/.env SHA-256 unchanged'
}

Write-Host "Summary: $script:passed passed, $script:failed failed."
if ($script:failed -gt 0) { exit 1 }
exit 0
