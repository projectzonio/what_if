# Shared by the sync-* and build-player scripts (RG-134). Dot-source: . "$PSScriptRoot/../game-unity/sync-common.ps1"
# Copy-IfChanged: copies a file into the Unity project only when the SHA-256 differs, so Unity does not reimport an unchanged DLL / model.
# Get-BuildInputKey / Test-BuildSkip / Save-BuildKey: skip a player build whose inputs (working tree, not HEAD) are unchanged.

function Copy-IfChanged {
    param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Destination)
    $name = [IO.Path]::GetFileName($Source)
    $dstFile = if (Test-Path $Destination -PathType Container) { Join-Path $Destination $name } else { $Destination }
    $h = (Get-FileHash $Source -Algorithm SHA256).Hash.ToLower()
    if ((Test-Path $dstFile) -and (Get-FileHash $dstFile -Algorithm SHA256).Hash.ToLower() -eq $h) {
        "unchanged $name sha256=$h"
        return
    }
    Copy-Item $Source $dstFile -Force
    "synced $name sha256=$h"
}

function Get-BuildInputKey {
    # Key = SHA-256 over: Unity version, the script arguments, and path + content hash of every file under Assets, ProjectSettings and Packages
    # (Assets also holds the synced DLLs, the car / model files and the surface map). Library, Temp and Logs are not inputs.
    param([Parameter(Mandatory)][string]$Project, [Parameter(Mandatory)][string]$UnityVersion, [string]$Arguments = '')
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("unity=$UnityVersion"); [void]$sb.AppendLine("args=$Arguments")
    foreach ($top in 'Assets', 'ProjectSettings', 'Packages') {
        $root = Join-Path $Project $top
        if (-not (Test-Path $root)) { continue }
        foreach ($f in (Get-ChildItem $root -Recurse -File | Sort-Object { $_.FullName.Substring($Project.Length).Replace('\', '/') })) {
            $rel = $f.FullName.Substring($Project.Length).Replace('\', '/')
            [void]$sb.AppendLine("$rel $((Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLower())")
        }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($sb.ToString())) | ForEach-Object { $_.ToString('x2') })
}

function Test-BuildSkip {
    # True (and prints the skip line) when <BuildOut>/build-key.json holds the same key and the exe exists.
    param([Parameter(Mandatory)][string]$BuildOut, [Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Key)
    $keyFile = Join-Path $BuildOut 'build-key.json'
    if (-not (Test-Path $Exe) -or -not (Test-Path $keyFile)) { return $false }
    try { $old = (Get-Content $keyFile -Raw | ConvertFrom-Json).key } catch { return $false }
    if ($old -ne $Key) { return $false }
    Write-Host "build skipped: input key unchanged ($Key)"
    return $true
}

function Save-BuildKey {
    param([Parameter(Mandatory)][string]$BuildOut, [Parameter(Mandatory)][string]$Key)
    @{ key = $Key; written = (Get-Date).ToString('o') } | ConvertTo-Json | Set-Content (Join-Path $BuildOut 'build-key.json') -Encoding ascii
}
