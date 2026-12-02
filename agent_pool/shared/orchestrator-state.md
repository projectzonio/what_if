# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~03:30 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-073 + WI-074):**
- **WI-073 → done** (merge `0a16fd5`, approve, review `agent_pool/shared/reviews/WI-073.md`): reviewer sám `build-client.ps1` (91 s, otisk `d41c3842…`), `run-lab -DryRun` ok → komentář ve `WorkshopHud.cs` exit 3 se jménem souboru → revert ok; ostrý `-NoBuild` stale exit 3 bez spuštěných procesů; `measure-reality1*` stale = throw, s čerstvým buildem `Build stamp: … ok`. check 45/45, hygiene 0. Wiki [[workshop-qa-lab]] § Otisk zdrojů klienta, backlink [[workshop-client]], RAG `wi073-build-stamp` (eval 84/84).
- **WI-074 → rework 1** (sonnet/low): retry kód správný a pod souběžnou zátěží funguje (WI-073 stará metoda FAIL `median=1,501 ms`, WI-074 PASS ve stejné chvíli), ale `Check` tiskne detail jen při FAIL → mediány na zeleném běhu nejsou vidět a v outboxu chybí mediány z řízené zátěže (acceptance 1+2). Brief § Rework 1: vždy tištěný řádek `INFO RG-207 …`, 3× check se smyčkou `dotnet run` Surface.Tests, mediány z `artifacts/tmp/test-logs/WhatIf.Planet.Surface.Tests.log`. `main` vmergován do větve (`92926c0`), prompt `WI-074-rework.md` + launch-line.

## Stav poolu
- `in_progress` (předáno): WI-074 rework 1 (1 worker; druhý slot prázdný — `pool.py next`: nic připraveno). `review`: WI-065 (PASS, čeká na WI-064), WI-064 (čeká na ZONIO-REQ-001), WI-017 (stopka uživatele 2026-11-28).
- Čeká na závislost: WI-066, WI-072 (obě WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu; rozpad E1–E4 z WI-058 §4 až po ní).

## Decisions inbox (user)
- **2026-12-01 ~22:50, uživatel (přes AI dohled), doslova: "A".** Zpracováno: ZONIO-REQ-001 + WI-065 odblokován. Doslova v `decisions/USER_DECISIONS.md`.
- **2026-12-01 ~21:00/21:10 (GraphRAG):** zpracováno (WI-068, WI-069 done).
- **2026-12-01 ~16:10/16:20 (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, psaní, Esc zavře, kurzor se vrátí. Od WI-070 navíc: při otevřené konzoli zmizí spodní nápověda WASD, po zavření se vrátí.

## Pending from the user
- ZONIO-REQ-001 předat zonio lane (oprava ve `zonio_app`, z what_if read-only) — blokuje WI-064 → WI-065 → WI-066/WI-072.
- Validace elektro návrhu (GATE WI-043) + otázky jedním blokem: WI-057 §7, WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV s Home Sim; role `SolaxSimulatorV5`), WI-060 §6.
- Informace: WI-065 acceptance 1 vedena jako VÝJIMKA (štítek není ve screenshotu, jednotka na `(0,0,0)`; oprava WI-072). Námitka uživatele → vrátit.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100` vs. Wi-Fi `172.20.10.5` → živý `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel.
- `fw_twin_weather_c3.exe` chybí v `zonio_app/simulace/fw_twin_cpp/build` (info pro zonio lane).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-074 rework 1: `branch-scope.py`, outbox má 3 mediány pod řízenou zátěží; reviewer sám spustí `check.ps1` ve worktree a souběžně smyčku `dotnet run --project tests/WhatIf.Planet.Surface.Tests -c Release --no-build` → RG-207 PASS a řádek `INFO RG-207 … medians=…` v `artifacts/tmp/test-logs/WhatIf.Planet.Surface.Tests.log`; hygiene. Merge + approve (review do `agent_pool/shared/reviews/WI-074.md`, uveď i reprodukci z této relace: stará metoda 1,501 ms FAIL vs. retry PASS). Wiki [[what-if-planet-surface]] poznámka o metodě (nejlepší ze 3 mediánů, práh 1,5 ms návrh, nezměřeno na cílovém HW) + RAG případ; follow-up `follow-ups.md:152` označit hotový.
2. Po opravě ZONIO-REQ-001 (dá vědět uživatel/AI dohled): WI-064 rework — živý `telemetry-check.ps1` (light ON/OFF `ok`) + throttle WS acc. 4; merge + approve, PROTOCOL-v0, wiki `workshop-units.md`, oprava `research/claude/wi057-zonio-unit-telemetry.md:67`. Pak hned **merge + approve WI-065** (review hotová; předmergovat `main` — od té doby WI-070 `WorkshopHud.cs`/`ElevatorPanel.cs`, WI-073 otisk buildu: před oracle **`build-client.ps1`**, jinak INVALID RUN — a zopakovat check + oracle), oprava `console-basic.json:43`, uvolnit WI-066 a WI-072 (sdílí ConsoleActions/registr — zkontroluj ownership). Po WI-072 změřit `ElevatorPanel` u dveří.
3. WI-043 rozpad (E1/E2/E-FVE/E-SOLAX/E3/E4) až po validaci uživatele; zdroje WI-058 §4, WI-059 §4, WI-060 §5.
4. Follow-upy (`agent_pool/shared/follow-ups.md`): otisk před slotem v `measure-reality1*` (nový), flaky `ZonioObserverTests.cs:142` a `DashboardProbe` až po merge WI-064, retained zprávy fw-lab, nit `rag-query.js` dvojí `search`, úklid worktree hotových ticketů (WI-054..063, WI-067..071, WI-073; `wi-cleanup`, junctiony v `shared-assets` nemazat).
5. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
