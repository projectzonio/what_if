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
    if ($env:NR_LOCK_DIR) { $common = $env:NR_LOCK_DIR }   # test hook (test-measure-lock.ps1): isolated lock directory
    Join-Path $common 'nightracer-measure.lock'
}

# Scheduled tasks that steal the focus and so cost the exclusive fullscreen of a series (2026-10-24: the Zonio autosnapshot, an interactive
# powershell every ~15 min). The user decided 2026-10-26: the measurement lock pauses them for the series and enables them again afterwards.
# The paused names are kept in the lock file, so a killed series is repaired by the next stale-lock cleanup. Skipped for the lock tests (NR_LOCK_DIR)
# and with NR_NO_TASK_PAUSE=1.
$script:FocusThiefTasks = @('\Zonio Project Autosnapshot')

function Suspend-FocusThieves {
    if ($env:NR_LOCK_DIR -or $env:NR_NO_TASK_PAUSE) { return @() }
    $paused = @()
    foreach ($full in $script:FocusThiefTasks) {
        $name = Split-Path $full -Leaf; $tp = $full.Substring(0, $full.Length - $name.Length)
        try {
            $t = Get-ScheduledTask -TaskName $name -TaskPath $tp -ErrorAction Stop
            if ($t.State -ne 'Disabled') { Disable-ScheduledTask -TaskName $name -TaskPath $tp -ErrorAction Stop | Out-Null; $paused += $full; Write-Host "paused scheduled task for the series: $full" }
        } catch { Write-Warning "could not pause scheduled task $full ($($_.Exception.Message)); the series may lose exclusive fullscreen" }
    }
    , $paused
}

function Resume-FocusThieves($names) {
    foreach ($full in @($names | Where-Object { $_ })) {
        $name = Split-Path $full -Leaf; $tp = $full.Substring(0, $full.Length - $name.Length)
        try { Enable-ScheduledTask -TaskName $name -TaskPath $tp -ErrorAction Stop | Out-Null; Write-Host "re-enabled scheduled task: $full" }
        catch { Write-Warning "could not re-enable scheduled task $full ($($_.Exception.Message)); enable it by hand: Enable-ScheduledTask -TaskName '$name' -TaskPath '$tp'" }
    }
}

function Get-MeasureLock {
    $path = Get-MeasureLockPath
    if (-not (Test-Path $path)) { return $null }
    try { $lock = Get-Content $path -Raw | ConvertFrom-Json } catch { $lock = $null }
    $proc = if ($lock) { Get-Process -Id $lock.pid -ErrorAction SilentlyContinue } else { $null }
    if (-not $proc -or $proc.StartTime.ToString('s') -ne $lock.process_start) {
        Write-Warning "removing stale measurement lock (process gone): $path $(if ($lock) { "$($lock.name) since $($lock.started)" })"
        if ($lock -and $lock.paused_tasks) { Resume-FocusThieves $lock.paused_tasks }
        Remove-Item $path -Force -ErrorAction SilentlyContinue
        return $null
    }
    $lock
}

function Enter-MeasureLock([Parameter(Mandatory)][string]$Name, [int]$TimeoutMinutes = 30) {
    # Returns $true when this call took the lock (call Exit-MeasureLock), $false when an enclosing series of this process tree holds it.
    # A held notebook slot (build / player run of another worker) is waited for, not refused (ADR-028).
    Wait-NotebookSlotFree $TimeoutMinutes
    $lock = Get-MeasureLock
    if ($lock -and "$($lock.pid)" -eq $env:NR_MEASURE_LOCK_PID) { return $false }
    if ($lock) { throw "measurement lock held by '$($lock.name)' since $($lock.started) (pid $($lock.pid), $($lock.worktree)); wait for it to finish" }
    $me = Get-Process -Id $PID
    $paused = Suspend-FocusThieves
    [ordered]@{ name = $Name; pid = $PID; process_start = $me.StartTime.ToString('s'); started = (Get-Date).ToString('s'); worktree = (Resolve-Path "$PSScriptRoot/../..").Path; paused_tasks = @($paused) } |
        ConvertTo-Json | Set-Content (Get-MeasureLockPath) -Encoding utf8
    $env:NR_MEASURE_LOCK_PID = "$PID"
    Write-Host "measurement lock taken: $Name ($(Get-MeasureLockPath))"
    $true
}

function Exit-MeasureLock {
    $lock = Get-MeasureLock
    if ($lock -and $lock.pid -eq $PID) { Resume-FocusThieves $lock.paused_tasks; Remove-Item (Get-MeasureLockPath) -Force; Write-Host 'measurement lock released' }
    Remove-Item Env:NR_MEASURE_LOCK_PID -ErrorAction SilentlyContinue
}

function Assert-NoMeasureLock {
    $lock = Get-MeasureLock
    if ($lock -and "$($lock.pid)" -ne $env:NR_MEASURE_LOCK_PID) {
        throw "MEASUREMENT RUNNING: '$($lock.name)' since $($lock.started) in $($lock.worktree) (pid $($lock.pid)). Builds and tests would distort it; wait and retry. Lock: $(Get-MeasureLockPath)"
    }
}

# ---- Notebook slot (ADR-028, RG-086): one Unity build / player run / Blender job at a time on this notebook -------------------------
# Callers wait instead of asking the user "is the notebook free?". Same location as the measure lock, owner = pid + start time + ticket/purpose.
#   $own = Enter-NotebookSlot 'RG-086 build'; try { ... } finally { if ($own) { Exit-NotebookSlot } }
#   Use-NotebookSlot 'RG-086 env'      # for dot-sourced env.ps1 helpers: takes the slot for the life of this process (released on exit)
# Measure lock has precedence: no slot is granted to a foreign process tree while a series runs, and a series waits for a held slot.
# Re-entrant: the holder and its child processes (NR_SLOT_PID) pass through. A holder whose process is gone is cleaned up.

function Get-NotebookSlotPath { Join-Path (Split-Path (Get-MeasureLockPath)) 'nightracer-slot.lock' }

function Get-NotebookSlot {
    $path = Get-NotebookSlotPath
    if (-not (Test-Path $path)) { return $null }
    try { $slot = Get-Content $path -Raw | ConvertFrom-Json } catch { $slot = $null }
    $proc = if ($slot -and $slot.pid) { Get-Process -Id $slot.pid -ErrorAction SilentlyContinue } else { $null }
    if (-not $proc -or $proc.StartTime.ToString('s') -ne $slot.process_start) {
        # unreadable file may be a holder mid-write: only remove it when older than a few seconds
        if (-not $slot -and ((Get-Date) - (Get-Item $path).LastWriteTime).TotalSeconds -lt 5) { return [pscustomobject]@{ name = '(writing)'; pid = 0; started = '' } }
        Write-Warning "removing stale notebook slot (process gone): $path $(if ($slot) { "$($slot.name) since $($slot.started)" })"
        Remove-Item $path -Force -ErrorAction SilentlyContinue
        return $null
    }
    $slot
}

function Test-SlotMine($slot) { $slot -and ($slot.pid -eq $PID -or "$($slot.pid)" -eq $env:NR_SLOT_PID) }

function Wait-NotebookSlotFree([int]$TimeoutMinutes = 30) {
    # Used by Enter-MeasureLock: wait while a foreign process tree holds the slot.
    $deadline = (Get-Date).AddMinutes($TimeoutMinutes); $told = $false
    while ($true) {
        $slot = Get-NotebookSlot
        if (-not $slot -or (Test-SlotMine $slot)) { return }
        if (-not $told) { Write-Host "notebook slot held by '$($slot.name)' since $($slot.started) (pid $($slot.pid)); waiting"; $told = $true }
        if ((Get-Date) -gt $deadline) { throw "timeout ($TimeoutMinutes min) waiting for notebook slot held by '$($slot.name)' (pid $($slot.pid))" }
        Start-Sleep -Seconds 2
    }
}

function Enter-NotebookSlot([Parameter(Mandatory)][string]$Name, [int]$TimeoutMinutes = 30) {
    # Returns $true when this call took the slot (call Exit-NotebookSlot), $false when this process or its parent already holds it.
    $path = Get-NotebookSlotPath
    $deadline = (Get-Date).AddMinutes($TimeoutMinutes); $told = $false
    while ($true) {
        $slot = Get-NotebookSlot
        if (Test-SlotMine $slot) { return $false }
        $mlock = Get-MeasureLock
        $measureBlocks = $mlock -and "$($mlock.pid)" -ne $env:NR_MEASURE_LOCK_PID
        if (-not $slot -and -not $measureBlocks) {
            $me = Get-Process -Id $PID
            $json = [ordered]@{ name = $Name; pid = $PID; process_start = $me.StartTime.ToString('s'); started = (Get-Date).ToString('s'); worktree = (Resolve-Path "$PSScriptRoot/../..").Path } | ConvertTo-Json
            try {
                $fs = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)   # atomic: loser of a race gets IOException
                try { $b = [Text.UTF8Encoding]::new($false).GetBytes($json); $fs.Write($b, 0, $b.Length) } finally { $fs.Dispose() }
                $env:NR_SLOT_PID = "$PID"
                Write-Host "notebook slot taken: $Name"
                return $true
            } catch [IO.IOException] { continue }
        }
        if (-not $told) {
            if ($measureBlocks) { Write-Host "measurement '$($mlock.name)' running (pid $($mlock.pid)); '$Name' waits for the notebook" }
            else { Write-Host "notebook slot held by '$($slot.name)' since $($slot.started) (pid $($slot.pid)); '$Name' waits" }
            $told = $true
        }
        if ((Get-Date) -gt $deadline) { throw "timeout ($TimeoutMinutes min) waiting for the notebook ($(if ($measureBlocks) { "measurement '$($mlock.name)'" } else { "slot '$($slot.name)'" }))" }
        Start-Sleep -Seconds 2
    }
}

function Exit-NotebookSlot {
    $slot = Get-NotebookSlot
    if ($slot -and $slot.pid -eq $PID) { Remove-Item (Get-NotebookSlotPath) -Force -ErrorAction SilentlyContinue; Write-Host 'notebook slot released' }
    if ($env:NR_SLOT_PID -eq "$PID") { Remove-Item Env:NR_SLOT_PID -ErrorAction SilentlyContinue }
}

function Use-NotebookSlot([Parameter(Mandatory)][string]$Name, [int]$TimeoutMinutes = 30) {
    # For dot-sourced env helpers: hold the slot until this process exits (a crash leaves a dead PID, cleaned by the next waiter).
    if (Enter-NotebookSlot $Name $TimeoutMinutes) {
        # self-contained action: functions of a dot-sourced script may not be visible from the event runspace scope
        $path = Get-NotebookSlotPath; $mypid = $PID
        Register-EngineEvent -SourceIdentifier PowerShell.Exiting -MessageData @($path, $mypid) -Action {
            $p, $o = $Event.MessageData
            try { if ((Get-Content $p -Raw | ConvertFrom-Json).pid -eq $o) { Remove-Item $p -Force } } catch {}
        } | Out-Null
    }
}
