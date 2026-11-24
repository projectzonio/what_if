# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
2026-11-24 (orchestrátor race_game, cross-repo): **WI-013 schválen, brief WI-014 hotový, WI-014 čeká na slot.**
- WI-013 (knihovna `WhatIf.Workshop`): ověřeno nezávisle (`reviews/WI-013.md`):
  - scope PASS, merge-tree bez konfliktu;
  - `check.ps1` 15/15, hygiene exit 0;
  - geometrický test slotů (překryv, plocha) je v runneru.
  Merge `--no-ff` a approve.
- Nález z review: obří věž = desítky tisíc slotů a sloupů. Protokol v0 proto posílá hlavičku budovy a patra jednotlivě (`GET /v0/buildings/{id}/floors/{index}`). Zapsáno do briefu WI-014 i do acceptance v poolu (mandát What If).
- Brief WI-014 přepsán na skutečné API WI-013:
  - JSON z WI-016 §5 používá `core.y`, správně je `core.z`;
  - šachty potřebují absolutní `x, z, width, depth`;
  - pásy potřebují `id`.
  Knowledge pointers vloženy. `pool.py next` = WAIT (sloty 5/6, sdílené s race_game).
- Wiki `wiki/entity/workshop.md`: sources WI-013 kódu a sekce „Model v kódu“. Lint 0 fatal, eval 19/19, graf `BuildingGenerator.cs` → workshop OK.
- race_game (týž orchestrátor): RG-238 a RG-224 předané, workery zatím nezačaly. RG-239/240 se řídí handoverem race_game.

## Decisions inbox (user)
- Potvrdit výklad dílny offline/online (research §3.7): offline = localhost a díly `PROVISIONAL`, online = svět a jen `CALIBRATED`.
- Platí CC0-only politika `asset-library` i pro data (ekonomické řady pod CC BY)?
- Research řízení času (§9, T1–T7): kdy spustit.

## Pending from the user
- Jazyk planetárního jádra a world generatoru (WI-012 / ADR-016); do té doby se kód nepřepisuje.
- USER-001..010 a OQ-01..33: podklad připraví WI-007.
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. **Předáno 2026-11-24 (uživatel: „Děláme na WI ticketech“):** WI-014 (implementace) + WI-002, WI-003, WI-007 (research) = kapacita 6/6. Briefy research mají Knowledge pointers a WI-007 navíc oddíl Dílna (3 otázky z inboxu). Další na řadě jsou WI-004 a WI-005 (research), až se uvolní jednotka. Review: `branch-scope.py`, `check.ps1`, `verify-hygiene.ps1`; u research ověřit citace (research-rules §8).
2. Před WI-015: zapsat `engine-unity/NightRacer/Assets/Scripts/Workshop/**` a `Assets/Scenes/Workshop.unity` na whitelist RG-237 v race_game a ověřit, že se nekříží s aktivními RG-2xx. Vyřešit, jak worktree pro WI ticket v race_game vznikne (`scripts/new-worktree.ps1` přijímá jen `RG-\d{3}`).
3. Po review WI-014: doplnit do `wiki/entity/workshop.md` sources serveru a dat (`src/WhatIf.Workshop.Server/**`, `data/workshop/**`, `architecture/workshop/**`).
4. RG-239/RG-240 se řídí handoverem race_game.
