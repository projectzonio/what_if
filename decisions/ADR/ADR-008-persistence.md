# ADR-008: Perzistence a obnova

- **Stav:** Accepted — USER-009 (nulová ztráta potvrzených transakcí; spojitý stav na kauzální řez + replay; `decisions/USER_DECISIONS.md:17`); Proposed zůstává OQ-24 retence historie (`:139-144`) a kontrakt B2 do V5 (viz `## Stav`) · DECISION_LOG (`decisions/DECISION_LOG.md`): D-022; OQ-24 bez D
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-013, PE-019 (`decisions/PE_REGISTER.md`)
- **Rozpory:** C-09 distribuovaná obnova (`research/gpt/final_for_orchestrator.md:588-593`); INT-07 (`:603`)
- **Blokátor:** B2 (`architecture/blockers/B2-causal-recovery.md`, kandidátní kontrakt)
- **Validace:** V5 Determinismus a obnova — hlavní brána B2:105 (MB §9); benchmark Persistence (`research/gpt/final_for_orchestrator.md:893-905`)
- **Podklad:** MB §2, §3.8, §3.10, §5 (C-09)

## Kontext

- Journal mutací nemůže být úplným záznamem každé numerické operace spojité simulace (`research/gpt/final_for_orchestrator.md:343`).
- Obnova přes více regionů musí vrátit konzistentní kauzální řez. Obnova jednotlivých snapshotů regionů může vytvořit svět, který nikdy neexistoval (`research/gpt/final_for_orchestrator.md:353-359`, `:512-520`).
- C-09: směr je hybridní checkpoint + replay. Konstrukce řezu je kandidát B2 (MB §5 C-09; `research/gpt/final_for_orchestrator.md:588-593`).

## Rozhodnutí

0. **Cíle obnovy (Accepted — USER-009).** Potvrzené transakce (ekonomika, stavba, inventář) mají nulovou ztrátu po potvrzení trvanlivého zápisu. Průběžný fyzikální stav se smí vrátit na poslední konzistentní kauzální řez a přehrát vstupy (B2). Velikost okna obnovy určí měření V5; číslo se zatím nedává (`decisions/USER_DECISIONS.md:17`). Kde se potvrzuje ekonomická transakce, určuje USER-004 v ADR-013.

1. **Dva mechanismy.** Autoritativní journal (příkazy, mutace, převody, checkpointy, významné události) a doménové snapshoty s replayem pro spojitý stav. Žádný globální journal všech operací v plovoucí čárce (Final §3.6, `research/gpt/final_for_orchestrator.md:506-511`).
2. **Replay stojí na** neměnných událostech, verzovaných checkpointech, zaznamenaných externích vstupech, doménových záznamech, verzích solverů a modelů a tolerancích (`research/gpt/final_for_orchestrator.md:345-351`). Závazné diskrétní výstupy se při D2 obnovují ze záznamu, ne přepočtem (B2:28).
3. **Dva druhy checkpointu.** Runtime checkpoint pro rychlé obnovení kompatibilního runtime (stav solveru, kolize, RNG, čekající příkazy). Trvalý checkpoint pro dlouhodobé uložení a evoluci schématu, nezávislý na nedokumentovaném paměťovém layoutu fyzikální knihovny (`research/gpt/gpt07.md:810-847`).
4. **Jednotný trvalý záznam.** Každé autoritativní rozhodnutí je `CommitRecord` v `StreamKey = (HistoryKey, AuthorityKind, AuthorityId, Generation)` a `HistoryKey = (WorldId, BranchId)` (B2:15-16; MB §2.1 body 1, 2, 5; K1, K2, K6).
5. **Kauzální řez (kandidát B2):** `HistoryKey/StreamKey/Position`, `CommitRecord`, `AuthorityState`, `Checkpoint/DomainProgress`, `BoundaryMessage`, `RecoveryCut` (B2:13-20). Řez vzniká uzávěrem spodní meze `L` do pevného bodu `Required` a hledá se v intervalu `Required ≤ Cut ≤ U` (B2:35-37). Aktivace proběhne jediným podmíněným řídicím commitem (B2:39).
6. **Fail-closed.** Bez prokazatelného řezu zůstanou dotčené autority nedostupné (MB §3.8; B2:50-52). Watermark regionu se při obnově nesnižuje (B2:25, B2:39; `research/gpt/final_for_orchestrator.md:520`).
7. **Fork** vzniká z ověřeného řezu rodiče jako sjednocený `ForkRecord` (MB §3.10, K4; B2:56; B4:67).

## Důsledky

- Commit a publikace vyžadují podmíněný commit proti aktuální epoše (MB §2.1 bod 6). Pořadí kroků fencingu při migraci je otevřené (K9, R7; ADR-009).
- Trvalý outbox `BoundaryMessage` vzniká společným commitem se send záznamem (B2:19).
- Retence detailní historie a historických profilů runtime je OQ-24. Neomezená kompatibilita se všemi historickými solvery se nepožaduje (`research/gpt/gpt07.md:1164-1170`).
- Benchmark Persistence: commit journalu a propustnost obnovy (`research/gpt/final_for_orchestrator.md:893-905`). Nezměřeno.

## Stav

**Accepted** — USER-009 (rozhodnuto orchestrátorem z delegace uživatele 2026-11-24, `decisions/USER_DECISIONS.md:17`; sekce USER-009 `:46-51`).

- **Accepted:** bod 0 — nulová ztráta potvrzených transakcí po trvanlivém zápisu; spojitý stav se vrací na kauzální řez a přehraje (B2). Okno obnovy: nezměřeno, určí V5.
- **Zůstává Proposed (conditional):** body 1–7 (konstrukce řezu, checkpointy, fork) jako kandidát B2 do projití V5. PE-013 je ve Final §7 „Needs research“ (`research/gpt/final_for_orchestrator.md:819`); MB §4 doporučuje PE-013 povýšit až po B2 V5.
- **Zůstává Proposed (uživatel):** OQ-24 retence historie — UD doporučuje odvodit ji z horizontu obnovy a reprodukovatelnosti (`decisions/USER_DECISIONS.md:139-144`).

## Otevřené body

- Šablona doporučovala „hybrid journal + snapshots“. Odpovídá to bodům 1–3 a Final §3.6.
- Úložiště journalu a snapshotů (technologie) není v `research/gpt` vybráno a patří k benchmarku Persistence.

## Zdroje

- `research/gpt/final_for_orchestrator.md:343-359`, `:506-520`, `:588-593`, `:603`, `:819`, `:893-905`
- `research/gpt/gpt07.md:810-847`, `:1164-1170`
- B2:13-20, B2:25-28, B2:35-39, B2:50-56, B2:105; B4:67
- MB §2.1, §3.8, §3.10, §5, §7, §9; `decisions/USER_DECISIONS.md:17`, `:46-51`, `:139-144`
