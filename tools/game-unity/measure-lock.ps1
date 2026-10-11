# Measurement lock shared by every worktree on this notebook: a measurement series holds it, builds and tests refuse to start while it is held.
# Before it, the user relayed "do not build now, S1 is running" between agent windows by hand (RG-025/032/033/036).
# The lock file lives in the git common dir (shared by all worktrees of the repo). Child processes of the series inherit NR_MEASURE_LOCK_PID and may run.
# A lock whose process is gone (killed series) is stale and removed with a warning.
#   . tools/game-unity/measure-lock.ps1
#   $own = Enter-MeasureLock 'game S1'; try { ... } finally { if ($own) { Exit-MeasureLock } }   # series
#   Assert-NoMeasureLock                                                                           # build / test entry points

function Get-MeasureLockPath {
    $common = (git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir 2>$null)
    if (-not $common) { $common = Join-Path $PSScriptRoot '../..' }   # no git: fall back to the repo folder
    Join-Path $common 'nightracer-measure.lock'
}

function Get-MeasureLock {
    $path = Get-MeasureLockPath
    if (-not (Test-Path $path)) { return $null }
    try { $lock = Get-Content $path -Raw | ConvertFrom-Json } catch { $lock = $null }
    $proc = if ($lock) { Get-Process -Id $lock.pid -ErrorAction SilentlyContinue } else { $null }
    if (-not $proc -or $proc.StartTime.ToString('s') -ne $lock.process_start) {
        Write-Warning "removing stale measurement lock (process gone): $path $(if ($lock) { "$($lock.name) since $($lock.started)" })"
        Remove-Item $path -Force -ErrorAction SilentlyContinue
        return $null
    }
    $lock
}

function Enter-MeasureLock([Parameter(Mandatory)][string]$Name) {
    # Returns $true when this call took the lock (call Exit-MeasureLock), $false when an enclosing series of this process tree holds it.
    $lock = Get-MeasureLock
    if ($lock -and "$($lock.pid)" -eq $env:NR_MEASURE_LOCK_PID) { return $false }
    if ($lock) { throw "measurement lock held by '$($lock.name)' since $($lock.started) (pid $($lock.pid), $($lock.worktree)); wait for it to finish" }
    $me = Get-Process -Id $PID
    [ordered]@{ name = $Name; pid = $PID; process_start = $me.StartTime.ToString('s'); started = (Get-Date).ToString('s'); worktree = (Resolve-Path "$PSScriptRoot/../..").Path } |
        ConvertTo-Json | Set-Content (Get-MeasureLockPath) -Encoding utf8
    $env:NR_MEASURE_LOCK_PID = "$PID"
    Write-Host "measurement lock taken: $Name ($(Get-MeasureLockPath))"
    $true
}

function Exit-MeasureLock {
    $lock = Get-MeasureLock
    if ($lock -and $lock.pid -eq $PID) { Remove-Item (Get-MeasureLockPath) -Force; Write-Host 'measurement lock released' }
    Remove-Item Env:NR_MEASURE_LOCK_PID -ErrorAction SilentlyContinue
}

function Assert-NoMeasureLock {
    $lock = Get-MeasureLock
    if ($lock -and "$($lock.pid)" -ne $env:NR_MEASURE_LOCK_PID) {
        throw "MEASUREMENT RUNNING: '$($lock.name)' since $($lock.started) in $($lock.worktree) (pid $($lock.pid)). Builds and tests would distort it; wait and retry. Lock: $(Get-MeasureLockPath)"
    }
}
