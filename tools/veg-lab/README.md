# Vegetation lab (RG-230)

1 x 1 km window of the planet whose vegetation is the layout of `lab.json`, rendered by the planet's own classes (wiki `wiki/concept/veg-lab.md`, review `.planning/race-game/docs/veg-lab-review.md`).

| file | what |
|---|---|
| `lab.json` | schema `nightracer.veg-lab.v1`: anchor (fixed dir, or search from a spawn), size, road strip, species indices (RG-231 `artifacts/veg-lab/species/index.json`), per-species overrides, zones (`scatter` / `arboretum` / `meadow`), poses, bench settings |
| `run-lab.ps1` | `-Mode bench|agent|manual [-Preset max|low] [-Stamp s] [-Extra '...']` -> `artifacts/veg-lab/runs/<stamp>/`; start it non-blocking (`run_in_background`) |
| `make-test-species.py` | copies a species derivatives dir under a new id (optional foliage tint, Pillow: run without `-I`) and updates `index.json`; `--remove <id>` undoes it |

Live loop (agent mode): edit a species directory or `lab.json` -> `python -X utf8 -I tools/agent-port/nr.py --report-dir artifacts/veg-lab/runs/<stamp> veg.reload` -> `veg.pose <name>` -> `shot <name> <pose> --size 1920x1080` -> `veg.stats`.
Commands: `veg.reload`, `veg.layer`, `veg.config`, `veg.quality`, `veg.density`, `veg.dist`, `veg.only`, `veg.pose`, `veg.stats` (`nr.py ... help`).

Bench: every pose x configurations `all, no_leaves, no_grass, no_shadows, impostors_only, nothing` (warm 0.8 s, hold 4 s) + one species at a time at `forest_off`; ~215 s at 1080p exclusive. CSV columns: frame/GPU/CPU-main P50/P95, veg calls/instances/tris, grass, planet totals, overdraw estimate (leaf rasterised / covered, bark, impostor; x screen area), calls/tris per layer.
