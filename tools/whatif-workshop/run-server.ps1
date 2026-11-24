# Build and run the localhost Workshop HTTP + WebSocket server (WI-014, protocol v0).
# Binds strictly to 127.0.0.1. Port 0 selects an OS-assigned free loopback port.
param(
    [int]$Port = 5280,
    [string]$StateDir = '',
    [string]$DataDir = '',
    [string]$ModulesFile = '',
    [string]$Configuration = 'Release',
    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$projectPath = Join-Path $repoRoot 'src\WhatIf.Workshop.Server\WhatIf.Workshop.Server.csproj'

if ([string]::IsNullOrWhiteSpace($StateDir)) {
    $StateDir = Join-Path $repoRoot 'artifacts\workshop'
}
elseif (-not [System.IO.Path]::IsPathRooted($StateDir)) {
    $StateDir = [System.IO.Path]::GetFullPath((Join-Path $PWD.ProviderPath $StateDir))
}

if ([string]::IsNullOrWhiteSpace($DataDir)) {
    $DataDir = Join-Path $repoRoot 'data\workshop'
}
elseif (-not [System.IO.Path]::IsPathRooted($DataDir)) {
    $DataDir = [System.IO.Path]::GetFullPath((Join-Path $PWD.ProviderPath $DataDir))
}

if (-not [string]::IsNullOrWhiteSpace($ModulesFile) -and -not [System.IO.Path]::IsPathRooted($ModulesFile)) {
    $ModulesFile = [System.IO.Path]::GetFullPath((Join-Path $PWD.ProviderPath $ModulesFile))
}

if (-not $NoBuild) {
    & dotnet build $projectPath -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

$serverArgs = @(
    'run', '--no-build', '--no-launch-profile', '--project', $projectPath, '-c', $Configuration, '--',
    '--port', "$Port",
    '--state-dir', $StateDir,
    '--data-dir', $DataDir
)
if (-not [string]::IsNullOrWhiteSpace($ModulesFile)) {
    $serverArgs += @('--modules-file', $ModulesFile)
}

& dotnet @serverArgs
exit $LASTEXITCODE
