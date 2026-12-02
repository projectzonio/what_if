# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~02:00 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-069 rework 2 + WI-065 rework 1):**
- **WI-069 → done** (merge `063deac`, approve, review `agent_pool/shared/reviews/WI-069.md`): `WI-064 --impact-only` 0 vypsaných (správně, ověřeno grepem), WI-056/WI-047 reálné volající. Wiki [[rag-knowledge-tools]] § Impact, RAG případ `wi069-impact-owned-paths` (77/77).
- **WI-065 → PASS, zůstává `review`** (review `agent_pool/shared/reviews/WI-065.md`): reviewer sám `console-values.json` PASS (control 22.5→18.5), unreadable PASS, mutant FAIL, `-Upstream none` INVALID RUN, measure B 3.331/96, 2.841/113 = shodné s A/B/A workera; check 41/41, hygiene 0. Acceptance 1 = VÝJIMKA (štítek nejde vyfotit, jednotka na `(0,0,0)` → WI-072). **Merge + approve až po WI-064 `done`** (větev nese neschválený server WI-064).
- Nové tickety: **WI-070** (HUD gen0 + nápověda přes konzoli, GPU, sonnet/high) a **WI-071** (rag-query holý symbol + preflight runner, sonnet/medium) — oba předány (`handoff`); **WI-072** (jednotka na slot, todo, závisí na WI-065).

## Stav poolu
- `in_progress` (předáno, 2 workery = strop): WI-070 (GPU), WI-071. `review`: WI-065 (PASS, čeká na WI-064), WI-064 (čeká na ZONIO-REQ-001), WI-017 (stopka uživatele 2026-11-28).
- Čeká na závislost: WI-066, WI-072 (obě WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 z WI-058/059/060).

## Decisions inbox (user)
- **2026-12-01 ~22:50, uživatel (přes AI dohled), doslova: "A".** Zpracováno: ZONIO-REQ-001 + WI-065 odblokován. Doslova v `decisions/USER_DECISIONS.md`.
- **2026-12-01 ~21:00/21:10 (GraphRAG):** zpracováno (WI-068 done, WI-069 v reworku 2).
- **2026-12-01 ~16:10/16:20 (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, psaní, Esc zavře, kurzor se vrátí.

## Pending from the user
- ZONIO-REQ-001 předat zonio lane (oprava ve `zonio_app`, z what_if read-only) — blokuje WI-064 → WI-065 → WI-066/WI-072.
- Informace: WI-065 acceptance 1 vedena jako VÝJIMKA (štítek není ve screenshotu, jednotka na `(0,0,0)`; náhradní důkaz UI log + popup; oprava WI-072). Námitka uživatele → vrátit.
- Otázky k rozpadu elektro research (jeden blok): WI-057 §7, WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV s Home Sim; role `SolaxSimulatorV5`), WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100` vs. Wi-Fi `172.20.10.5` → živý `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel.
- `fw_twin_weather_c3.exe` chybí v `zonio_app/simulace/fw_twin_cpp/build` (info pro zonio lane).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-070: oracle `console-basic.json` na živém viz (screenshot konzole bez nápovědy HUD), vlastní `measure-reality1.ps1` na větvi, porovnej bisect/A/B/A z outboxu; check, hygiene, branch-scope. Wiki [[workshop-client]] (gen0/HUD).
2. Review WI-071: `evaluate_rag.py` (vše pass), `rag-query.js --query ZonioControlClient|WorkshopBootstrap|ConsoleView --top 5` → definující `.cs` v top 5, `check.ps1` (+1 runner). Wiki [[rag-knowledge-tools]] `sources:` + nové soubory.
3. Po opravě ZONIO-REQ-001 (dá vědět uživatel/AI dohled): WI-064 rework — živý `telemetry-check.ps1` (light ON/OFF `ok`) + throttle WS acc. 4; merge + approve, PROTOCOL-v0, wiki `workshop-units.md`, oprava `research/claude/wi057-zonio-unit-telemetry.md:67`. Pak hned **merge + approve WI-065** (review hotová, jen `main` předmergovat a zopakovat check), oprava `console-basic.json:43`, uvolnit WI-066 a WI-072 (pozor: WI-072 a WI-066 sdílí ConsoleActions/registr — zkontroluj ownership).
4. Rozpad WI-043 (E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01) z WI-058 §4 / WI-059 §4 / WI-060 §5; WI-057 C/D až po §7.
5. Další follow-upy (`agent_pool/shared/follow-ups.md`): flaky `ZonioObserverTests.cs:142` a `DashboardProbe` loopback až po merge WI-064 (sdílené soubory), retained zprávy fw-lab, úklid worktree hotových ticketů (WI-054..063, WI-067..069; `wi-cleanup`, junctiony v `shared-assets` nemazat).
6. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
