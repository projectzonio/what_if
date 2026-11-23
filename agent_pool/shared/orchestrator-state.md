# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
2026-11-23 noc (orchestrátor z race_game převzal i What If, projekt je cross-repo): **obří mrakodrap a velkoměsto, WI-016 předán, WI-013 doplněn o haly.** Uživatel: „Planeta 2.0 by měla obsahovat velkoměsto. Mrakodrap chci obrovský, aby se vešela dráha na motokáru, střelnice, datacentrum. Máme planetu 1:1, jak velký a hratelný mrakodrap zvládneme?“
- WI-013 (worker zatím nespuštěný, větev fast-forward na `27ddf98`): brief bod 7, tedy `BuildingSpec.bands[]` (výška patra a rastr sloupů po pásech), hala `columnSpacing = 0`, `FloorDef.columns[]`, škálový test 150 × 150 m / 300 pater. Acceptance v poolu upravena (What If mandát). Prompt `agent_pool/shared/prompts/WI-013.md` platí beze změny.
- WI-016 (Research, Sonnet, bez Unity): `research/claude/wi016-megatower-sizing.md`. Obsah: program pater (motokára, střelnice ISSF, datacentrum, trafostanice), 8 limitů enginu, hratelnost, velkoměsto v Planetě 2.0, jedno doporučení `BuildingSpec` s pásy a plán měření ≤ 1 h. Worktree `D:\workspace\what_if-worktrees\claude-WI-016`.
- Předběžná odpověď uživateli (O, odvozeno, ověří WI-016):
  - Výšku ani půdorys neomezuje přesnost (ulp 0,12 mm v 1 km) ani zakřivení (0,44 mm přes 150 m).
  - Interiér stojí jen aktuální patro (teleport).
  - Skutečné meze: landmark za 600 m (dnes budova zmizí), rozpočet 3 ms stavby sektoru u velkoměsta (RG-167 e10 FAIL 3,14 ms), obsah pater.
  - Pracovní návrh: ~1 km, půdorys ~120–150 m, haly přes 2–3 patra.
- Mezera ve znalostech: chybí wiki stránka o sídlech a městech planety (poloměry 450/900/1400 m jsou jen v `src/WhatIf.Planet.Anchors/Settlements.cs:34` a v ticketech RG-182). Napsat spolu s `wiki/entity/workshop.md`.

## Decisions inbox (user)
- Potvrdit výklad dílny offline/online (research §3.7): offline = localhost a díly `PROVISIONAL`, online = svět a jen `CALIBRATED`.
- Platí CC0-only politika `asset-library` i pro data (ekonomické řady pod CC BY)?
- Research řízení času (§9, T1–T7): kdy spustit.

## Pending from the user
- Jazyk planetárního jádra a world generatoru (WI-012 / ADR-016); do té doby se kód nepřepisuje.
- USER-001..010 a OQ-01..33: podklad připraví WI-007.
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. Review WI-016 (skill `wi-orchestrator` §1): přepočítat dohled √(2Rh) a plochu patra, ověřit 2 citace V. Doporučený `BuildingSpec` dát do briefu WI-014 (`data/workshop/building.skyscraper.v0.json`) a založit navazující tickety z jeho sekce 6: velkoměsto v Planetě 2.0, umístění věže + landmark LOD, hala s motokárou v Unity. Ticket, který sahá na Unity/planetu, koordinovat s orchestrátorem race_game (RG-237 whitelist, `PlanetView.cs` sdílí RG-228).
2. Review WI-013, pak `wiki/entity/workshop.md` (sources `src/WhatIf.Workshop/**`, `tests/WhatIf.Workshop.Tests/**`, `research/claude/wi016-megatower-sizing.md`) + stránka o sídlech planety; lint, RAG rebuild, případ v `rag-evaluation.v1.json`.
3. Doplnit brief WI-014 podle API z WI-013 a výsledku WI-016, `brief-graph-check.py WI-014`, `pool.py handoff WI-014`, prompt uživateli v code blocku.
4. Před WI-015: zapsat `engine-unity/NightRacer/Assets/Scripts/Workshop/**` a `Assets/Scenes/Workshop.unity` na whitelist RG-237 v race_game a ověřit, že se nekříží s aktivními RG-2xx.
