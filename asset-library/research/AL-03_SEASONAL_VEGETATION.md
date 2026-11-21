# AL-03 seasonal vegetation handoff

RG-203 brought the RG-198 botanical source records, the RG-199 rig recipes, the RG-200 seasonal PBR inventory, and the RG-201 phenology code into What If. The [NightRacer seasonal vegetation wiki](https://github.com/projectzonio/race_game/blob/3bc85aecc90b4ba6209242cf31b2301935dce815/wiki/concept/procedural-seasonal-vegetation.md) describes the upstream pipeline.

## Registry decisions

- Four Poly Haven 1K botanical reference map records contain six original JPG/PNG files. The retained diffuse maps and available alpha/opacity maps are standalone inputs with item-specific URLs, the exact variant, measured dimensions, and per-file SHA-256. See the [approved registry](../registry/assets.json).
- Sixteen texture sets have RG-198 technical QA flags. The [candidate list](../candidates/candidates.json) preserves their exact checks and upstream dispositions. This includes the sparse `Foliage007` cutout and the gamma-encoded normals of `winter_leaves` and `withered_grass`.
- Four glTF variants are candidates because their original glTF JSON refers to two normal/ARM or normal/roughness textures per model that are absent from the retained RG-198 payload and manifest. Their hashed diffuse and alpha/opacity maps are approved under distinct `-source-maps` IDs. The candidates give the exact missing filenames.
- The generated RG-200 packs are tracked as one collection pending review. They depend on flagged sources and the original rig, whose provenance records a personal-use context. The handoff does not contain a CC0-1.0 dedication covering the original contributions to the generated packs. [RG-198 review](https://github.com/projectzonio/race_game/blob/3bc85aecc90b4ba6209242cf31b2301935dce815/agent_pool/shared/reviews/RG-198.md) · [RG-199 rig provenance](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/PROVENANCE.json)

## Pack metadata and recipes

- [Rig recipes](AL-03_RIG_RECIPES.md) preserve the original provenance, four Geometry Nodes presets, and five species manifests. Each manifest lists its RG-198 source IDs and records its preset, seed, growth stages, polygon budgets, atlas layout, and tints. Source manifest IDs identify the inputs considered by the baker, including botanical reference maps.
- [PBR inventory](AL-03_PBR_CHECKSUMS.md) covers 25 packs and 150 PNGs at 2048 × 2048. The species are `berry_shrub`, `cherry_blossom`, `meadow_grass`, `oak_deciduous`, and `pine_conifer`. Each has `bare`, `buds`, `blossoms`, `fruits`, and `autumn` samples of the cyclic season. The local PNGs in `D:/workspace/race_game/artifacts/rg200/pbr_packs/` matched the RG-200 handoff worktree by SHA-256.
- The standalone output is an atlas per map. Albedo RGB uses sRGB and its alpha is linear coverage. `normal.png` is a linear camera-space OpenGL +Y bake. Roughness, ambient occlusion, opacity, and scattering are linear grayscale. The normal is shared across the five seasons for a given species. [RG-200 baker](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/tools/assets/build_seasonal_vegetation.py#L314) · [Normal bake](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/tools/assets/blender/bake_seasonal_veg.py#L144)

To reproduce the pack output, use the RG-200 revision `018665b1e18d2d50d6ef5da71d13709f39914383` with the RG-198 source files and the Blender 5.2.2 LTS CPU setup recorded upstream. Run `python -X utf8 tools/assets/build_seasonal_vegetation.py --all` from that checkout. The `--verify` mode checks the runtime output and skips standalone PBR generation. Compare the resulting pack files with the SHA-256 inventory. [RG-200 review](https://github.com/projectzonio/race_game/blob/3bc85aecc90b4ba6209242cf31b2301935dce815/agent_pool/shared/reviews/RG-200.md)

## Phenology and runtime lineage

[PlanetPhenology](../../src/WhatIf.Planet.Surface/PlanetPhenology.cs) and its [nine checks](../../tests/WhatIf.Planet.Surface.Tests/PlanetPhenologyTests.cs) are a verbatim RG-201 port. The surface test runner calls these checks during `scripts/check.ps1`. The pure C# model returns continuous season, growth and snow factors. [RG-201 source](https://github.com/projectzonio/race_game/blob/b6a60a0b128fcd3a0717adaefe689d16bbb4b881/src/WhatIf.Planet.Surface/PlanetPhenology.cs)

RG-202 uses the shared phenology in NightRacer and samples the synchronized runtime atlas/masks. Its final tree and shrub rendering uses the seven RG-193 Poly Haven species. Its seasonal meadow grass uses the RG-200 `meadow_grass` runtime bake, which shares a recipe and atlas inputs with the standalone meadow packs inventoried here. Other RG-200 standalone species are available as research metadata. What If Unity import testing is pending. [RG-202 runtime](https://github.com/projectzonio/race_game/blob/84e369c1979901f398c8dfbba794db87accb6fe3/engine-unity/NightRacer/Assets/Scripts/Planet/PlanetVegetationSeasonal.cs) · [RG-202 acceptance](https://github.com/projectzonio/race_game/blob/3bc85aecc90b4ba6209242cf31b2301935dce815/agent_pool/shared/reviews/RG-202.md)

## Registry validation

AL-07's default `validate-registry` applies the schema for a single asset to the registry document. The default command reports the same schema errors for the pre-export registry at `cd374a2` and for this export. Use its `--schema` option with a registry schema that applies the unchanged `asset.schema.json` to each item. Run from the What If root.

```powershell
$env:PYTHONPATH = 'asset-library/tooling'
$schema = 'artifacts/tmp/al-03-registry.schema.json'
New-Item -ItemType Directory -Force (Split-Path $schema) | Out-Null
@'
import json
import sys
from pathlib import Path

asset_schema = json.loads(Path("asset-library/schemas/asset.schema.json").read_text(encoding="utf-8"))
registry_schema = {
    "$schema": asset_schema["$schema"],
    "type": "object",
    "required": ["schema_version", "updated_at", "assets"],
    "properties": {
        "$schema": {"type": "string"},
        "schema_version": {"const": "1.0.0"},
        "updated_at": {"type": "string", "format": "date-time"},
        "assets": {"type": "array", "items": asset_schema},
    },
    "additionalProperties": False,
}
Path(sys.argv[1]).write_text(json.dumps(registry_schema), encoding="utf-8")
'@ | python -X utf8 - $schema
python -X utf8 -m assetlib validate-registry --schema $schema
```

The validation result for AL-03 is `asset_count: 4`, with zero errors and zero incomplete records. The validator's default schema selection remains open for AL-07.
