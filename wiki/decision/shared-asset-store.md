---
type: decision
sources:
  - decisions/ADR/ADR-018-shared-asset-store.md
  - decisions/DECISION_LOG.md
  - tools/assets/blender/veg_lab_species.py
  - tools/assets/build_vegetation.py
  - tools/worldgen/osm_extract.py
  - experiments/core-lang-ab/run_ab.py
  - assets/thirdparty/ambientcg-asphalt031/manifest.json
updated: 2026-12-01
status: planned
aliases:
  - shared-assets
  - sdílené úložiště
  - sdílená data race_game
  - thirdparty store
  - NR_THIRDPARTY_ROOT
  - NR_OPENDATA_DIR
  - opendata
  - T22
---

# Sdílené úložiště dat mimo repozitáře (ADR-018, D-047)

**Rozhodnutí 2026-12-01** (uživatel delegoval, rozhodl orchestrátor): binárky assetů třetích
stran (CC0 textury a modely, 2,1 GB) a otevřená data (OSM, DEM, 1,1 GB) žijí v jednom úložišti
`D:/workspace/shared-assets` mimo what_if i race_game. Provenance (`assets/thirdparty/<id>/manifest.json`
se `sha256` a `url`, `qa.json`, licenční `evidence/`) zůstává trackovaná v každém projektu, který
asset používá. Úložiště je cache: každý soubor jde ověřit hashem z manifestu a znovu stáhnout.

## Proč ne jinak
- **Povinná proměnná prostředí:** okna pool-supervisoru, agy a worktrees ji nedědí spolehlivě.
- **Kopie do what_if:** +3,2 GB na disku, který byl 2026-11-29 plný; dvě kopie se rozejdou.
- **Cesty do race_game (stav do 2026-12-01):** what_if závisel na checkoutu pozastaveného projektu
  (`veg_lab_species.py:60`, `build_vegetation.py:33`, `osm_extract.py:67`, zámek v `run_ab.py:65`).

## Fáze
1. **WI-063:** položky úložiště jsou junctiony na dnešní data v race_game, nic se nepřesouvá;
   resolver `tools/assets/store_paths.py`, ověření hashů, hygiene pravidlo proti cestě do race_game.
2. **Před vyřazením race_game:** přesun dat do úložiště (`robocopy /MOVE`, ověření hashů), race_game
   dostane stejný resolver. Do té doby se `race_game/assets/thirdparty/*/files` ani `race_game/temp/`
   nesmí mazat ani čistit `git clean -X`.

## Pasti
- Junction je pro Node `isSymbolicLink() === true` (ověřeno 2026-12-01), `workspace-cleanup.js` ho
  nerekurzuje. `cmd /c rmdir <junction>` zruší jen odkaz; `Remove-Item -Recurse` přes junction smaže data.
- Zámky stroje (GPU, notebook) nepatří do repozitáře: `D:/workspace/.pool-monitor/gpu.lock`.

Souvisí: [[worldgen]], [[external-tools-zonio]], [[what-if-project]].
