# Pass an array of the road-atlas subcommand and its arguments.
param([Parameter(Mandatory = $true)][string[]]$AtlasArgs, [switch]$NoBuild)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
Push-Location $root
try {
    if (-not $NoBuild) {
        & dotnet build src/WhatIf.Planet.Anchors.Experiment -c Release --nologo
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    $tool = Join-Path $root 'artifacts/bin/WhatIf.Planet.Anchors.Experiment/release/WhatIf.Planet.Anchors.Experiment.dll'
    & dotnet $tool road-atlas @AtlasArgs
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
