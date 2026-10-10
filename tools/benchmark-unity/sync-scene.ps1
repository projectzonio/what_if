# Copies the immutable RG-010 shared package into the Unity project (read-only source) and verifies scene_hash.
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$proj = "$root/engine-unity/BenchmarkPlayer/Assets"
Copy-Item "$root/assets/original/benchmark-playground/benchmark-playground.glb" "$proj/Scene/" -Force
foreach ($f in 'camera-route.json', 'quality-budget.json', 'scene-manifest.json') { Copy-Item "$root/benchmarks/shared/$f" "$proj/Resources/scene/" -Force }
# check_scene_hash.py expects all four files in one folder: verify against a temp staging copy so the glb is the one Unity imports.
$stage = "$root/artifacts/rg011/scene-check"
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item "$proj/Scene/benchmark-playground.glb" $stage -Force
Copy-Item "$proj/Resources/scene/*.json" $stage -Force
python -X utf8 "$root/tools/benchmark-godot/check_scene_hash.py" $stage
exit $LASTEXITCODE
