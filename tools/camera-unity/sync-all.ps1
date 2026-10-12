# Copies everything the game assembly needs before Unity can compile it (all git-ignored; copied from the tools/game-unity sync scripts, not edited there):
#  - NightRacer.Physics.Sdk.dll and NightRacer.Kn5.dll (Assets/Scripts/Kn5 compiles in the same assembly, RG-041)
#  - the RG-022 plugin host (NightRacer.Physics.PluginManifest.dll, NightRacer.Physics.PluginHost.dll); physics plugins are NOT compiled in any more,
#    build-player.ps1 installs them next to the player (tools/game-unity/package-plugins.ps1)
#  - the placeholder car (glb + data), after the car validator
# Only .meta files with fixed GUIDs of these DLLs are committed; the .dll files are forbidden by the hygiene rules.
. "$PSScriptRoot/env.ps1"
$dst = Join-Path $script:Project 'Assets/Plugins'
New-Item -ItemType Directory -Force $dst | Out-Null
# RG-022: remove stale compile-time plugin copies of older builds (git-ignored), so two identities of one plugin assembly never coexist in a player
Get-ChildItem $dst -Filter 'NightRacer.Physics.Plugins.*' -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item $_.FullName -Force; "removed stale $($_.Name)" }
foreach ($item in @(@('NightRacer.Physics.Sdk', 'sdk'), @('NightRacer.Kn5', 'kn5'), @('NightRacer.Physics.PluginManifest', 'sdk'), @('NightRacer.Physics.PluginHost', 'sdk'))) {
    $name = $item[0]; $out = Join-Path $script:Art $item[1]
    & dotnet build (Join-Path $script:Root "src/$name/$name.csproj") -c Release -o $out --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $name ($LASTEXITCODE)" }
    Copy-Item (Join-Path $out "$name.dll") $dst -Force
    $h = (Get-FileHash (Join-Path $dst "$name.dll") -Algorithm SHA256).Hash.ToLower()
    "synced $name.dll sha256=$h"
}
$src = Join-Path $script:Root 'assets/original/nr-placeholder-car'
& python -X utf8 (Join-Path $script:Root 'tools/car-asset/validate.py') | Select-Object -Last 2
if ($LASTEXITCODE -ne 0) { throw 'car validation failed' }
$model = Join-Path $script:Project 'Assets/Models/nr-placeholder-car'
$data = Join-Path $script:Project 'Assets/StreamingAssets/Cars/nr-placeholder-car'
New-Item -ItemType Directory -Force $model, $data | Out-Null
Copy-Item (Join-Path $src 'nr-placeholder-car.glb') $model -Force
foreach ($f in 'vehicle.json', 'handling.default.json', 'mod.json') { Copy-Item (Join-Path $src $f) $data -Force }
'synced car model and data'
