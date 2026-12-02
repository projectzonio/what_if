# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~03:00 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-070 + WI-071):**
- **WI-071 → done** (merge, approve, review `agent_pool/shared/reviews/WI-071.md`): reviewer sám `rag-query` na 4 holé názvy typů → definující `.cs` #1; eval 81/81 (po wiki případu 83/83); check 44/44, hygiene 0. Wiki [[rag-knowledge-tools]] § holý název typu, [[workshop-qa-lab]] runner `zonio-preflight-selftest`.
- **WI-070 → done** (merge, approve, review `agent_pool/shared/reviews/WI-070.md`): build workera byl **starší než zdroj** (DLL 02:04 < `WorkshopHud.cs` 02:11) → reviewer přebuildoval, oracle `console-basic.json` PASS 37/37 (screenshot: konzole bez nápovědy WASD), A/B/A gen0 94/113, 96/111 → 20/23 (−79 %), P95 bez regrese; check 42/42, hygiene 0. Wiki [[workshop-client]] § HUD, backlink [[workshop-console]]. gen0=gen1=gen2 v `frametime.json` = Boehm GC (ne chyba).
- Nové a předané: **WI-073** (otisk zdrojů z `build-client.ps1`, lab/měření odmítne starý build; sonnet/medium, GPU krátce) a **WI-074** (RG-207 `SurfaceSector.Sample` timing: nejlepší ze 3 mediánů, práh 1,5 ms beze změny; sonnet/low, bez GPU). Oba `handoff` + `launch-line`.

## Stav poolu
- `in_progress` (předáno, 2 workery = strop): WI-073 (GPU), WI-074. `review`: WI-065 (PASS, čeká na WI-064), WI-064 (čeká na ZONIO-REQ-001), WI-017 (stopka uživatele 2026-11-28).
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
1. Review WI-073: reviewer sám `build-client.ps1` → `run-lab.ps1 -DryRun` (ok, otisk v `run-info.json`); přidej komentář do `WorkshopHud.cs` bez buildu → `run-lab -DryRun` INVALID RUN se jménem souboru, vrať; `measure-reality1.ps1` řádek `Build stamp: … ok`; check (+1 runner), hygiene, branch-scope. Wiki [[workshop-qa-lab]] `sources:` + `build-stamp.ps1`, `test-build-stamp.ps1`, `build-client.ps1`; řádek v `wi-qa`.
2. Review WI-074: `check.ps1` se souběžnou zátěží (druhý `dotnet run` Surface.Tests ve smyčce) → RG-207 PASS, mediány ve výstupu; mutant prahu 0,01 → FAIL. Wiki [[what-if-planet-surface]] poznámka o metodě.
3. Po opravě ZONIO-REQ-001 (dá vědět uživatel/AI dohled): WI-064 rework — živý `telemetry-check.ps1` (light ON/OFF `ok`) + throttle WS acc. 4; merge + approve, PROTOCOL-v0, wiki `workshop-units.md`, oprava `research/claude/wi057-zonio-unit-telemetry.md:67`. Pak hned **merge + approve WI-065** (review hotová; předmergovat `main` — od té doby přibyly WI-070 `WorkshopHud.cs`/`ElevatorPanel.cs`, WI-073 nástroje — a zopakovat check + oracle), oprava `console-basic.json:43`, uvolnit WI-066 a WI-072 (sdílí ConsoleActions/registr — zkontroluj ownership). Po WI-072 změřit `ElevatorPanel` u dveří (follow-up).
4. WI-043 rozpad (E1/E2/E-FVE/E-SOLAX/E3/E4) až po validaci uživatele; zdroje WI-058 §4, WI-059 §4, WI-060 §5.
5. Další follow-upy (`agent_pool/shared/follow-ups.md`): flaky `ZonioObserverTests.cs:142` a `DashboardProbe` loopback až po merge WI-064 (sdílené soubory), retained zprávy fw-lab, nit `rag-query.js` dvojí `search` v exports, úklid worktree hotových ticketů (WI-054..063, WI-067..071; `wi-cleanup`, junctiony v `shared-assets` nemazat).
6. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
