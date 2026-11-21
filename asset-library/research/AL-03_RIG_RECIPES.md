# AL-03 Blender rig recipes

These JSON blocks preserve the RG-199 rig provenance and presets and the RG-200 species manifests. Paths and SHA-256 values refer to the files at the pinned NightRacer revision. See the [seasonal vegetation handoff](AL-03_SEASONAL_VEGETATION.md) for lineage and release status.

## PROVENANCE.json

SHA-256 `01cc0f578fa7a217107e646d590975267dd1c0f2f40e51bd78b24abf8818cdaa`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/PROVENANCE.json).

```json
{
  "schema_version": 1,
  "asset_id": "whatif-vegetation-rig",
  "title": "What If original procedural seasonal vegetation Geometry Nodes rig (RG-199)",
  "author": "Agent claude for the NightRacer owner, ticket RG-199",
  "origin": "original",
  "created_on": "2026-11-18",
  "generator": "tools/assets/blender/procedural_veg_rig.py",
  "tools": [
    "Blender 5.2.2 LTS (bpy Geometry Nodes & Cycles)",
    "Python 3.13.3",
    "tools/assets/blender/procedural_veg_rig.py"
  ],
  "source_files": [
    "presets/deciduous_tree.json",
    "presets/conifer_tree.json",
    "presets/flowering_shrub.json",
    "presets/meadow_grass.json"
  ],
  "third_party_inputs": [],
  "rights_note": "All preset parameters, Geometry Nodes node trees, and Cycles shader networks are authored from scratch for personal noncommercial NightRacer / What If use; zero third-party models, textures, scans, or external assets were used."
}
```

## presets/conifer_tree.json

SHA-256 `728366f956b24bad2be954ec714dad1ead3c822ee9100844e0cfa3666deb907e`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/presets/conifer_tree.json).

```json
{
  "schema": "nightracer.veg-rig-preset.v1",
  "preset_id": "conifer_tree",
  "title": "Conifer Tree (Apical-Dominant Pine / Spruce Whorls)",
  "archetype": "woody",
  "seed": 202,
  "trunk": {
    "height_m": 6.4,
    "radius_max_m": 0.19,
    "taper_power": 1.05,
    "stem_count": 1,
    "stem_spread_deg": 0.0,
    "bend_x_m": 0.10,
    "bend_y_m": 0.06,
    "resolution": 16,
    "profile_resolution": 7
  },
  "branching": {
    "orders": 3,
    "order_thresholds": [0.12, 0.38, 0.62],
    "points_per_order": [8, 4, 2],
    "attach_start": [0.14, 0.14, 0.16],
    "attach_end": [0.96, 0.94, 0.95],
    "length_ratio": [0.44, 0.50, 0.46],
    "radius_ratio": [0.46, 0.52, 0.55],
    "pitch_deg": [76.0, 44.0, 34.0],
    "pitch_jitter_deg": 6.0,
    "phyllotaxis_deg": 137.507764,
    "droop": [-0.08, -0.03, 0.03],
    "up_bias": [0.06, 0.05, 0.10],
    "whorl_size": 4,
    "crown_taper": 0.65,
    "curve_resolution": 5,
    "profile_resolution": 5
  },
  "organs": {
    "bud": {
      "shape": "cone_bud",
      "size_m": 0.08,
      "dormant_scale": 0.42,
      "points_per_twig": 3,
      "min_growth": 0.12
    },
    "blossom": {
      "shape": "pollen_cluster",
      "size_m": 0.11,
      "points_per_twig": 3,
      "min_growth": 0.30,
      "peak_season": 2.35
    },
    "leaf": {
      "shape": "needle_fan",
      "size_m": 0.54,
      "points_per_twig": 5,
      "min_growth": 0.05,
      "evergreen_retention": 0.68,
      "autumn_asynchrony": 0.35
    },
    "fruit": {
      "shape": "cone_fruit",
      "size_m": 0.14,
      "points_per_twig": 2,
      "min_growth": 0.34,
      "peak_season": 3.65,
      "hang_down": true
    }
  },
  "grass": null,
  "colors": {
    "bark_summer": [0.28, 0.16, 0.10, 1.0],
    "bark_winter": [0.20, 0.12, 0.08, 1.0],
    "bud_dormant": [0.42, 0.24, 0.12, 1.0],
    "bud_open": [0.56, 0.74, 0.24, 1.0],
    "blossom_a": [0.88, 0.72, 0.20, 1.0],
    "blossom_b": [0.78, 0.50, 0.14, 1.0],
    "leaf_spring": [0.42, 0.68, 0.18, 1.0],
    "leaf_summer": [0.08, 0.28, 0.10, 1.0],
    "leaf_winter": [0.07, 0.18, 0.10, 1.0],
    "autumn_ramp": [
      [0.00, [0.08, 0.28, 0.10, 1.0]],
      [0.35, [0.22, 0.32, 0.10, 1.0]],
      [0.70, [0.48, 0.36, 0.12, 1.0]],
      [1.00, [0.34, 0.22, 0.10, 1.0]]
    ],
    "fruit_unripe": [0.22, 0.36, 0.14, 1.0],
    "fruit_ripe": [0.36, 0.20, 0.10, 1.0],
    "fruit_roughness": 0.78
  }
}
```

## presets/deciduous_tree.json

SHA-256 `2af43c00e9753165b93cc577e206ac72d158cc6fed0cb6156f59f1b55696da02`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/presets/deciduous_tree.json).

```json
{
  "schema": "nightracer.veg-rig-preset.v1",
  "preset_id": "deciduous_tree",
  "title": "Deciduous Broadleaf Tree (Flowering Cherry / Woodland Broadleaf)",
  "archetype": "woody",
  "seed": 101,
  "trunk": {
    "height_m": 5.2,
    "radius_max_m": 0.22,
    "taper_power": 0.85,
    "stem_count": 1,
    "stem_spread_deg": 0.0,
    "bend_x_m": 0.26,
    "bend_y_m": 0.14,
    "resolution": 14,
    "profile_resolution": 7
  },
  "branching": {
    "orders": 3,
    "order_thresholds": [0.12, 0.38, 0.62],
    "points_per_order": [9, 5, 3],
    "attach_start": [0.16, 0.18, 0.18],
    "attach_end": [0.95, 0.94, 0.95],
    "length_ratio": [0.58, 0.62, 0.55],
    "radius_ratio": [0.54, 0.56, 0.56],
    "pitch_deg": [54.0, 44.0, 38.0],
    "pitch_jitter_deg": 9.0,
    "phyllotaxis_deg": 137.507764,
    "droop": [-0.03, -0.05, -0.07],
    "up_bias": [0.22, 0.16, 0.08],
    "whorl_size": 1,
    "crown_taper": 0.24,
    "curve_resolution": 5,
    "profile_resolution": 5
  },
  "organs": {
    "bud": {
      "shape": "ovoid",
      "size_m": 0.075,
      "dormant_scale": 0.40,
      "points_per_twig": 4,
      "min_growth": 0.12
    },
    "blossom": {
      "shape": "rosette5",
      "size_m": 0.24,
      "points_per_twig": 4,
      "min_growth": 0.30,
      "peak_season": 2.35
    },
    "leaf": {
      "shape": "ovate_cluster",
      "size_m": 0.38,
      "points_per_twig": 6,
      "min_growth": 0.05,
      "evergreen_retention": 0.0,
      "autumn_asynchrony": 0.40
    },
    "fruit": {
      "shape": "pome",
      "size_m": 0.11,
      "points_per_twig": 3,
      "min_growth": 0.32,
      "peak_season": 3.65,
      "hang_down": true
    }
  },
  "grass": null,
  "colors": {
    "bark_summer": [0.22, 0.15, 0.10, 1.0],
    "bark_winter": [0.16, 0.11, 0.08, 1.0],
    "bud_dormant": [0.30, 0.14, 0.09, 1.0],
    "bud_open": [0.58, 0.72, 0.34, 1.0],
    "blossom_a": [0.98, 0.91, 0.93, 1.0],
    "blossom_b": [0.95, 0.62, 0.72, 1.0],
    "leaf_spring": [0.46, 0.74, 0.20, 1.0],
    "leaf_summer": [0.14, 0.42, 0.12, 1.0],
    "leaf_winter": [0.14, 0.42, 0.12, 1.0],
    "autumn_ramp": [
      [0.00, [0.16, 0.42, 0.12, 1.0]],
      [0.25, [0.76, 0.68, 0.10, 1.0]],
      [0.52, [0.86, 0.36, 0.06, 1.0]],
      [0.78, [0.66, 0.11, 0.07, 1.0]],
      [1.00, [0.34, 0.18, 0.08, 1.0]]
    ],
    "fruit_unripe": [0.32, 0.56, 0.18, 1.0],
    "fruit_ripe": [0.78, 0.10, 0.12, 1.0],
    "fruit_roughness": 0.28
  }
}
```

## presets/flowering_shrub.json

SHA-256 `6217fe445c7be38d188f290ed592536d5fe56fbe65c77e2bf076b6b05bfc8dc7`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/presets/flowering_shrub.json).

```json
{
  "schema": "nightracer.veg-rig-preset.v1",
  "preset_id": "flowering_shrub",
  "title": "Flowering Shrub (Multi-Stem Basal Crown, Blossoms & Berry Clusters)",
  "archetype": "woody",
  "seed": 303,
  "trunk": {
    "height_m": 2.0,
    "radius_max_m": 0.055,
    "taper_power": 0.75,
    "stem_count": 6,
    "stem_spread_deg": 28.0,
    "bend_x_m": 0.18,
    "bend_y_m": 0.08,
    "resolution": 10,
    "profile_resolution": 6
  },
  "branching": {
    "orders": 3,
    "order_thresholds": [0.12, 0.38, 0.62],
    "points_per_order": [5, 3, 3],
    "attach_start": [0.14, 0.18, 0.18],
    "attach_end": [0.94, 0.94, 0.95],
    "length_ratio": [0.55, 0.56, 0.48],
    "radius_ratio": [0.56, 0.58, 0.58],
    "pitch_deg": [46.0, 42.0, 36.0],
    "pitch_jitter_deg": 10.0,
    "phyllotaxis_deg": 137.507764,
    "droop": [-0.02, -0.04, -0.05],
    "up_bias": [0.20, 0.16, 0.10],
    "whorl_size": 1,
    "crown_taper": 0.22,
    "curve_resolution": 4,
    "profile_resolution": 4
  },
  "organs": {
    "bud": {
      "shape": "ovoid",
      "size_m": 0.045,
      "dormant_scale": 0.36,
      "points_per_twig": 4,
      "min_growth": 0.12
    },
    "blossom": {
      "shape": "rosette5",
      "size_m": 0.12,
      "points_per_twig": 5,
      "min_growth": 0.28,
      "peak_season": 2.35
    },
    "leaf": {
      "shape": "ovate_cluster",
      "size_m": 0.17,
      "points_per_twig": 6,
      "min_growth": 0.05,
      "evergreen_retention": 0.0,
      "autumn_asynchrony": 0.40
    },
    "fruit": {
      "shape": "berry_cluster",
      "size_m": 0.075,
      "points_per_twig": 4,
      "min_growth": 0.32,
      "peak_season": 3.65,
      "hang_down": true
    }
  },
  "grass": null,
  "colors": {
    "bark_summer": [0.24, 0.17, 0.12, 1.0],
    "bark_winter": [0.18, 0.12, 0.09, 1.0],
    "bud_dormant": [0.36, 0.13, 0.10, 1.0],
    "bud_open": [0.60, 0.76, 0.32, 1.0],
    "blossom_a": [0.99, 0.95, 0.88, 1.0],
    "blossom_b": [0.94, 0.76, 0.80, 1.0],
    "leaf_spring": [0.42, 0.72, 0.18, 1.0],
    "leaf_summer": [0.12, 0.38, 0.11, 1.0],
    "leaf_winter": [0.12, 0.38, 0.11, 1.0],
    "autumn_ramp": [
      [0.00, [0.14, 0.38, 0.11, 1.0]],
      [0.24, [0.84, 0.62, 0.08, 1.0]],
      [0.50, [0.84, 0.18, 0.06, 1.0]],
      [0.78, [0.58, 0.06, 0.10, 1.0]],
      [1.00, [0.32, 0.15, 0.08, 1.0]]
    ],
    "fruit_unripe": [0.44, 0.60, 0.16, 1.0],
    "fruit_ripe": [0.76, 0.06, 0.14, 1.0],
    "fruit_roughness": 0.22
  }
}
```

## presets/meadow_grass.json

SHA-256 `b0b3d97fb6d60165fd3f98c31299cecaaaf8761bcb7840e5aac3a8eef627250c`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/presets/meadow_grass.json).

```json
{
  "schema": "nightracer.veg-rig-preset.v1",
  "preset_id": "meadow_grass",
  "title": "Meadow Grass Tussock (Tiller Blades, Flowering Panicles & Seed Culms)",
  "archetype": "grass",
  "seed": 404,
  "trunk": null,
  "branching": null,
  "organs": {
    "bud": {
      "shape": "cone_bud",
      "size_m": 0.045,
      "dormant_scale": 0.35,
      "points_per_twig": 1,
      "min_growth": 0.05
    },
    "blossom": {
      "shape": "panicle",
      "size_m": 0.14,
      "points_per_twig": 1,
      "min_growth": 0.42,
      "peak_season": 2.35
    },
    "leaf": {
      "shape": "blade",
      "size_m": 0.72,
      "points_per_twig": 3,
      "min_growth": 0.02,
      "evergreen_retention": 0.0,
      "autumn_asynchrony": 0.40
    },
    "fruit": {
      "shape": "seed_head",
      "size_m": 0.15,
      "points_per_twig": 1,
      "min_growth": 0.42,
      "peak_season": 3.65,
      "hang_down": true
    }
  },
  "grass": {
    "min_tillers": 3,
    "max_tillers": 18,
    "tuft_radius_m": 0.22,
    "stubble_height_m": 0.14,
    "stubble_radius_m": 0.012,
    "blade_height_m": 0.72,
    "blade_width_m": 0.026,
    "blades_per_tiller": 3,
    "blade_arch": 0.34,
    "culm_height_m": 1.06,
    "culm_radius_m": 0.006,
    "culm_min_growth": 0.42
  },
  "colors": {
    "bark_summer": [0.32, 0.28, 0.14, 1.0],
    "bark_winter": [0.24, 0.20, 0.12, 1.0],
    "bud_dormant": [0.34, 0.26, 0.13, 1.0],
    "bud_open": [0.54, 0.76, 0.22, 1.0],
    "blossom_a": [0.95, 0.88, 0.56, 1.0],
    "blossom_b": [0.84, 0.72, 0.34, 1.0],
    "leaf_spring": [0.44, 0.78, 0.18, 1.0],
    "leaf_summer": [0.18, 0.52, 0.14, 1.0],
    "leaf_winter": [0.18, 0.52, 0.14, 1.0],
    "autumn_ramp": [
      [0.00, [0.22, 0.52, 0.14, 1.0]],
      [0.30, [0.76, 0.68, 0.16, 1.0]],
      [0.65, [0.78, 0.56, 0.18, 1.0]],
      [1.00, [0.52, 0.38, 0.18, 1.0]]
    ],
    "fruit_unripe": [0.52, 0.62, 0.20, 1.0],
    "fruit_ripe": [0.82, 0.64, 0.22, 1.0],
    "fruit_roughness": 0.68
  }
}
```

## seasonal_manifests/berry_shrub.json

SHA-256 `6fa6623f35f2f7203c05eaab0159691b119c7e1831d73bac18fb0d083dbaaaf5`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/seasonal_manifests/berry_shrub.json).

```json
{
  "schema": "nightracer.seasonal-veg-manifest.v1",
  "species": "berry_shrub",
  "kind": "shrub",
  "rig_preset": "flowering_shrub",
  "seed": 404,
  "stages": [
    {"name": "g0", "growth": 0.15},
    {"name": "g1", "growth": 0.55},
    {"name": "g2", "growth": 1.00}
  ],
  "poly_budgets": {
    "lod0_max_tris": 900
  },
  "atlas": {
    "size_px": 1024,
    "cols": 4,
    "rows": 4,
    "rows_layout": {
      "row0_1": "wood_twig_and_leaf",
      "row2": "bud_and_blossom",
      "row3": "fruit_or_cone"
    }
  },
  "impostor": {
    "size_px": [1024, 512],
    "cols": 4,
    "rows": 2,
    "views": 8
  },
  "sources": {
    "bark": "polyhaven-jolcham_oak_bark_01",
    "leaf_spring": "ambientcg-leafset023",
    "leaf_autumn": "ambientcg-leafset021",
    "blossom": "polyhaven-periwinkle_plant",
    "fruit": "polyhaven-food_apple_01"
  },
  "tint": {
    "leaf_spring": [0.44, 0.64, 0.26],
    "leaf_summer": [0.22, 0.45, 0.18],
    "blossom": [0.95, 0.92, 0.86],
    "fruit": [0.68, 0.10, 0.22],
    "autumn_stops": [[0.86, 0.58, 0.16], [0.72, 0.20, 0.14], [0.44, 0.16, 0.12]]
  },
  "pbr_seasons": ["bare", "buds", "blossoms", "fruits", "autumn"]
}
```

## seasonal_manifests/cherry_blossom.json

SHA-256 `be8cf0988dc17bcb3dcea842fbeea845029f9177f195415b44c39bd967bc5297`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/seasonal_manifests/cherry_blossom.json).

```json
{
  "schema": "nightracer.seasonal-veg-manifest.v1",
  "species": "cherry_blossom",
  "kind": "tree",
  "rig_preset": "deciduous_tree",
  "seed": 202,
  "stages": [
    {"name": "g0", "growth": 0.15},
    {"name": "g1", "growth": 0.40},
    {"name": "g2", "growth": 0.70},
    {"name": "g3", "growth": 1.00}
  ],
  "poly_budgets": {
    "lod0_max_tris": 3500,
    "lod1_max_tris": 900
  },
  "atlas": {
    "size_px": 2048,
    "cols": 4,
    "rows": 4,
    "rows_layout": {
      "row0_1": "wood_twig_and_leaf",
      "row2": "bud_and_blossom",
      "row3": "fruit_or_cone"
    }
  },
  "impostor": {
    "size_px": [1024, 512],
    "cols": 4,
    "rows": 2,
    "views": 8
  },
  "sources": {
    "bark": "polyhaven-sakura_bark",
    "leaf_spring": "ambientcg-leafset014",
    "leaf_autumn": "ambientcg-leafset021",
    "blossom": "polyhaven-periwinkle_plant",
    "fruit": "polyhaven-food_apple_01"
  },
  "tint": {
    "leaf_spring": [0.48, 0.66, 0.30],
    "leaf_summer": [0.26, 0.48, 0.20],
    "blossom": [0.96, 0.72, 0.80],
    "fruit": [0.72, 0.12, 0.16],
    "autumn_stops": [[0.92, 0.68, 0.24], [0.84, 0.34, 0.18], [0.58, 0.18, 0.14]]
  },
  "pbr_seasons": ["bare", "buds", "blossoms", "fruits", "autumn"]
}
```

## seasonal_manifests/meadow_grass.json

SHA-256 `dde00154d3066d8546798f9adf0d5bebe694dd60c2c1ada7ef0db928f5438100`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/seasonal_manifests/meadow_grass.json).

```json
{
  "schema": "nightracer.seasonal-veg-manifest.v1",
  "species": "meadow_grass",
  "kind": "grass",
  "rig_preset": "meadow_grass",
  "seed": 505,
  "stages": [
    {"name": "g0", "growth": 0.15},
    {"name": "g1", "growth": 0.55},
    {"name": "g2", "growth": 1.00}
  ],
  "poly_budgets": {
    "lod0_max_tris": 64
  },
  "atlas": {
    "size_px": 1024,
    "cols": 4,
    "rows": 4,
    "rows_layout": {
      "row0_1": "wood_twig_and_leaf",
      "row2": "bud_and_blossom",
      "row3": "fruit_or_cone"
    }
  },
  "impostor": {
    "size_px": [1024, 512],
    "cols": 4,
    "rows": 2,
    "views": 8
  },
  "sources": {
    "bark": "polyhaven-withered_grass",
    "leaf_spring": "ambientcg-foliage007",
    "leaf_summer": "ambientcg-foliage007",
    "leaf_autumn": "ambientcg-leafset030",
    "blossom": "ambientcg-leafset026",
    "fruit": "ambientcg-leafset020"
  },
  "tint": {
    "leaf_spring": [0.46, 0.68, 0.24],
    "leaf_summer": [0.28, 0.52, 0.18],
    "blossom": [0.92, 0.80, 0.22],
    "fruit": [0.74, 0.64, 0.34],
    "autumn_stops": [[0.78, 0.68, 0.28], [0.68, 0.52, 0.24], [0.54, 0.42, 0.22]]
  },
  "pbr_seasons": ["bare", "buds", "blossoms", "fruits", "autumn"]
}
```

## seasonal_manifests/oak_deciduous.json

SHA-256 `443221a2e6cf7f13bd41fa46a5cb263f0f55eea2864f466cc1520d6134675522`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/seasonal_manifests/oak_deciduous.json).

```json
{
  "schema": "nightracer.seasonal-veg-manifest.v1",
  "species": "oak_deciduous",
  "kind": "tree",
  "rig_preset": "deciduous_tree",
  "seed": 101,
  "stages": [
    {"name": "g0", "growth": 0.15},
    {"name": "g1", "growth": 0.40},
    {"name": "g2", "growth": 0.70},
    {"name": "g3", "growth": 1.00}
  ],
  "poly_budgets": {
    "lod0_max_tris": 3500,
    "lod1_max_tris": 900
  },
  "atlas": {
    "size_px": 2048,
    "cols": 4,
    "rows": 4,
    "rows_layout": {
      "row0_1": "wood_twig_and_leaf",
      "row2": "bud_and_blossom",
      "row3": "fruit_or_cone"
    }
  },
  "impostor": {
    "size_px": [1024, 512],
    "cols": 4,
    "rows": 2,
    "views": 8
  },
  "sources": {
    "bark": "polyhaven-jolcham_oak_bark_01",
    "leaf_spring": "ambientcg-leafset016",
    "leaf_autumn": "ambientcg-leafset012",
    "blossom": "polyhaven-flower_gazania",
    "fruit": "polyhaven-food_pears_asian_01",
    "floor_ref": "polyhaven-winter_leaves"
  },
  "tint": {
    "leaf_spring": [0.42, 0.62, 0.24],
    "leaf_summer": [0.22, 0.44, 0.16],
    "blossom": [0.76, 0.74, 0.38],
    "fruit": [0.46, 0.34, 0.18],
    "autumn_stops": [[0.82, 0.66, 0.18], [0.76, 0.38, 0.12], [0.48, 0.22, 0.10]]
  },
  "pbr_seasons": ["bare", "buds", "blossoms", "fruits", "autumn"]
}
```

## seasonal_manifests/pine_conifer.json

SHA-256 `581bf0ab4f3cb8e6ca61dc02bcae3aed28b6dbfd77e13d2349b640708c26c399`. [NightRacer source](https://github.com/projectzonio/race_game/blob/018665b1e18d2d50d6ef5da71d13709f39914383/assets/original/whatif-vegetation-rig/seasonal_manifests/pine_conifer.json).

```json
{
  "schema": "nightracer.seasonal-veg-manifest.v1",
  "species": "pine_conifer",
  "kind": "tree",
  "rig_preset": "conifer_tree",
  "seed": 303,
  "stages": [
    {"name": "g0", "growth": 0.15},
    {"name": "g1", "growth": 0.40},
    {"name": "g2", "growth": 0.70},
    {"name": "g3", "growth": 1.00}
  ],
  "poly_budgets": {
    "lod0_max_tris": 3500,
    "lod1_max_tris": 900
  },
  "atlas": {
    "size_px": 2048,
    "cols": 4,
    "rows": 4,
    "rows_layout": {
      "row0_1": "wood_twig_and_leaf",
      "row2": "bud_and_blossom",
      "row3": "fruit_or_cone"
    }
  },
  "impostor": {
    "size_px": [1024, 512],
    "cols": 4,
    "rows": 2,
    "views": 8
  },
  "sources": {
    "bark": "polyhaven-pine_bark",
    "leaf_spring": "ambientcg-foliage008",
    "leaf_autumn": "ambientcg-leafset030",
    "blossom": "ambientcg-leafset027",
    "fruit": "polyhaven-food_pears_asian_01",
    "floor_ref": "polyhaven-withered_grass"
  },
  "tint": {
    "leaf_spring": [0.34, 0.56, 0.22],
    "leaf_summer": [0.16, 0.34, 0.14],
    "blossom": [0.64, 0.70, 0.28],
    "fruit": [0.42, 0.28, 0.16],
    "autumn_stops": [[0.24, 0.36, 0.18], [0.32, 0.34, 0.18], [0.38, 0.28, 0.16]]
  },
  "pbr_seasons": ["bare", "buds", "blossoms", "fruits", "autumn"]
}
```
