# RG-222 terrain-vs-road gate (ADR-041 (3)): fresh game code -> build -> roadaudit --gate. Headless dotnet, no Unity process, no notebook slot.
# Usage (from any worktree):  powershell -NoProfile -ExecutionPolicy Bypass -File tools/roadaudit/gate.ps1 [-Region 2:1021:1022 ...] [-Seed 1] [-Reach 5.7] [-Wait <minutes>] [-Log <file>]
# Exit codes: 0 green (no defect > 2 cm), 1 red (defects; JSON + summary say where), 2 usage / build error, 3 notebook busy (player running, measure lock, too little free RAM) or out of memory in the run.
# Without -Region the gate covers the whole block (3 x 3 regions around p1, p2, p2road + the RG-220 snapshot regions). See tools/roadaudit/README.md.
param(
    [string[]]$Region = @(),      # "face:row:col" (level 10); several allowed; replaces the default block
    [int]$Seed = 1,
    [double]$Reach = 5.7,         # metres beyond the ribbon edge in which every terrain vertex must sit at the ribbon height (bench reach, FlatMarginM today)
    [int]$Wait = 0,               # minutes to wait for a busy notebook before giving up with exit 3 (0 = report and exit at once)
    [string]$Log = ''
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$tmp = Join-Path $root 'artifacts/tmp'; New-Item -ItemType Directory -Force $tmp | Out-Null
if (-not $Log) { $Log = Join-Path $tmp ('gate-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log') }
$common = (& git -C $root rev-parse --path-format=absolute --git-common-dir).Trim()
$lock = Join-Path $common 'nightracer-measure.lock'

# 1. Is the notebook free? A running player holds ~3.3 GB; a measurement lock means RG-092-style timing is under way and a heavy dotnet run would distort it.
$deadline = (Get-Date).AddMinutes($Wait)
while ($true) {
    $why = @()
    if (Test-Path $lock) { $why += "measure lock present ($lock)" }
    $player = Get-Process -Name 'NightRacerKn5', 'WhatIf' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($player) { $why += "$($player.Name).exe is running (holds ~3.3 GB)" }
    $freeMb = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024)
    if ($freeMb -lt 1500) { $why += "only $freeMb MB free RAM (< 1500 MB)" }
    if ($why.Count -eq 0) { break }
    if ((Get-Date) -ge $deadline) { Write-Host ('gate: notebook busy - ' + ($why -join '; ') + '. Free it (or pass -Wait <minutes>) and rerun. No verdict.'); exit 3 }
    Write-Host ('gate: waiting - ' + ($why -join '; ')); Start-Sleep -Seconds 60
}

# 2. Fresh game code: always rebuild check.dll + the plugins (an incremental dotnet build, ~10 s), then rebuild the probe against them. A cached check.dll would measure old scripts.
Write-Host 'gate: compile-check (fresh check.dll) ...'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools/game-unity/compile-check.ps1')
if ($LASTEXITCODE -ne 0) { Write-Host 'gate: compile-check failed, the game scripts do not compile'; exit 2 }
Write-Host 'gate: build roadaudit ...'
& dotnet build (Join-Path $root 'tools/roadaudit') -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'gate: roadaudit build failed'; exit 2 }

# 3. Run (batches per region inside the exe, cache dropped between batches). Output also goes to the log.
$exeArgs = @((Join-Path $root 'artifacts/bin/roadaudit/release/roadaudit.dll'), '--gate', '--seed', "$Seed", '--reach', "$Reach", '--out', (Join-Path $root 'artifacts/roadaudit'))
foreach ($r in $Region) { $exeArgs += @('--region', $r) }
Write-Host "gate: run $($exeArgs -join ' ') -> $Log"
Push-Location $root
try { & dotnet @exeArgs 2>&1 | Tee-Object -FilePath $Log; $code = $LASTEXITCODE } finally { Pop-Location }
exit $code
