# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
2026-11-23 noc (orchestrátor z race_game převzal i What If, projekt je cross-repo): **obří mrakodrap a velkoměsto, WI-016 předán, WI-013 doplněn o haly.** Uživatel: „Planeta 2.0 by měla obsahovat velkoměsto. Mrakodrap chci obrovský, aby se vešela dráha na motokáru, střelnice, datacentrum. Máme planetu 1:1, jak velký a hratelný mrakodrap zvládneme?“
- WI-013 (worker zatím nespuštěný, větev fast-forward na `27ddf98`): brief bod 7, tedy `BuildingSpec.bands[]` (výška patra a rastr sloupů po pásech), hala `columnSpacing = 0`, `FloorDef.columns[]`, škálový test 150 × 150 m / 300 pater. Acceptance v poolu upravena (What If mandát). Prompt `agent_pool/shared/prompts/WI-013.md` platí beze změny.
- **WI-016 schválen** (`reviews/WI-016.md`, merge `3364684`). Doporučení: 160 × 120 m, 108 pater, ≈ 415 m, pásy technika / 2 patra datacentra / motokárová hala 12 m bez sloupů (trať 800 m) / střelnice 10–50 m. Střelnice 300 m patří ven. Plán m1..m9 = 55 min, návrh WI-017..021. Výška je volba uživatele, ne limit enginu. Wiki `wiki/entity/workshop.md` (provisional) napsaná, eval RAG 19/19.
- ADR-042 bod 6 (race_game, 2026-11-23): race_game What If odebírá jako DLL/UPM závislost, žádný fork; zapsáno ve `wiki/entity/what-if-project.md`.
- Předběžná odpověď uživateli (O, odvozeno, ověří WI-016):
  - Výšku ani půdorys neomezuje přesnost (ulp 0,061 mm v 1 km; brief měl chybně 0,12) ani zakřivení (0,44 mm přes 150 m).
  - Interiér stojí jen aktuální patro (teleport).
  - Skutečné meze: landmark za 600 m (dnes budova zmizí), rozpočet 3 ms stavby sektoru u velkoměsta (RG-167 e10 FAIL 3,14 ms), obsah pater.
  - Pracovní návrh: ~1 km, půdorys ~120–150 m, haly přes 2–3 patra.
- Mezera ve znalostech: chybí wiki stránka o sídlech a městech planety (poloměry 450/900/1400 m jsou jen v `src/WhatIf.Planet.Anchors/Settlements.cs:34` a v ticketech RG-182). Napsat spolu s `wiki/entity/workshop.md`.

## Decisions inbox (user)
- **Velikost mrakodrapu (WI-016):** 160 × 120 m, 108 pater, ≈ 415 m? 300 m střelnice venku? Datacentrum 2 patra (průměr 10 kW/rack)? Výška jde zvětšit bez dopadu na engine (1 km ≈ 270 pater: +163 holých po 3,6 m).
- Potvrdit výklad dílny offline/online (research §3.7): offline = localhost a díly `PROVISIONAL`, online = svět a jen `CALIBRATED`.
- Platí CC0-only politika `asset-library` i pro data (ekonomické řady pod CC BY)?
- Research řízení času (§9, T1–T7): kdy spustit.

## Pending from the user
- Jazyk planetárního jádra a world generatoru (WI-012 / ADR-016); do té doby se kód nepřepisuje.
- USER-001..010 a OQ-01..33: podklad připraví WI-007.
- Push do `projectzonio/what_if` (vše lokální).

## Next step
1. Po odpovědi uživatele na velikost (Decisions inbox) dát `BuildingSpec` z WI-016 §5 do briefu WI-014 (`data/workshop/building.skyscraper.v0.json`) a založit WI-017..021 z research §6: velkoměsto `Metropolis`, umístění věže + landmark LOD + kolider, hala s motokárou v Unity, měřicí běh m1..m9, venkovní střelnice + parcela trafostanice. Tickety, které sahají na Unity nebo planetu, koordinovat s race_game (RG-237 whitelist, `PlanetView.cs` sdílí RG-228).
2. Review WI-013 (běží), pak do `wiki/entity/workshop.md` doplnit sources `src/WhatIf.Workshop/**`, `tests/WhatIf.Workshop.Tests/**` a status; napsat stránku o sídlech planety; lint, RAG rebuild, eval.
3. Doplnit brief WI-014 podle API z WI-013 a výsledku WI-016, `brief-graph-check.py WI-014`, `pool.py handoff WI-014`, prompt uživateli v code blocku.
4. Před WI-015: zapsat `engine-unity/NightRacer/Assets/Scripts/Workshop/**` a `Assets/Scenes/Workshop.unity` na whitelist RG-237 v race_game a ověřit, že se nekříží s aktivními RG-2xx.
