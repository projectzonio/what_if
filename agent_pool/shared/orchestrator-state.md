# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-01 ~22:00 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-059 + WI-063):**
- **WI-059 `done`** (merge + approve, review `agent_pool/shared/reviews/WI-059.md`): plán upgradu FVE v Zonio sim (`research/claude/wi059-elektro-r2-zonio-fve-sim.md`, Z1–Z4). 7 citací ověřeno proti `zonio_app` a manuálům SolaX; nálezy N1–N3 (3 okrajové věty bez zdroje) → `follow-ups.md`, ne rework. `zonio_app` beze změny.
- **WI-063 `done`** (merge + approve, review `agent_pool/shared/reviews/WI-063.md`): úložiště `D:/workspace/shared-assets` fáze 1 (47 junctionů), `store_paths.py`, `link-store.ps1`, `verify-store.py`, hygiene pravidlo. Reviewer sám: link-store dry+ostrý = 47 ok, plný sha256 verify PASS 46 / MISSING 1 (`polyhaven-gravel_ground_01`), vlastní fixtura flip → FAIL, hygiene probe → FAIL, race_game status 0 řádků před i po, audit PASS bez výjimky.
- Wiki: `workshop-elektro` §5, `shared-asset-store` (status `implemented`, sources), `worldgen` backlink, index/log; lint 0 fatal, RAG 67/67, audit PASS.
- **Předáno:** WI-056 (sonnet/high, GPU, Dílna konzole) a WI-067 (sonnet/medium, bez GPU, preflight `-Upstream zonio`). Briefy mají `Prepared handoff — 2026-12-01 ~22:00` + Knowledge pointers.

## Stav poolu
- Fronta: WI-056, WI-067 (2 workery = strop supervizoru). `review`: WI-017 (stopka uživatele 2026-11-28).
- `todo` připravené: WI-064 (P1, WAIT — překryv `src/WhatIf.Workshop.Server/**` s WI-056). Čekají na závislost: WI-065 (WI-064 + WI-056), WI-066 (WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 z WI-058/059/060).

## Decisions inbox (user)
- **2026-12-01 ~21:00, uživatel (přes AI dohled), doslova:** "pipeline nepoužívá správně graphrag - D:\workspace\what_if\artifacts\tmp\graphrag-research-20261201.md". Výklad: (1) přečti research a ověř nálezy; (2) založ ticket(y) na opravu: build-rag-index.js (překlep cesty Unity "What If" -> "WhatIf", rust/research/integration do DEFAULT_INPUTS, .mjs/.cjs do TEXT_EXT), isStale pro code-graph, eval případy na Code graph karty, rozdělení wiki/entity/workshop.md (SOURCES_PER_PAGE=2 ořezává >80 sources); (3) doplň do worker-start.md, worker-rework.md a wi-worker/SKILL.md povinný krok před editací kódu: rag-query + code-graph-cs.js <Symbol>; (4) pokračování bez ptaní, pokud nic nespadá pod PD-001 uživatelských rozhodnutí.
- **2026-12-01 ~21:10, uživatel (přes AI dohled), doplněk:** research má novou **sekci 5 „Strategický závěr“** (přečti ji celou, orchestrátor ji ještě nečetl). Verdikt: textový RAG jen údržba (opravit defekty indexace z §2); investovat do deterministického grafu dopadu a do **push místo pull**: `brief-graph-check.py` / `make-prompt.py` mají při přípravě briefu samy vypsat pro vlastněné cesty volající/závislé soubory z `latest-code-graph.json` + související `reviews/*.md` a otevřené položky `follow-ups.md`. Nezavádět vektorové/LLM vrstvy; opakované bugy zastavují outcome testy a lintery (PD-009, `verify-hygiene.ps1`, `branch-scope.py`), ne víc textového kontextu. Zahrň do ticketů z bodu (2) předchozího pokynu (push v make-prompt je nejvyšší dopad).
- **2026-12-01 ~20:30, AI dohled (spojka):** restart supervizoru po limitu/výpadku — zpracováno minulou relací.
- **2026-12-01 ~16:10/16:20, uživatel (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“, WI-056/064–067). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05, uživatel:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — žádný předaný ticket na něm nezávisí.

## Pending from the user
- Otázky k rozpadu elektro research (jeden blok): WI-057 §7 (rodiny zařízení, Home Sim live/dry, žaluzie — blokuje WI-057 C/D), WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV při společném běhu s Home Sim; role `SolaxSimulatorV5` po E-SOLAX), WI-060 §6.
- `polyhaven-gravel_ground_01`: data chybí na stroji → re-fetch (stahování) jen se souhlasem.
- Záloha binárek `D:/workspace/shared-assets` (není na GitHubu) — fáze 2 ADR-018.
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně. Disk C: (PD-007) nic.

## Next step
1. Review dávky WI-056 + WI-067, až ji supervizor doběhne: `pool.py review-template WI-0xx > agent_pool/shared/reviews/WI-0xx.md`; WI-056 = oracle sám (skill `wi-qa`, `run-lab.ps1 -Upstream mock`, přebuild klienta), WI-067 = test preflightu na fixturách + `zonio_app` status beze změny.
2. Po WI-056 handoff **WI-064** (sonnet/high, bez GPU); pak WI-065 → WI-066.
3. Rozpad WI-043 (E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01) z WI-058 §4 / WI-059 §4 / WI-060 §5; otázky uživatele (Pending from the user) jedním blokem; WI-057 C/D až po odpovědi na §7.
4. Follow-upy: `build_seasonal_vegetation.py` na `store_paths`, `--store` u fetcherů, `wi-qa-run` subagent, T20, zbytky KN5, úklid worktree hotových ticketů (WI-054/055/057/058/059/060/061/062/063; `wi-cleanup`, junctiony v `shared-assets` nemazat).
5. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
