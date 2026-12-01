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
  - tools/assets/store_paths.py
  - tools/assets/link-store.ps1
  - tools/assets/verify-store.py
  - tools/assets/test_store_paths.py
  - scripts/verify-hygiene.ps1
  - agent_pool/shared/reviews/WI-063.md
updated: 2026-12-01
status: implemented
aliases:
  - shared-assets
  - sdílené úložiště
  - sdílená data race_game
  - thirdparty store
  - NR_THIRDPARTY_ROOT
  - NR_OPENDATA_DIR
  - opendata
  - T22
  - store_paths
  - link-store
  - verify-store
  - WHATIF_ASSET_STORE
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

## Stav fáze 1 (WI-063 `done` 2026-12-01, review `agent_pool/shared/reviews/WI-063.md`)
- `D:/workspace/shared-assets/README.md` + 47 junctionů (46× `thirdparty/<id>/files`, `opendata`); `tools/assets/link-store.ps1 [-DryRun]` je idempotentní, nic nemaže, cizí adresář/junction = CONFLICT.
- Resolver `tools/assets/store_paths.py`: `WHATIF_ASSET_STORE` → `NR_THIRDPARTY_ROOT`/`NR_OPENDATA_DIR` → `D:/workspace/shared-assets`; chybějící asset = `AssetMissingError` s id a příkazem fetch, bez fallbacku. `machine_locks()` = `gpu.lock` + staré zámky NightRacer.
- `tools/assets/verify-store.py [--no-hash] [--json]`: PASS/FAIL/MISSING proti `sha256`/`bytes` z manifestů, exit 0/1/2. Stav 2026-12-01: PASS 46, MISSING 1 (`polyhaven-gravel_ground_01` nemá data nikde — re-fetch je na uživateli).
- Hygiene: `scripts/verify-hygiene.ps1` odmítne cestu do race_game v `*.py|*.ps1|*.cs|*.js|*.mjs` mimo `store_paths.py` (`.planning`, `wiki`, `decisions`, `research` se nekontrolují).
- Manifesty zůstávají v repu, soubory v úložišti: `build_vegetation.check_asset()` čte provenance z `assets/thirdparty/<id>/` a bajty přes `store_paths.asset_files()`. Zbývá `build_seasonal_vegetation.py` a `--store` režim fetcherů (follow-ups).

## Pasti
- Junction je pro Node `isSymbolicLink() === true` (ověřeno 2026-12-01), `workspace-cleanup.js` ho
  nerekurzuje. `cmd /c rmdir <junction>` zruší jen odkaz; `Remove-Item -Recurse` přes junction smaže data.
- Zámky stroje (GPU, notebook) nepatří do repozitáře: `D:/workspace/.pool-monitor/gpu.lock`.

Souvisí: [[worldgen]], [[external-tools-zonio]], [[what-if-project]].
