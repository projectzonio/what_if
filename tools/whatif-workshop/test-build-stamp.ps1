# Hermetic tests for tools/whatif-workshop/build-stamp.ps1 and run-lab.ps1 stamp gate (WI-073).
# Uses a synthetic tree in artifacts/tmp/test-build-stamp (no Unity required).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/test-build-stamp.ps1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $PSScriptRoot 'build-stamp.ps1')
$runLab = Join-Path $PSScriptRoot 'run-lab.ps1'

$tmpRoot = Join-Path $repoRoot 'artifacts\tmp\test-build-stamp'
if (Test-Path -LiteralPath $tmpRoot) { Remove-Item -Recurse -Force -LiteralPath $tmpRoot }
New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null

$script:passed = 0
$script:failed = 0

function Assert-True([bool]$Cond, [string]$Msg) {
    if ($Cond) { $script:passed++; Write-Host "  PASS: $Msg" }
    else { $script:failed++; Write-Host "  FAIL: $Msg" -ForegroundColor Red }
}

Write-Host '=== WI-073 build-stamp tests ==='

$fakeRepo = Join-Path $tmpRoot 'repo'
$fakeBuild = Join-Path $tmpRoot 'external-build'
$scriptsDir = Join-Path $fakeRepo 'engine-unity\WhatIf\Assets\Scripts\Workshop'
$editorDir = Join-Path $fakeRepo 'engine-unity\WhatIf\Assets\Editor'
$scenesDir = Join-Path $fakeRepo 'engine-unity\WhatIf\Assets\Scenes'
$workshopSrc = Join-Path $fakeRepo 'src\WhatIf.Workshop'
$dataDir = Join-Path $fakeRepo 'data\workshop'

New-Item -ItemType Directory -Force -Path $fakeBuild, $scriptsDir, $editorDir, $scenesDir, $workshopSrc, $dataDir | Out-Null

$hudCs = Join-Path $scriptsDir 'WorkshopHud.cs'
$edCs = Join-Path $editorDir 'WorkshopBuilder.cs'
$asmdef = Join-Path $scriptsDir 'WhatIf.Workshop.Unity.asmdef'
$coreCs = Join-Path $workshopSrc 'Clock.cs'
$sceneFile = Join-Path $scenesDir 'Workshop.unity'
$metaFile = Join-Path $scriptsDir 'WorkshopHud.cs.meta'
$fakeExe = Join-Path $fakeBuild 'WhatIfWorkshop.exe'

'public class WorkshopHud {}' | Set-Content -Encoding utf8 $hudCs
'public class WorkshopBuilder {}' | Set-Content -Encoding utf8 $edCs
'{ "name": "WhatIf.Workshop.Unity" }' | Set-Content -Encoding utf8 $asmdef
'public class Clock {}' | Set-Content -Encoding utf8 $coreCs
'scene v1' | Set-Content -Encoding utf8 $sceneFile
'guid: 1234' | Set-Content -Encoding utf8 $metaFile
'{}' | Set-Content -Encoding utf8 (Join-Path $dataDir 'modules.reality1.v0.json')
'fake-exe' | Set-Content -Encoding utf8 $fakeExe

# 1. Deterministic hash (two runs match)
$s1 = Get-ClientSourceStamp -Root $fakeRepo
$s2 = Get-ClientSourceStamp -Root $fakeRepo
Assert-True ($s1.stamp -eq $s2.stamp -and $s1.stamp.Length -eq 64) "Get-ClientSourceStamp is deterministic SHA-256 ($($s1.stamp.Substring(0, 12))...)"
Assert-True ($s1.fileCount -eq 4) "Get-ClientSourceStamp includes 4 source/asmdef files (got $($s1.fileCount))"

# 2. Missing JSON -> missing
$m0 = Test-ClientBuildStamp -Root $fakeRepo -BuildDir $fakeBuild
Assert-True ($m0.status -eq 'missing') "missing whatif-build-stamp.json -> status=missing (got $($m0.status))"

# 3. Write stamp -> ok
$written = Write-ClientBuildStamp -Root $fakeRepo -BuildDir $fakeBuild
Assert-True (Test-Path -LiteralPath $written.stampPath) 'Write-ClientBuildStamp creates whatif-build-stamp.json'
$m1 = Test-ClientBuildStamp -Root $fakeRepo -BuildDir $fakeBuild
Assert-True ($m1.status -eq 'ok' -and $m1.changedFiles.Count -eq 0) "matching sources -> status=ok"

# 4. Workshop.unity and .meta changes -> still ok
'scene v2 rewritten by unity' | Set-Content -Encoding utf8 $sceneFile
'guid: 5678' | Set-Content -Encoding utf8 $metaFile
$mScene = Test-ClientBuildStamp -Root $fakeRepo -BuildDir $fakeBuild
Assert-True ($mScene.status -eq 'ok') "Workshop.unity and .meta changes do not invalidate stamp (status=$($mScene.status))"

# 5. Modify .cs -> stale + filename
'public class WorkshopHud { /* edited */ }' | Set-Content -Encoding utf8 $hudCs
$mEdit = Test-ClientBuildStamp -Root $fakeRepo -BuildDir $fakeBuild
$editMsg = Format-ClientBuildStampMessage $mEdit
Assert-True ($mEdit.status -eq 'stale') "modified .cs -> status=stale (got $($mEdit.status))"
Assert-True (($mEdit.changedFiles -join ',') -match 'WorkshopHud\.cs') "modified .cs -> changedFiles contains WorkshopHud.cs"
Assert-True ($editMsg -match 'WorkshopHud\.cs' -and $editMsg -match 'build-client\.ps1') "formatted error names WorkshopHud.cs and build-client.ps1"

# 6. run-lab.ps1 -DryRun with external -Exe and stale build -> exit 3; -AllowStaleBuild -> exit 0
$dryStaleOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -Mode reality1 -Upstream none -RepoRoot $fakeRepo -Exe $fakeExe 2>&1 | Out-String
$dryStaleCode = $LASTEXITCODE
Assert-True ($dryStaleCode -eq 3) "run-lab -DryRun on stale external -Exe exits 3 (got $dryStaleCode)"
Assert-True ($dryStaleOut -match 'INVALID RUN' -and $dryStaleOut -match 'WorkshopHud\.cs' -and $dryStaleOut -match 'build-client\.ps1') 'run-lab -DryRun stale output prints INVALID RUN, WorkshopHud.cs and build-client.ps1'

$dryAllowOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -Mode reality1 -Upstream none -RepoRoot $fakeRepo -Exe $fakeExe -AllowStaleBuild 2>&1 | Out-String
$dryAllowCode = $LASTEXITCODE
Assert-True ($dryAllowCode -eq 0 -and $dryAllowOut -match 'stale-allowed') "run-lab -DryRun -AllowStaleBuild exits 0 with stale-allowed"

# Revert WorkshopHud.cs -> ok again
'public class WorkshopHud {}' | Set-Content -Encoding utf8 $hudCs
$dryOkOut = & powershell -NoProfile -ExecutionPolicy Bypass -File $runLab -DryRun -Mode reality1 -Upstream none -RepoRoot $fakeRepo -Exe $fakeExe 2>&1 | Out-String
$dryOkCode = $LASTEXITCODE
Assert-True ($dryOkCode -eq 0 -and $dryOkOut -match 'BuildStamp:.*ok') "run-lab -DryRun after revert exits 0 with BuildStamp ok"

# 7. New .cs -> stale
$newCs = Join-Path $scriptsDir 'NewHelper.cs'
'public class NewHelper {}' | Set-Content -Encoding utf8 $newCs
$mNew = Test-ClientBuildStamp -Root $fakeRepo -BuildDir $fakeBuild
Assert-True ($mNew.status -eq 'stale' -and (($mNew.changedFiles -join ',') -match 'NewHelper\.cs')) "new .cs -> status=stale with NewHelper.cs"
Remove-Item -Force $newCs

# 8. Deleted .cs -> stale
Remove-Item -Force $coreCs
$mDel = Test-ClientBuildStamp -Root $fakeRepo -BuildDir $fakeBuild
Assert-True ($mDel.status -eq 'stale' -and (($mDel.changedFiles -join ',') -match 'Clock\.cs')) "deleted .cs -> status=stale with Clock.cs"

Write-Host "Summary: $script:passed passed, $script:failed failed."
if ($script:failed -gt 0) { exit 1 }
exit 0
