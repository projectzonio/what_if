# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
2026-11-23 noc (orchestrátor z race_game převzal i What If, projekt je cross-repo): **obří mrakodrap a velkoměsto, velikost potvrzena, tickety založeny.**
- Zadání uživatele: „Planeta 2.0 by měla obsahovat velkoměsto. Mrakodrap chci obrovský, aby se vešela dráha na motokáru, střelnice, datacentrum.“
- Velikost (WI-016, schválen, `reviews/WI-016.md`) uživatel potvrdil slovy „S body 1-3 souhlasím“:
  - věž 160 × 120 m, 108 pater, ≈ 415 m;
  - střelnice 300 m venku u paty;
  - datacentrum na 2 patrech, průměr 10 kW/rack.
- WI-013 běží. Brief má bod 7: pásy pater, hala `columnSpacing = 0`, `FloorDef.columns[]`, škálový test.
- WI-014 brief: `building.skyscraper.v0.json` = JSON z WI-016 §5 (test: 108 pater, vrchol 414,8 m). `site.v0.json` má parcely building, substation, generator-yard a `range-300`. Acceptance v poolu doplněna.
- WI-017 (nový, todo, závisí na WI-013/014/015): motokárová hala v Unity, trať 800 m jako data, měření m5.
- race_game (týž orchestrátor):
  - RG-239 (velkoměsto Metropolis v kotvách, parcela věže `MetroTowerSite`, spawn `p20_metro`, m4 ≤ 3 ms) má plný brief;
  - RG-240 (Unity: obálky bloků, věž jako landmark do 72,7 km, kolider, m3/m6–m9) je kostra po RG-239.
  - Planetární kód se do importu vyvíjí v race_game (ADR-042: při importu vyhrává race_game `src/`).
- Pokrytí WI-016 §6 bez zvláštního měřicího ticketu: m1/m2 jsou ve WI-013, m4 v RG-239, m3/m6–m9 v RG-240 a m5 ve WI-017. Návrh WI-021 (střelnice 300 m + trafostanice) je složený do dat WI-014.
- ADR-042 bod 6 (race_game): race_game What If odebírá jako DLL/UPM závislost, žádný fork; zapsáno v `wiki/entity/what-if-project.md`.
- Wiki `wiki/entity/workshop.md` (provisional). Stránka o sídlech planety chybí; napsat po RG-239.

## Decisions inbox (user)
- Potvrdit výklad dílny offline/online (research §3.7): offline = localhost a díly `PROVISIONAL`, online = svět a jen `CALIBRATED`.
- Platí CC0-only politika `asset-library` i pro data (ekonomické řady pod CC BY)?
- Research řízení času (§9, T1–T7): kdy spustit.

## Pending from the user
- Jazyk planetárního jádra a world generatoru (WI-012 / ADR-016); do té doby se kód nepřepisuje.
- USER-001..010 a OQ-01..33: podklad připraví WI-007.
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. Review WI-013 (běží), pak do `wiki/entity/workshop.md` doplnit sources `src/WhatIf.Workshop/**` a `tests/WhatIf.Workshop.Tests/**` a status; lint, RAG rebuild, eval.
2. Doplnit brief WI-014 podle API z WI-013 (přesné typy, `CoreSpec` pro JSON z WI-016 §5), `brief-graph-check.py WI-014`, `pool.py handoff WI-014`, prompt uživateli v code blocku.
3. Před WI-015: zapsat `engine-unity/NightRacer/Assets/Scripts/Workshop/**` a `Assets/Scenes/Workshop.unity` na whitelist RG-237 v race_game a ověřit, že se nekříží s aktivními RG-2xx. Vyřešit, jak worktree pro WI ticket v race_game vznikne (`scripts/new-worktree.ps1` přijímá jen `RG-\d{3}`).
4. RG-239/RG-240 se řídí handoverem race_game.
