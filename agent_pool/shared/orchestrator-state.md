# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-01 ~23:00 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-056 + WI-067 + GraphRAG pokyny):**
- **WI-056 `done`** (merge + approve, review `agent_pool/shared/reviews/WI-056.md`): konzole Dílny vlevo dole, pravé panely zrušeny, `GET /v0/log/tail`, oracle `console-*.json`. Reviewer sám: přebuild klienta, 8 oracle běhů (basic PASS, mutant FAIL, none INVALID, reality2/beacon/readonly/keys/links PASS), check 40/40, hygiene, compile-check 0, **A/B/A P95** main vs WI-056 +4,4 % / +1,0 % (gen0 GC +30 % → follow-up). Brief měl dva výčty ownership (branch-scope FAIL) — opraven.
- **WI-067 `in_progress` (Rework 1)**: FAIL acc. 2 — Windows vrací `ConnectionRefused` na zavřený loopback port až po ~2,05 s (měřeno), preflight s timeoutem 2000 ms hlásí `tcp_timeout`. Rework: tabulka listenerů, MQTT broker probe, run-lab `-Upstream mock` (`/ai/v1/state` neexistuje), `-MockReadOnly`, `lab-oracle.ps1:62`, aliasy mutantů; ověření bez GPU. Review `agent_pool/shared/reviews/WI-067.md`.
- **WI-064 předán** (sonnet/high, bez GPU): per-unit telemetrie + control endpoint; brief `Prepared handoff — 2026-12-01 ~23:00`.
- **GraphRAG pokyny uživatele (21:00/21:10) zpracovány:** research zkopírován do `research/claude/graphrag-research-20261201.md`, defekty ověřeny v kódu; tickety **WI-068** (P2, indexace + isStale + eval + rozdělení `workshop.md`) a **WI-069** (P1, push dopadu do briefu/promptu); povinný krok `code-graph-cs.js <Symbol>` před editací kódu v `wi-worker/SKILL.md` Start 4 + `worker-start.md`/`worker-rework.md`. Audit PASS.
- Wiki: nová `wiki/entity/workshop-console.md`, `workshop.md` bez zdrojů smazaných panelů, `agent-skills` backlink, index/log; lint 0 fatal, RAG 68/68.

## Stav poolu
- `in_progress`: WI-067 (rework), WI-064 předán (2 workery = strop supervizoru). `review`: WI-017 (stopka uživatele 2026-11-28).
- `todo` připravené: WI-069 (P1, brief hotový, chybí `Prepared handoff`), WI-068 (P2, brief hotový). Čekají na závislost: WI-065 (WI-064 + WI-056), WI-066 (WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 z WI-058/059/060).

## Decisions inbox (user)
- **2026-12-01 ~21:00 + ~21:10, uživatel (přes AI dohled), GraphRAG:** zpracováno touto relací (tickety WI-068/069, krok code-graph ve worker skillu a promptech). Verdikt: textový RAG jen údržba, investice do deterministického grafu dopadu a push kontextu; žádné vektorové/LLM vrstvy.
- **2026-12-01 ~16:10/16:20, uživatel (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“, WI-056/064–067). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05, uživatel:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — žádný předaný ticket na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, psaní do řádku, Esc zavře, kurzor se vrátí; oracle volá stejné metody, ne OS vstup. Nic na tom nezávisí; nález → follow-up pro WI-065.

## Pending from the user
- Otázky k rozpadu elektro research (jeden blok): WI-057 §7 (rodiny zařízení, Home Sim live/dry, žaluzie — blokuje WI-057 C/D), WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV při společném běhu s Home Sim; role `SolaxSimulatorV5` po E-SOLAX), WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100`, stroj na Wi-Fi `172.20.10.5` → živý `run-lab -Upstream zonio` padá na preflightu; přepis `node D:/workspace/zonio_app/tools/maintenance/sync-bench-ip.js --ip <ip>` dělá uživatel.
- `polyhaven-gravel_ground_01`: data chybí na stroji → re-fetch (stahování) jen se souhlasem.
- Záloha binárek `D:/workspace/shared-assets` (není na GitHubu) — fáze 2 ADR-018.
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně. Disk C: (PD-007) nic.

## Next step
1. Review WI-067 (rework) a WI-064, až je supervizor doběhne: `pool.py review-template WI-0xx > agent_pool/shared/reviews/WI-0xx.md`. WI-067: sám `zonio-preflight.ps1 -Phase post` bez stacku → musí `tcp_refused`; `run-lab -Upstream mock -Oracle console-basic.json` (klient na main postaven 2026-12-01 21:5x z WI-055 stavu — přebuild z main po WI-056); `zonio_app` status před/po. WI-064: `telemetry-check.ps1` PASS na viz, INVALID bez upstreamu, mutant parseru FAIL.
2. Po uvolnění slotu handoff **WI-069** (sonnet/medium, bez GPU; doplnit `## Prepared handoff` + `brief-graph-check.py WI-069`), pak WI-068 (sonnet/medium). WI-068 rozděluje `wiki/entity/workshop.md` — nepouštět souběžně s ticketem, který po review mění wiki Dílny (orchestrátor wiki po review WI-064 zapíše dřív).
3. Po WI-064 → WI-065 (klient: `//values` telemetrie + follow-upy z review WI-056: GC +30 %, přetékající popup, překryv HUD nápovědy) → WI-066.
4. Rozpad WI-043 (E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01) z WI-058 §4 / WI-059 §4 / WI-060 §5; otázky uživatele jedním blokem; WI-057 C/D až po §7.
5. Follow-upy: `build_seasonal_vegetation.py` na `store_paths`, `--store` u fetcherů, `wi-qa-run` subagent, T20, zbytky KN5, PROTOCOL-v0 (`/v0/log/tail`, `/v0/zonio/dashboard`), úklid worktree hotových ticketů (WI-054/055/056/057/058/059/060/061/062/063; `wi-cleanup`, junctiony v `shared-assets` nemazat).
6. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
