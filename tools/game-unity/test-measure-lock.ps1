# Test of the measure lock + notebook slot (RG-086). Uses an isolated lock dir (NR_LOCK_DIR); exit 0 only when every case passes.
#   powershell -File tools/game-unity/test-measure-lock.ps1
$ErrorActionPreference = 'Stop'
$lib = Join-Path $PSScriptRoot 'measure-lock.ps1'
$dir = Join-Path ([IO.Path]::GetTempPath()) "nr-lock-test-$PID"
New-Item -ItemType Directory -Force $dir | Out-Null
$env:NR_LOCK_DIR = $dir
Remove-Item Env:NR_SLOT_PID, Env:NR_MEASURE_LOCK_PID -ErrorAction SilentlyContinue
. $lib
$script:fail = 0
function Check([string]$what, [bool]$ok) { if ($ok) { Write-Host "PASS $what" } else { Write-Host "FAIL $what"; $script:fail++ } }
# child helper: runs code with the lib loaded, in a fresh powershell (own PID), inherits NR_LOCK_DIR
function Start-Child([string]$code, [switch]$Foreign) {   # -Foreign: not part of this process tree (drops the inherited NR_* markers)
    $f = Join-Path $dir ("c" + [guid]::NewGuid().ToString('N') + '.ps1')
    $pre = if ($Foreign) { "Remove-Item Env:NR_SLOT_PID, Env:NR_MEASURE_LOCK_PID -ErrorAction SilentlyContinue`n" } else { '' }
    Set-Content $f "$pre. '$lib'`n$code" -Encoding utf8
    Start-Process powershell -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $f -PassThru -WindowStyle Hidden -RedirectStandardOutput "$f.out" -RedirectStandardError "$f.err"
}
try {
    # 1 free notebook: immediate, no delay
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $own = Enter-NotebookSlot 't1'
    Check 'free notebook: slot taken immediately' ($own -eq $true -and $sw.Elapsed.TotalSeconds -lt 3)
    # 2 re-entrancy
    Check 're-entrant in same process' ((Enter-NotebookSlot 't1b') -eq $false)
    $env:NR_SLOT_PID = "$PID"
    $c = Start-Child "`$r = Enter-NotebookSlot 'child'; Set-Content '$dir/reent.txt' `"`$r`"; if (`$r) { Exit-NotebookSlot }"
    $c.WaitForExit(30000) | Out-Null
    Check 're-entrant in child process (NR_SLOT_PID)' ((Test-Path "$dir/reent.txt") -and (Get-Content "$dir/reent.txt" -Raw).Trim() -eq 'False')
    Remove-Item Env:NR_SLOT_PID
    # 3 second process waits, then runs once released
    $c = Start-Child "`$sw=[Diagnostics.Stopwatch]::StartNew(); `$r = Enter-NotebookSlot 'second' 2; Set-Content '$dir/second.txt' `"`$r `$([int]`$sw.Elapsed.TotalSeconds)`"; Exit-NotebookSlot"
    Start-Sleep -Seconds 5
    Check 'second process still waiting while slot held' (-not $c.HasExited)
    Exit-NotebookSlot
    $c.WaitForExit(30000) | Out-Null
    $res = if (Test-Path "$dir/second.txt") { (Get-Content "$dir/second.txt" -Raw).Trim() } else { '' }
    Check "second process ran after release ($res)" ($res -match '^True \d+$' -and [int]($res -split ' ')[1] -ge 4)
    # 4 measure lock blocks the slot; slot-free waits are bounded by timeout
    $m = Enter-MeasureLock 'test series'
    Check 'measure lock taken' ($m -eq $true)
    $c = Start-Child "try { Enter-NotebookSlot 'blocked' 0.05 | Out-Null; Set-Content '$dir/blk.txt' 'got' } catch { Set-Content '$dir/blk.txt' `$_.Exception.Message }" -Foreign
    $c.WaitForExit(60000) | Out-Null
    Check 'measure lock blocks the slot (timeout path)' ((Get-Content "$dir/blk.txt" -Raw) -match 'timeout')
    # 4b series tree may take the slot: child inheriting NR_MEASURE_LOCK_PID passes
    $c = Start-Child "`$r = Enter-NotebookSlot 'in-series' 0.05; Set-Content '$dir/ser.txt' `"`$r`"; Exit-NotebookSlot"
    $c.WaitForExit(30000) | Out-Null
    Check 'child of the series may take the slot' ((Get-Content "$dir/ser.txt" -Raw).Trim() -eq 'True')
    Exit-MeasureLock
    # 5 measure lock waits for a held slot (timeout)
    Enter-NotebookSlot 't5' | Out-Null
    $c = Start-Child "try { Enter-MeasureLock 'series' 0.05 | Out-Null; Set-Content '$dir/ml.txt' 'got' } catch { Set-Content '$dir/ml.txt' `$_.Exception.Message }" -Foreign
    $c.WaitForExit(60000) | Out-Null
    Check 'Enter-MeasureLock waits for a held slot' ((Get-Content "$dir/ml.txt" -Raw) -match 'timeout')
    Exit-NotebookSlot
    # 6 dead PID cleaned
    [ordered]@{ name = 'ghost'; pid = 999999; process_start = '2020-01-01T00:00:00'; started = '2020-01-01T00:00:00' } | ConvertTo-Json | Set-Content (Get-NotebookSlotPath) -Encoding utf8
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $r = Enter-NotebookSlot 'after-ghost' 1
    Check 'dead holder cleaned up, slot taken' ($r -eq $true -and $sw.Elapsed.TotalSeconds -lt 5)
    Exit-NotebookSlot
    # 7 timeout path with live holder
    $c = Start-Child "Enter-NotebookSlot 'holder' | Out-Null; Start-Sleep -Seconds 20"
    Start-Sleep -Seconds 4
    try { Enter-NotebookSlot 'late' 0.05 | Out-Null; $t = 'got' } catch { $t = $_.Exception.Message }
    Check 'timeout with live holder' ($t -match 'timeout')
    Stop-Process -Id $c.Id -Force
    Check 'killed holder is cleaned' ((Enter-NotebookSlot 'after-kill' 1) -eq $true)
    Exit-NotebookSlot
} finally {
    Remove-Item Env:NR_LOCK_DIR -ErrorAction SilentlyContinue
    Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fail) { Write-Host "$script:fail check(s) FAILED"; exit 1 }
Write-Host 'all checks passed'; exit 0
