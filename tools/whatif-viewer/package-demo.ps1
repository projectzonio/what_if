param(
    [Parameter(Mandatory)][string]$Build,
    [Parameter(Mandatory)][string]$Bundle,
    [Parameter(Mandatory)][string]$ThirdParty,
    [Parameter(Mandatory)][string]$Seasonal,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$Build = (Resolve-Path -LiteralPath $Build).Path
$Bundle = (Resolve-Path -LiteralPath $Bundle).Path
$ThirdParty = (Resolve-Path -LiteralPath $ThirdParty).Path
$Seasonal = (Resolve-Path -LiteralPath $Seasonal).Path
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Choose a new output directory: $Output" }
New-Item -ItemType Directory -Path $Output | Out-Null

foreach ($entry in @('NightRacerKn5.exe', 'UnityCrashHandler64.exe', 'UnityPlayer.dll', 'D3D12', 'MonoBleedingEdge')) {
    Copy-Item -LiteralPath (Join-Path $Build $entry) -Destination $Output -Recurse
}
$data = Join-Path $Output 'NightRacerKn5_Data'
New-Item -ItemType Directory -Path $data | Out-Null
Get-ChildItem -LiteralPath (Join-Path $Build 'NightRacerKn5_Data') |
    Where-Object Name -ne 'StreamingAssets' |
    Copy-Item -Destination $data -Recurse
$streaming = Join-Path $data 'StreamingAssets'
$cars = Join-Path $streaming 'Cars'
$plugins = Join-Path $Output 'Plugins/Physics'
$presets = Join-Path $Output 'presets'
New-Item -ItemType Directory -Path @($cars, $plugins, $presets) -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $Build 'NightRacerKn5_Data/StreamingAssets/Cars/nr-placeholder-car') -Destination $cars -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../../assets/original/nr-placeholder-car/PROVENANCE.json') -Destination (Join-Path $cars 'nr-placeholder-car')
Copy-Item -LiteralPath (Join-Path $Build 'NightRacerKn5_Data/StreamingAssets/Settings') -Destination $streaming -Recurse
Copy-Item -LiteralPath (Join-Path $Build 'Plugins/Physics/arcade-u2') -Destination $plugins -Recurse
Copy-Item -LiteralPath $Bundle -Destination (Join-Path $Output 'RoadMapBundle') -Recurse
if (-not (Get-ChildItem -LiteralPath (Join-Path $Output 'RoadMapBundle') -File -Recurse | Select-Object -First 1)) {
    throw 'Empty road map bundle'
}

$materialIds = @(
    'ambientcg-asphalt033', 'ambientcg-grass001', 'ambientcg-rock063', 'polyhaven-forest_ground_05',
    'polyhaven-gravel_floor_04', 'polyhaven-plastered_wall_02', 'polyhaven-brick_wall_006',
    'polyhaven-clay_roof_tiles_02', 'polyhaven-patterned_slate_tiles', 'polyhaven-concrete_layers_02'
)
$vegetationIds = @(
    'polyhaven-fir_tree_01', 'polyhaven-fir_sapling', 'polyhaven-tree_small_02', 'polyhaven-jacaranda_tree',
    'polyhaven-shrub_03', 'polyhaven-shrub_sorrel_01', 'polyhaven-fern_02', 'polyhaven-grass_medium_02'
)
$meadowSource = Join-Path $Seasonal 'meadow_grass'
$meadow = Join-Path $Output 'Content/Seasonal/meadow_grass'
New-Item -ItemType Directory -Path $meadow -Force | Out-Null
$runtimeManifest = Join-Path $meadowSource 'meadow_grass.json'
$runtimeData = Get-Content -LiteralPath $runtimeManifest -Raw | ConvertFrom-Json
Copy-Item -LiteralPath $runtimeManifest -Destination $meadow
foreach ($file in $runtimeData.files.PSObject.Properties) {
    $path = Join-Path $meadowSource $file.Name
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.Value.sha256) {
        throw "Meadow grass payload differs from its runtime manifest: $path"
    }
    Copy-Item -LiteralPath $path -Destination $meadow
}
$rig = Join-Path $PSScriptRoot '../../assets/original/whatif-vegetation-rig'
Copy-Item -LiteralPath (Join-Path $rig 'PROVENANCE.json') -Destination $meadow
Copy-Item -LiteralPath (Join-Path $rig 'seasonal_manifests/meadow_grass.json') -Destination (Join-Path $meadow 'source-manifest.json')

$derivativeSourceIds = @($runtimeData.sources.PSObject.Properties.Value | Sort-Object -Unique)
foreach ($id in ($materialIds + $vegetationIds + $derivativeSourceIds | Sort-Object -Unique)) {
    $source = Join-Path $ThirdParty $id
    $manifest = Get-Content -LiteralPath (Join-Path $source 'manifest.json') -Raw | ConvertFrom-Json
    if ($manifest.licence.id -ne 'CC0-1.0') { throw "CC0 licence missing in manifest for $id" }
    $dest = Join-Path $Output "Content/CC0/$id"
    $files = Join-Path $dest 'files'
    New-Item -ItemType Directory -Path $files -Force | Out-Null
    foreach ($entry in @('manifest.json', 'evidence')) {
        Copy-Item -LiteralPath (Join-Path $source $entry) -Destination $dest -Recurse
    }
    if ($id -in $materialIds) {
        $sourceFiles = Join-Path $source 'files'
        if (-not (Test-Path -LiteralPath (Join-Path $sourceFiles 'albedo_2k.png'))) {
            throw "Runtime material payload missing for $id"
        }
        Get-ChildItem -LiteralPath $sourceFiles -File -Filter '*_2k.png' | Copy-Item -Destination $files
    } elseif ($id -in $vegetationIds) {
        Copy-Item -LiteralPath (Join-Path $source 'files/derivatives') -Destination $files -Recurse
    }
}

foreach ($entry in @('demo.ps1', 'Start-Demo.cmd', 'README-demo.md')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $entry) -Destination $Output
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'presets/planet-demo.json') -Destination $presets
$contents = @(Get-ChildItem -LiteralPath $Output -Recurse -Force | Sort-Object FullName)
$unexpected = $contents | Where-Object { $_.Extension -eq '.kn5' -or $_.Name -eq '.git' -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) }
if ($unexpected) { throw ('Unexpected package entry: ' + ($unexpected.FullName -join ', ')) }
$files = @($contents | Where-Object { -not $_.PSIsContainer })
$files | ForEach-Object {
    [pscustomobject]@{
        path = $_.FullName.Substring($Output.TrimEnd('\').Length + 1).Replace('\', '/')
        bytes = $_.Length
        sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
    }
} | Export-Csv -LiteralPath (Join-Path $Output 'manifest.csv') -NoTypeInformation -Encoding UTF8
"Packaged $($files.Count) files ($((($files | Measure-Object Length -Sum).Sum)) bytes) in $Output"
