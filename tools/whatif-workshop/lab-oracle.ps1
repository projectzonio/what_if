# Evaluates one Workshop lab oracle run (WI-055): turns the evidence in a run directory into oracle-result.json with
# PASS | FAIL | INVALID RUN and prints a short evidence digest. Exit code: 0 PASS, 1 FAIL, 3 INVALID RUN.
#
# Inputs (written by run-lab.ps1 + the client --oracle-scenario): oracle-client.json, oracle-final.png, player.log, player.ui.log,
# server-requests.log, run-info.json.
# Rules (test-the-test, Zonio .claude/skills/test-the-test/SKILL.md: three results, not two):
#   - INVALID RUN when the precondition was not reproduced or the evidence is missing: no oracle-client.json (crash, timeout), launcher error,
#     upstream not ready, missing screenshot/UI log/server log. A missing piece of evidence can never become PASS.
#   - A client PASS is cross-checked against the logs: every non-blocked click step needs a "ui    click" line, and when the client saw a
#     POST the server log needs a POST line. A PASS the logs do not back is INVALID RUN (the oracle did not see its subject).
#   - FAIL stays FAIL (the client found a blocked click or an unmet expectation); missing logs are listed but do not hide the FAIL.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/lab-oracle.ps1 -RunDir artifacts/workshop-lab/runs/<runId>
param([Parameter(Mandatory = $true)][string]$RunDir)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$RunDir = (Resolve-Path $RunDir).Path

function Read-Json([string]$p) { if (Test-Path $p) { try { return Get-Content $p -Raw -Encoding utf8 | ConvertFrom-Json } catch { return $null } } return $null }
function Get-Prop($o, [string]$n, $default = $null) { if ($null -ne $o -and $o.PSObject.Properties.Name -contains $n) { return $o.$n } return $default }
function Select-Lines([string]$p, [string]$pattern, [int]$max = 8) {
    if (-not (Test-Path $p)) { return @() }
    return @(Select-String -Path $p -Pattern $pattern -Encoding utf8 | Select-Object -Last $max | ForEach-Object { $_.Line })
}

$client = Read-Json (Join-Path $RunDir 'oracle-client.json')
$info = Read-Json (Join-Path $RunDir 'run-info.json')
$paths = [ordered]@{
    screenshot = Join-Path $RunDir 'oracle-final.png'
    uiLog = Join-Path $RunDir 'player.ui.log'
    playerLog = Join-Path $RunDir 'player.log'
    serverLog = Join-Path $RunDir 'server-requests.log'
}
$missing = @($paths.Keys | Where-Object { -not (Test-Path $paths[$_]) })

$clientVerdict = Get-Prop $client 'verdict' ''
$verdict = $clientVerdict
$reason = Get-Prop $client 'reason' ''
$checks = @()

$launcherErrors = @(Get-Prop $info 'notes' @() | Where-Object { "$_" -like 'ERROR:*' })
if ($null -eq $client) {
    $verdict = 'INVALID RUN'
    $reason = 'client wrote no oracle-client.json' + $(if (Get-Prop $info 'playerTimedOut' $false) { ' (client killed after the oracle timeout)' } elseif ($launcherErrors.Count -gt 0) { " (launcher: $($launcherErrors[0]))" } else { ' (crash or no --oracle-out)' })
}
elseif ($clientVerdict -notin @('PASS', 'FAIL', 'INVALID RUN')) {
    $verdict = 'INVALID RUN'; $reason = "unknown client verdict '$clientVerdict'"
}

$scenarioFilePath = Get-Prop $client 'scenarioFile' (Get-Prop $info 'oracle' '')
$scenarioJson = if ($scenarioFilePath) { Read-Json $scenarioFilePath } else { $null }
$expectUpstream = [string](Get-Prop $scenarioJson 'expectUpstream' '')
$upstream = [string](Get-Prop $info 'upstream' '')
$runMode = [string](Get-Prop $info 'mode' 'reality1')

if ($verdict -in @('PASS', 'FAIL') -and $expectUpstream -eq 'none' -and $upstream -ne 'none') {
    $verdict = 'INVALID RUN'
    $reason = "offline scenario run with live upstream ($upstream)"
}

if ($verdict -eq 'PASS') {
    if ($missing.Count -gt 0) { $verdict = 'INVALID RUN'; $reason = "evidence missing: $($missing -join ', ')" }
}
if ($verdict -eq 'PASS') {
    $clickSteps = @((Get-Prop $client 'steps' @()) | Where-Object { $_.type -eq 'click' -and $_.detail -like 'clicked *' }).Count
    $uiClicks = @(Select-Lines $paths.uiLog ' ui    click ' 1000).Count
    $checks += "click steps=$clickSteps, UI log click lines=$uiClicks"
    if ($uiClicks -lt $clickSteps) { $verdict = 'INVALID RUN'; $reason = "client PASS but UI log shows $uiClicks click(s) for $clickSteps click step(s)" }
    $clientPosts = [int](Get-Prop $client 'posts' 0)
    $srvPosts = @(Select-Lines $paths.serverLog ' http  POST ' 1000).Count
    $checks += "client POSTs=$clientPosts, server log POST lines=$srvPosts"
    if ($verdict -eq 'PASS' -and $clientPosts -gt 0 -and $srvPosts -eq 0) { $verdict = 'INVALID RUN'; $reason = "client PASS with $clientPosts POST(s) but the server log has none" }
    if ($verdict -eq 'PASS' -and $runMode -eq 'reality1' -and $upstream -eq 'none') {
        if ($expectUpstream -eq 'none') {
            # WI-082: only POSTs to the Zonio API (/v0/zonio/...) are upstream traffic; a local POST such as /v0/elevator/request is not.
            # An older client without 'zonioPosts' falls back to the total.
            $zonioPosts = [int](Get-Prop $client 'zonioPosts' $clientPosts)
            if ($zonioPosts -gt 0) {
                $verdict = 'INVALID RUN'
                $reason = "offline scenario (expectUpstream=none) sent $zonioPosts Zonio POST(s)"
            } else {
                $checks += "offline exception: expectUpstream=none, upstream=none, zonioPosts=$zonioPosts (local posts=$clientPosts)"
            }
        } else {
            $verdict = 'INVALID RUN'
            $reason = 'PASS without upstream is impossible for a Reality 1 scenario'
        }
    }
}

$evidence = @()
$evidence += Select-Lines $paths.uiLog ' (ui    click|req   request|http  POST|oracle verdict|ui    dashboard)' 6
$evidence += Select-Lines $paths.serverLog ' http  (POST|GET /v0/zonio/dashboard)' 4
$code = switch ($verdict) { 'PASS' { 0 } 'FAIL' { 1 } default { 3 } }

$result = [ordered]@{
    schema = 'wi055-oracle-result-1'
    verdict = $verdict
    reason = $reason
    clientVerdict = $clientVerdict
    scenario = Get-Prop $client 'scenario' ''
    scenarioFile = Get-Prop $client 'scenarioFile' (Get-Prop $info 'oracle' '')
    mutant = Get-Prop $info 'oracleMutant' ''
    upstream = Get-Prop $info 'upstream' ''
    runDir = $RunDir
    screenshot = if (Test-Path $paths.screenshot) { $paths.screenshot } else { '' }
    logs = [ordered]@{ ui = $paths.uiLog; player = $paths.playerLog; server = $paths.serverLog }
    missing = $missing
    crossChecks = $checks
    failedStep = Get-Prop $client 'failedStep' -1
    evidence = $evidence
    evaluatedUtc = (Get-Date).ToUniversalTime().ToString('o')
}
$result | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 (Join-Path $RunDir 'oracle-result.json')

"ORACLE $verdict :: $reason"
"  run:        $RunDir"
"  result:     $(Join-Path $RunDir 'oracle-result.json')"
"  screenshot: $($result.screenshot)"
"  logs:       $($paths.uiLog) | $($paths.serverLog) | $($paths.playerLog)"
if ($missing.Count -gt 0) { "  missing:    $($missing -join ', ')" }
foreach ($c in $checks) { "  check:      $c" }
foreach ($e in $evidence) { "  > $e" }
exit $code
