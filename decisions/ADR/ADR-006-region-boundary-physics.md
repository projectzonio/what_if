# ADR-006: Fyzika na hranicích regionů a autorita fyzikálního ostrova

- **Stav:** Proposed — čeká na uživatele: OQ-06 autorita kontaktu dvou ostrovů (`decisions/USER_DECISIONS.md:32-37`), OQ-19 velké ostrovy (`:132-137`) · DECISION_LOG (`decisions/DECISION_LOG.md`): žádné D (OQ-06, OQ-19 otevřené)
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-006, PE-017 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-01 epochy vlastnictví, C-06 kolize přes hranici regionů (`research/gpt/final_for_orchestrator.md:540-545`, `:572-577`); INT-02, INT-08; R3 (MB §8)
- **Blokátor:** B1 (`architecture/blockers/B1-cross-island-interaction.md`, kandidátní kontrakt)
- **Validace:** V3 Autorita — hlavní brána B1:88 (MB §9)
- **Podklad:** MB §2.1, §2.2, §3.4, §5, §6, §7 (K3, K5), §8 (R3)

## Kontext

- Fyzikální ostrov smí přesahovat regiony a má jednoho autoritativního integrátora pro potvrzený krok (Final §2.3, `research/gpt/final_for_orchestrator.md:204-213`). Vlastnictví regionu nenahrazuje fyzikální autoritu a ostrov nenahrazuje prostorové dělení (`:125-127`).
- Dva regionální procesy nesmějí nezávisle řešit tentýž spojený kontaktní systém a výsledky smiřovat dodatečně (`research/gpt/gpt03.md:188`).
- C-06: lokální halo a explicitní swept dotaz přes hranici se kombinují. Zbývá časová arbitráž, souběžné dopady a pozdě dorazivší informace o kolizi (`research/gpt/final_for_orchestrator.md:572-577`).
- **Rozpor ve zdrojích (R3):** GPT-04 doporučuje pro integrovaný fyzikální stav vlastníka regionu (`research/gpt/gpt04.md:1450-1458`). Final přiděluje integraci vlastníkovi ostrova, který může přesahovat region (`research/gpt/final_for_orchestrator.md:204-221`). MB drží Final a B1 (MB §8 R3; `decisions/USER_DECISIONS.md:204`).

## Rozhodnutí (navrhované)

1. **Grant ostrova je oddělený od regionální epochy.** Tři fencingové identity: regionální `owner_epoch`, grant ostrova `island_generation` + `authority_epoch`, `entity_generation` (C-01, `research/gpt/final_for_orchestrator.md:540-545`; MB §2.1 bod 3). Regionální vlastník nemůže potvrdit fyzikální účinek za ostrov (INT-02; B1:23).
2. **Pojmenování podle MB §7:** generace ostrova je jeden údaj se jménem `island_generation` z B1 (K3). Proud autority je `StreamKey = (HistoryKey, AuthorityKind, AuthorityId, Generation)` s `AuthorityKind = Island` (K1; B2:15). Historie je `HistoryKey = (WorldId, BranchId)` (K2).
3. **Detekce na hranici:** lokální halo plus explicitní swept dotaz (C-06). Čas, souběh a pozdní informaci řeší protokol B1 (MB §5 C-06; B1:29-31).
4. **Interakce nezávislých ostrovů (kandidát B1):** `IslandGrant`, `ContactCandidate`/`BoundaryInput`, `InteractionReservation`, `ImpactRecord`, `IslandTransferState` (B1:13-19). Solver se vybírá podle nejmenšího kanonického ID ostrova v rezervované skupině, ne podle umístění nebo zátěže (B1:30). Souběžné kontakty se uzavírají jako tranzitivní komponenta (B1:31). Výsledek je jeden trvalý `ImpactRecord` pro celou skupinu (B1:25, B1:33), druh `CommitRecord` z B2 (MB §2.1 bod 5, K6).
5. **Watermark na pokryté hranici** se drží, dokud kontakt není uzavřený (B1:24, B1:42). Dopad a přednárazový stav jsou dvě verze na tomtéž `WorldInstant`, seřazené kauzálně (MB §3.1, K7).
6. **Pozdní kontakt po publikaci** závislého stavu se nepřepisuje lokálně. Zastaví nové závislé commity a předá incident obnově z kauzálního řezu (B1:43; ADR-008).
7. **Pro samostatné ostrovy je `InteractionSpec.resultOwner` z B4 solver vybraný podle B1** (MB §7 K5; B4:22, B4:41).
8. **Zamítnuto:** region jako náhrada fyzikální autority a ostrov jako náhrada prostorového dělení (MB §4.1).

## Důsledky

- Přenos ostrova nese úplný stav solveru včetně manifoldů a warm-startu (`research/gpt/final_for_orchestrator.md:491-493`). Stav nezávislý na backendu řeší ADR-004 (INT-11).
- Migrace a merge soutěží o tentýž grant. Migrace během přípravy dopadu se odloží nebo zneplatní (B1:38-39).
- Interakce mezi nekompatibilními doménami vyžaduje vlastní kontrakt (B1:45, B4:41; ADR-014).
- Měření: pokrytí při měnících se trajektoriích, velikost halo, výkon CCD (MB §5 C-06; B1:63). Žádná hodnota není změřena.

## Stav

**Proposed.** PE-006 je ve Final §7 „Conditional“, PE-017 „Needs research“ (`research/gpt/final_for_orchestrator.md:812`, `:823`). OQ-06 v UD doporučuje jednoznačnou autoritu interakce a jeden výsledek s účinným časem (`decisions/USER_DECISIONS.md:32-37`). Hranice region/ostrov (R3) se ověří ve V3 (B1:88). Doporučení MB §4: PE-017 povýšit až po projití B1 V3.

## Zdroje

- `research/gpt/final_for_orchestrator.md:125-127`, `:204-221`, `:491-493`, `:540-545`, `:572-577`, `:598`, `:604`, `:637-659`, `:812`, `:823`, `:859-864`
- `research/gpt/gpt03.md:188`; `research/gpt/gpt04.md:1450-1458`
- B1:13-45, B1:63, B1:88; B2:15; B4:22, B4:41
- MB §2.1, §3.4, §4.1, §5, §6, §7, §8; `decisions/USER_DECISIONS.md:32-37`, `:132-137`, `:204`
