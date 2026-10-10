# Copies the original placeholder car into the game project.
#  - nr-placeholder-car.glb -> Assets/Models/nr-placeholder-car/ (imported at editor time by glTFast; the .glb is ignored, its .meta is committed)
#  - vehicle.json, handling.default.json, mod.json -> Assets/StreamingAssets/Cars/nr-placeholder-car/ (read at runtime; ignored copy)
# Runs the car validator first so a broken package never reaches Unity.
. "$PSScriptRoot/env.ps1"
$src = Join-Path $script:Root 'assets/original/nr-placeholder-car'
& python -X utf8 (Join-Path $script:Root 'tools/car-asset/validate.py') | Select-Object -Last 2
if ($LASTEXITCODE -ne 0) { throw 'car validation failed' }
$model = Join-Path $script:Project 'Assets/Models/nr-placeholder-car'
$data = Join-Path $script:Project 'Assets/StreamingAssets/Cars/nr-placeholder-car'
New-Item -ItemType Directory -Force $model, $data | Out-Null
Copy-Item (Join-Path $src 'nr-placeholder-car.glb') $model -Force
foreach ($f in 'vehicle.json', 'handling.default.json', 'mod.json') { Copy-Item (Join-Path $src $f) $data -Force }
'synced car model and data'
