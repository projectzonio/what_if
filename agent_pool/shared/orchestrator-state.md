# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~01:40 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-068 + WI-069 + verdikt A k WI-064):**
- **WI-068 `done`** (merge `02831de` + approve, review `agent_pool/shared/reviews/WI-068.md`): indexace (`engine-unity/WhatIf/...`, `rust/`, `research/` …, `.mjs`), `isStale` + `loadFreshGraph`, `expectedCodeCard`, `workshop.md` rozdělen na 6 dílčích stránek. Reviewer sám: check 41/41, hygiene, eval 75/75 (po wiki 76/76), staleness test, lint 0 fatal, 111/111 zdrojů zachováno. Wiki `rag-knowledge-tools.md` § WI-068, RAG případ `wi068-code-graph-freshness`.
- **WI-069 rework 1** (review `agent_pool/shared/reviews/WI-069.md`, brief § Rework 1): FAIL acc. 1 — hrany code-graphu jsou resolvované jen podle jména (`edge.to` = všechny symboly téhož jména), takže „volající“ pro WI-064 jsou šum (`Program.Check`, `Dispose` z fyzikálních testů). Návrh: hrana jen když `to` celé vlastněné nebo volající odkazuje na namespace cíle. Main mergnut do větve (`0bb9ae0`). Zbytek (determinismus, make-prompt, testy, gate) PASS.
- **Verdikt uživatele „A“ k WI-064 zpracován:** požadavek do zonio lane `agent_pool/shared/requests/ZONIO-REQ-001-fw-lab-tap-deviceid.md` (tap dnes `viz/server.mjs:332` bez deviceId; `zonio_app` nemá pool v supervisoru → nese uživatel/AI dohled). WI-064 zůstává `review`, větev nemergovaná. **WI-065 odblokován** („odblokuj WI-065/066“): závislost na WI-064 v poolu odebrána, větev WI-064 předmergována do `agent/claude/WI-065` (`6854924`), ownership + konzole (GC +30 %, popup `//log`).
- Předány: **WI-069 rework** (sonnet/medium, bez GPU) a **WI-065** (sonnet/high, GPU).

## Stav poolu
- `in_progress`/předané: WI-069 (rework), WI-065 (2 workery = strop). `review`: WI-064 (čeká na ZONIO-REQ-001), WI-017 (stopka uživatele 2026-11-28).
- Čeká na závislost: WI-066 (WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 z WI-058/059/060).

## Decisions inbox (user)
- **2026-12-01 ~22:50, uživatel (přes AI dohled), doslova: "A".** Zpracováno: ZONIO-REQ-001 + WI-065 odblokován (viz Resume). Doslova v `decisions/USER_DECISIONS.md`.
- **2026-12-01 ~21:00/21:10 (GraphRAG):** zpracováno (WI-068 done, WI-069 v reworku).
- **2026-12-01 ~16:10/16:20 (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, psaní, Esc zavře, kurzor se vrátí.

## Pending from the user
- ZONIO-REQ-001 předat zonio lane (oprava ve `zonio_app`, z what_if read-only).
- Otázky k rozpadu elektro research (jeden blok): WI-057 §7, WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV s Home Sim; role `SolaxSimulatorV5`), WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100` vs. Wi-Fi `172.20.10.5` → živý `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel.
- `fw_twin_weather_c3.exe` chybí v `zonio_app/simulace/fw_twin_cpp/build` (info pro zonio lane).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-069 rework: `brief-graph-check.py WI-064 --impact-only` 2× shodně; každý vypsaný volající musí odkazovat na `WhatIf.Workshop.Server` (ručně ověř); fixtura s víceznačným jménem; pak `brief-graph-check.py`, `test_brief_graph_check.py`, `fixtures/impact/**`, `make-prompt.py` do `sources:` `wiki/entity/rag-knowledge-tools.md` + `review-tools.md`.
2. Review WI-065: `branch-scope.py` ukáže soubory WI-064 jako nevlastněné — jsou z předmerge `6854924`, porovnávej proti `agent/claude/WI-064`, ne proti `main`. Oracle `console-values.json` na živém viz spusť sám (PD-009), `measure-reality1.ps1` P95 vs. WI-053, GC s konzolí. **WI-065 nemerguj před WI-064 `done`**; schválený WI-065 nech v `review` s poznámkou, nebo merguj obě v pořadí 064 → 065, až WI-064 projde.
3. Po opravě ZONIO-REQ-001 (dá vědět uživatel/AI dohled): WI-064 rework — živý `telemetry-check.ps1` (light ON/OFF `ok`) + měření throttle WS acc. 4 (zprávy/s na jednotku ≥ 30 s); pak merge + approve, PROTOCOL-v0 (control, WS `zonio-unit-telemetry`), wiki `workshop-units.md`, oprava `research/claude/wi057-zonio-unit-telemetry.md:67` ve wiki.
4. WI-066 po WI-065 (pool ho uvolní až po WI-065 `done`; jestli i jemu odebrat závislost podle verdiktu A, rozhodni po review WI-065).
5. Rozpad WI-043 (E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01) z WI-058 §4 / WI-059 §4 / WI-060 §5; WI-057 C/D až po §7.
6. Follow-upy (`agent_pool/shared/follow-ups.md`): nová sekce „Z review WI-068/WI-069“, `test-zonio-preflight.ps1` do `scripts/test.ps1`, flaky `ZonioObserverTests.cs:142`, `DashboardProbe` loopback, retained zprávy fw-lab, úklid worktree hotových ticketů (WI-054..063, WI-067, WI-068; `wi-cleanup`, junctiony v `shared-assets` nemazat).
7. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
