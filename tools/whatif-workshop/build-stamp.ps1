# Client source stamp helpers for Workshop QA (WI-073).
# Dot-source this file; has no Unity/env.ps1 lock side-effects.
# PowerShell 5.1 + .NET System.Security.Cryptography.SHA256 only.

function Get-ClientSourceStamp {
    param(
        [Parameter(Mandatory = $true)][string]$Root
    )

    $rootFull = [System.IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $rootPrefixLen = $rootFull.Length + 1

    $specs = @(
        @{ Dir = 'engine-unity/WhatIf/Assets/Scripts'; Filter = '*.cs'; ExcludeObjBin = $false },
        @{ Dir = 'engine-unity/WhatIf/Assets/Editor';  Filter = '*.cs'; ExcludeObjBin = $false },
        @{ Dir = 'engine-unity/WhatIf/Assets';         Filter = '*.asmdef'; ExcludeObjBin = $false },
        @{ Dir = 'src/WhatIf.Workshop';                Filter = '*.cs'; ExcludeObjBin = $true }
    )

    $relSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    foreach ($spec in $specs) {
        $dirPath = Join-Path $rootFull $spec.Dir
        if (-not (Test-Path -LiteralPath $dirPath)) { continue }
        $items = Get-ChildItem -LiteralPath $dirPath -Recurse -File -Filter $spec.Filter
        foreach ($item in $items) {
            $rel = $item.FullName.Substring($rootPrefixLen).Replace('\', '/')
            if ($spec.ExcludeObjBin -and ($rel -match '(^|/)(obj|bin)(/|$)')) { continue }
            [void]$relSet.Add($rel)
        }
    }

    $sortedRels = [System.Linq.Enumerable]::ToArray($relSet)
    [System.Array]::Sort($sortedRels, [System.StringComparer]::Ordinal)

    $files = [ordered]@{}
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $manifestBuilder = New-Object System.Text.StringBuilder
    try {
        foreach ($rel in $sortedRels) {
            $fullPath = Join-Path $rootFull ($rel.Replace('/', '\'))
            $stream = [System.IO.File]::OpenRead($fullPath)
            try {
                $hashBytes = $sha.ComputeHash($stream)
            } finally {
                $stream.Dispose()
            }
            $fileHash = [System.BitConverter]::ToString($hashBytes).Replace('-', '').ToLowerInvariant()
            $files[$rel] = $fileHash
            [void]$manifestBuilder.Append($rel).Append("`n").Append($fileHash).Append("`n")
        }
        $manifestBytes = [System.Text.Encoding]::UTF8.GetBytes($manifestBuilder.ToString())
        $overallBytes = $sha.ComputeHash($manifestBytes)
        $stamp = [System.BitConverter]::ToString($overallBytes).Replace('-', '').ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }

    return [pscustomobject]@{
        stamp     = $stamp
        files     = $files
        fileCount = $sortedRels.Length
    }
}

function Write-ClientBuildStamp {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][string]$BuildDir
    )

    $src = Get-ClientSourceStamp -Root $Root
    $gitHead = ''
    try {
        $headOut = & git -C $Root rev-parse HEAD 2>$null
        if ($LASTEXITCODE -eq 0 -and $headOut) {
            $gitHead = "$headOut".Trim()
        }
    } catch {}

    $builtUtc = (Get-Date).ToUniversalTime().ToString('o')
    $doc = [ordered]@{
        schema    = 'wi073-build-stamp-1'
        stamp     = $src.stamp
        gitHead   = $gitHead
        builtUtc  = $builtUtc
        fileCount = $src.fileCount
        files     = $src.files
    }

    if (-not (Test-Path -LiteralPath $BuildDir)) {
        New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null
    }
    $stampPath = Join-Path $BuildDir 'whatif-build-stamp.json'
    $json = $doc | ConvertTo-Json -Depth 4
    [System.IO.File]::WriteAllText($stampPath, $json, [System.Text.UTF8Encoding]::new($false))
    return [pscustomobject]@{
        stampPath = $stampPath
        stamp     = $src.stamp
        gitHead   = $gitHead
        builtUtc  = $builtUtc
        fileCount = $src.fileCount
    }
}

function Test-ClientBuildStamp {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][string]$BuildDir
    )

    $stampPath = Join-Path $BuildDir 'whatif-build-stamp.json'
    $current = Get-ClientSourceStamp -Root $Root

    if (-not (Test-Path -LiteralPath $stampPath)) {
        return [pscustomobject]@{
            status        = 'missing'
            stampPath     = $stampPath
            expectedStamp = $current.stamp
            actualStamp   = $null
            builtUtc      = $null
            gitHead       = $null
            changedFiles  = @()
            totalChanged  = 0
        }
    }

    $doc = $null
    try {
        $raw = [System.IO.File]::ReadAllText($stampPath, [System.Text.Encoding]::UTF8)
        $doc = $raw | ConvertFrom-Json
    } catch {
        $doc = $null
    }

    $actualStamp = if ($null -ne $doc -and $doc.PSObject.Properties.Name -contains 'stamp') { [string]$doc.stamp } else { $null }
    $builtUtc = if ($null -ne $doc -and $doc.PSObject.Properties.Name -contains 'builtUtc') { [string]$doc.builtUtc } else { $null }
    $gitHead = if ($null -ne $doc -and $doc.PSObject.Properties.Name -contains 'gitHead') { [string]$doc.gitHead } else { $null }

    if ([string]::IsNullOrEmpty($actualStamp)) {
        return [pscustomobject]@{
            status        = 'missing'
            stampPath     = $stampPath
            expectedStamp = $current.stamp
            actualStamp   = $null
            builtUtc      = $builtUtc
            gitHead       = $gitHead
            changedFiles  = @()
            totalChanged  = 0
        }
    }

    if ($actualStamp -eq $current.stamp) {
        return [pscustomobject]@{
            status        = 'ok'
            stampPath     = $stampPath
            expectedStamp = $current.stamp
            actualStamp   = $actualStamp
            builtUtc      = $builtUtc
            gitHead       = $gitHead
            changedFiles  = @()
            totalChanged  = 0
        }
    }

    $oldFiles = @{}
    if ($doc.PSObject.Properties.Name -contains 'files' -and $null -ne $doc.files) {
        foreach ($prop in $doc.files.PSObject.Properties) {
            $oldFiles[$prop.Name] = [string]$prop.Value
        }
    }
    $newFiles = $current.files

    $allKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    foreach ($k in $oldFiles.Keys) { [void]$allKeys.Add($k) }
    foreach ($k in $newFiles.Keys) { [void]$allKeys.Add($k) }
    $sortedKeys = [System.Linq.Enumerable]::ToArray($allKeys)
    [System.Array]::Sort($sortedKeys, [System.StringComparer]::Ordinal)

    $changed = New-Object 'System.Collections.Generic.List[string]'
    foreach ($k in $sortedKeys) {
        $inOld = $oldFiles.Contains($k)
        $inNew = $newFiles.Contains($k)
        if (-not $inOld -or -not $inNew -or ($oldFiles[$k] -ne $newFiles[$k])) {
            [void]$changed.Add($k)
        }
    }

    $first5 = @($changed | Select-Object -First 5)
    return [pscustomobject]@{
        status        = 'stale'
        stampPath     = $stampPath
        expectedStamp = $current.stamp
        actualStamp   = $actualStamp
        builtUtc      = $builtUtc
        gitHead       = $gitHead
        changedFiles  = $first5
        totalChanged  = $changed.Count
    }
}

function Format-ClientBuildStampMessage {
    param(
        [Parameter(Mandatory = $true)]$Result
    )

    $rebuildCmd = 'powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/build-client.ps1'
    if ($Result.status -eq 'missing') {
        return "INVALID RUN: client build stamp missing ($($Result.stampPath)). Rebuild with: $rebuildCmd"
    }
    $list = if ($Result.changedFiles.Count -gt 0) { $Result.changedFiles -join ', ' } else { '(unknown files)' }
    $more = if ($Result.totalChanged -gt $Result.changedFiles.Count) { " (+$($Result.totalChanged - $Result.changedFiles.Count) more)" } else { '' }
    return "INVALID RUN: client build is stale (built $($Result.actualStamp), current $($Result.expectedStamp)). Changed ($($Result.totalChanged)): $list$more. Rebuild with: $rebuildCmd"
}
