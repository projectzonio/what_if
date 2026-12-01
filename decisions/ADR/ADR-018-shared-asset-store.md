# ADR-018: Sdílené úložiště dat a assetů mimo repozitáře (what_if × race_game)

- **Stav:** **Accepted — D-047** (uživatel 2026-12-01 delegoval: „T22 rozhodni, co je pro oba projekty a naší workflow lepší řešení“; rozhodl orchestrátor Claude Opus 5.5)
- **Datum:** 2026-12-01
- **PE:** — (infrastruktura nástrojů, ne architektura světa)
- **Rozpory:** — (nahrazuje natvrdo zapsané cesty do `D:/workspace/race_game`, `follow-ups.md` „race_game cesty mimo KN5“)
- **Validace:** WI-063 (resolver + test, kontrola hashů proti manifestům, hygiene pravidlo proti cestě do race_game)
- **Podklad:** `research/claude/dilna-defects-intake-20261201.md` §5 T22, `research/claude/env-gaps-20261129.md` §1, D-045 (KN5 jen NightRacer), PD-003 (race_game si kopii ponechává do rozhodnutí uživatele), PD-007 (disk C)

## Kontext

- Ověřeno 2026-12-01 čtením: what_if čte data z checkoutu race_game na čtyřech místech — `tools/assets/blender/veg_lab_species.py:60` a `tools/assets/build_vegetation.py:33` (`D:\workspace\race_game\assets\thirdparty`, CC0 textury a modely ambientCG/Poly Haven, 2,1 GB), `tools/worldgen/osm_extract.py:67` (`D:/workspace/race_game/temp/opendata`, OSM + DEM, ODbL, 1,1 GB), `experiments/core-lang-ab/run_ab.py:65` (zámek notebooku `race_game/.git/nightracer-slot.lock`).
- Provenance už je rozdělená správně: oba repozitáře trackují tytéž `assets/thirdparty/<id>/{manifest.json,qa.json,evidence/}` (129 souborů; manifest nese `sha256`, `bytes`, `url` každého souboru). Binárky (`files/`) jsou v obou `.gitignore` a fyzicky existují jen v race_game. OSM/DEM jsou v race_game v ignorovaném `temp/`.
- Workflow: workery běží ve worktrees, kde ignorované binárky nejsou — proto nástroje sahají na absolutní cestu. Okna spouští pool-supervisor (čisté prostředí), workery i na agy; uživatelské proměnné prostředí se nedědí spolehlivě. Disk D byl 2026-11-29 plný (úklid). race_game je pozastavené (RG tickety blocked), ale podle PD-003 zůstává.

## Rozhodnutí

1. **Jedno úložiště na stroji, mimo oba repozitáře:** `D:/workspace/shared-assets/` s `thirdparty/<asset-id>/files/…` a `opendata/{osm-*,dem}`. Nepatří žádnému projektu; popisuje ho `D:/workspace/shared-assets/README.md`. Obsah je cache: každý soubor jde ověřit (`sha256` v manifestu) a znovu stáhnout (`url`, `tools/assets/fetch_texture.py`, `fetch_model.py`).
2. **Provenance zůstává v repozitářích:** projekt, který asset používá, trackuje jeho `manifest.json`, `qa.json` a licenční `evidence/` (jako dnes). Úložiště licence nenese, jen bajty.
3. **Jeden resolver na projekt:** what_if `tools/assets/store_paths.py` (stdlib). Pořadí: `WHATIF_ASSET_STORE` → dosavadní `NR_THIRDPARTY_ROOT` / `NR_OPENDATA_DIR` (zpětná kompatibilita) → výchozí `D:/workspace/shared-assets`. Chybějící soubor = chyba s asset id a příkazem fetch, nikdy tichý fallback. Žádná cesta do `D:/workspace/race_game` v kódu what_if (hygiene pravidlo).
4. **Fáze 1 (WI-063, teď):** položky úložiště jsou adresářové junctiony (`mklink /J`, D: → D:) na dnešní data v race_game (`assets/thirdparty/<id>/files`, `temp/opendata`). Nic se nepřesouvá, race_game se nemění, 0 B navíc.
5. **Fáze 2 (před vyřazením race_game nebo při jeho další práci):** junctiony se nahradí skutečnými adresáři (`robocopy /MOVE` z race_game do úložiště, ověření hashů) a race_game dostane stejný resolver. Do té doby **race_game nemazat a nečistit `git clean -X` v `assets/thirdparty` ani `temp/`** — jsou to data úložiště.
6. **Zámky stroje nepatří do repozitáře:** koordinace notebooku/GPU je `D:/workspace/.pool-monitor/gpu.lock` (pool-supervisor). `store_paths.py` vystaví seznam zámků (gpu.lock + dosavadní `race_game/.git/nightracer-{slot,measure}.lock`, jediné místo, kde race_game cesta smí zůstat, s komentářem), `run_ab.py` ho použije.

### Zamítnuté varianty
- **Povinná proměnná prostředí:** okna supervizoru, agy a worktrees ji nezdědí spolehlivě → pád nebo tichý fallback; místo dat stejně musí existovat. Zůstává jen jako přebití.
- **Kopie dat do what_if:** +3,2 GB na disku, který byl plný; dvě kopie binárek se rozejdou.
- **Ponechat cesty do race_game:** what_if by závisel na checkoutu pozastaveného projektu; úklid nebo vyřazení race_game by tiše rozbil what_if.

## Důsledky
- what_if i race_game čtou tytéž bajty; nový asset se stahuje jednou, do úložiště, a jeho manifest se commituje v projektu, který ho používá.
- Úložiště není v gitu ani na GitHubu: obnova = fetch podle manifestů (OSM/DEM podle `osm_extract.py`). Záloha binárek je otázka pro uživatele až u fáze 2.
- Junction past: nástroje, které rekurzivně mažou, musí junction brát jako odkaz (Node `Dirent.isSymbolicLink()` je u junctionu `true`; `zonio_app/tools/maintenance/workspace-cleanup.js:152` ho přeskakuje).

## Zdroje
- `decisions/USER_DECISIONS.md` „Odpovědi uživatele 2026-12-01 (T17, T22)“, `decisions/DECISION_LOG.md` D-047
- `research/claude/dilna-defects-intake-20261201.md` §5 (T22), `agent_pool/shared/follow-ups.md` (race_game cesty)
- `assets/thirdparty/ambientcg-asphalt031/manifest.json` (`files[].sha256`, `url`)
