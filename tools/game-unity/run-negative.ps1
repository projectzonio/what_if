# Negative smoke runs: the exported player must refuse broken vehicle data (logged, exit 2, no crash, no fallback car).
# Builds four broken copies of the synced car data under artifacts/rg030/negative and runs run-smoke.ps1 on each.
. "$PSScriptRoot/env.ps1"
$src = Join-Path $script:Project 'Assets/StreamingAssets/Cars/nr-placeholder-car'
$neg = Join-Path $script:Art 'negative'
Remove-Item $neg -Recurse -Force -ErrorAction SilentlyContinue
$cases = @{
    mass    = { param($d) $v = Get-Content "$d/vehicle.json" -Raw | ConvertFrom-Json; $v.spec.massKg = 10; $v | ConvertTo-Json -Depth 10 | Set-Content "$d/vehicle.json" -Encoding utf8 }
    json    = { param($d) Set-Content "$d/vehicle.json" '{ this is not json' -Encoding utf8 }
    track   = { param($d) $v = Get-Content "$d/vehicle.json" -Raw | ConvertFrom-Json; $v.trackWidthM = 1.7; $v | ConvertTo-Json -Depth 10 | Set-Content "$d/vehicle.json" -Encoding utf8 }
    missing = { param($d) Remove-Item "$d/vehicle.json" }
}
$fail = 0
foreach ($k in 'mass', 'json', 'track', 'missing') {
    $d = Join-Path $neg $k
    New-Item -ItemType Directory -Force $d | Out-Null
    Copy-Item "$src/*" $d
    & $cases[$k] $d
    $rep = Join-Path $neg "$k.report.json"
    & "$PSScriptRoot/run-smoke.ps1" -DataDir $d -Report $rep | Out-Null
    $code = $LASTEXITCODE
    $r = Get-Content $rep -Raw | ConvertFrom-Json
    $ok = ($code -eq 2 -and $r.status -eq 'refused')
    "$k : player exit=$code status=$($r.status) -> $(if ($ok) { 'REFUSED (expected)' } else { 'UNEXPECTED' }) :: $($r.error)"
    if (-not $ok) { $fail++ }
}
exit $(if ($fail) { 1 } else { 0 })
