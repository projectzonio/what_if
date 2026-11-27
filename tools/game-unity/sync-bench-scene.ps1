# Phase B: copies the immutable RG-010 shared package into the game project (read-only source) and verifies scene_hash.
. "$PSScriptRoot/env.ps1"
$assets = Join-Path $script:Project 'Assets'
New-Item -ItemType Directory -Force "$assets/Models/benchmark-playground", "$assets/Resources/scene" | Out-Null
Copy-Item "$script:Root/assets/original/benchmark-playground/benchmark-playground.glb" "$assets/Models/benchmark-playground/" -Force
foreach ($f in 'camera-route.json', 'quality-budget.json', 'scene-manifest.json') { Copy-Item "$script:Root/benchmarks/shared/$f" "$assets/Resources/scene/" -Force }
# check_scene_hash.py expects all four files in one folder: verify a staging copy of exactly the files Unity imports.
$stage = Join-Path $script:Art 'scene-check'
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item "$assets/Models/benchmark-playground/benchmark-playground.glb" $stage -Force
Copy-Item "$assets/Resources/scene/*.json" $stage -Force
python -X utf8 "$script:Root/tools/benchmark-godot/check_scene_hash.py" $stage
exit $LASTEXITCODE
