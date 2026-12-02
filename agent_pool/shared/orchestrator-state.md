# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~14:15 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-066):**
- **WI-066 → done** (merge `cd5c892`, approve `d89317d`, review `agent_pool/shared/reviews/WI-066.md`). Runner agy. Reviewer sám spustil: build `b979170d`, `console-dash.json` živě na viz PASS 24/24 + screenshot (karta weather, `Telemetrie: ok`, `temp = 18.5 °C`), mutant `WHATIF_ORACLE_MUTANT=dash-empty` FAIL (Card_0), `-Upstream none` INVALID RUN. Oracle bez upstreamu končí na `waitReady`, takže stav offline obrazovky reviewer ověřil vlastním ad-hoc scénářem (banner `UPSTREAM OFFLINE`, Esc vrátí zamčený kurzor). A/B/A `measure-reality1.ps1`: p95 +0,2 % / +2,8 %, gen0 beze změny. `compile-check.ps1` (v `tools/game-unity/`, worker ho nenašel) 0 chyb. Stěnový monitor vynechán (brief: volitelný).
- Main po merge: `check.ps1` padal 44/45 (`zonio-preflight-selftest`, zastaralý `artifacts/wi015/build`) → build zkopírován z worktree WI-066 (stejný otisk `b979170d`) → 45/45, hygiene 0.
- Wiki: nová [[workshop-dashboard]], backlinky z [[workshop-console]] a [[workshop]], index, log; RAG `wi066-dash` (eval 88/88), lint 0 fatal.
- **WI-072 předán** (sonnet medium, GPU; worktree `claude-WI-072` na `8805b33`, obsahuje WI-066). Do briefu doplněno: zachovat `ConsoleActions.SlotLabel`/`IsActive` (volá je dashboard), cesta `compile-check.ps1`, mutant přes env, mutant/none na finálním buildu.
- WI-017 beze změny (stopka uživatele 2026-11-28).

## Stav poolu
- `in_progress`/queued: WI-072 (handoff 2026-12-02 ~14:15).
- `review`: WI-017 (stopka uživatele 2026-11-28).
- `todo`: žádný jiný připravený ticket (`pool.py next` vrátil jen WI-072).
- `blocked`: WI-008 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu; rozpad E1–E4 z WI-058 §4 až po ní).

## Decisions inbox (user)
- **2026-12-02 ~12:30 (integrace zonio workflow):** zpracováno (`USER_DECISIONS.md`).
- **2026-12-01 ~22:50 „A“:** zpracováno (ZONIO-REQ-001 uzavřen 2026-12-02).
- **2026-12-01 ~21:00/21:10 (GraphRAG):** zpracováno (WI-068, WI-069 done).
- **2026-12-01 ~16:10/16:20 (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, psaní, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 (done): `//spawn weather`, `//control <unit> bme temp 18.5`, `//values <unit>` — hodnoty v popupu (štítek uvidíš až po WI-072).
- WI-066 (done): `//dash` v Dílně — celoobrazovkový přehled jednotek (hodnoty, kvalita, stav upstreamu), Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.

## Pending from the user
- Validace elektro návrhu (GATE WI-043) + otázky jedním blokem: WI-057 §7, WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV s Home Sim; role `SolaxSimulatorV5`), WI-060 §6.
- Informace: WI-065 acceptance 1 vedena jako VÝJIMKA (štítek mimo záběr; oprava WI-072). Námitka uživatele → vrátit.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100` vs. Wi-Fi → živý `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel (`-Upstream viz` funguje).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Po doběhnutí WI-072: review podle briefu — `build-client.ps1`, `console-values.json` živě na viz se screenshotem štítku uvnitř budovy, mutant „placement ignoruje slot“ (env `WHATIF_ORACLE_MUTANT`) FAIL, `-Upstream none` INVALID RUN, `console-values-light.json` PASS (relé ON/OFF), `console-dash.json` PASS (dashboard sdílí `ConsoleActions`); `compile-check.ps1` z `tools/game-unity/`. Po merge Unity ticketu obnov `artifacts/wi015/build` v main (kopie z worktree se stejným otiskem, nebo `build-client.ps1`), jinak check na main 44/45.
2. Po WI-072: změřit `ElevatorPanel` u dveří (`follow-ups.md`); zvážit ticket „oracle `console-dash-offline.json` + sjednocení `-OracleMutant`“ (`follow-ups.md` § „Z review WI-066“).
3. WI-043 rozpad (E1/E2/E-FVE/E-SOLAX/E3/E4) až po validaci uživatele; zdroje WI-058 §4, WI-059 §4, WI-060 §5.
4. Follow-upy (`agent_pool/shared/follow-ups.md` § „Z review WI-064 / WI-065 kolo 2“ a „Z review WI-066“): selftest závislý na `artifacts/wi015/build`, throttle bez unit testu, retained zprávy fw-lab, otisk před slotem v `measure-reality1*`, nit `rag-query.js`, úklid worktree hotových ticketů (WI-054..066, WI-067..071, WI-073, WI-074; `wi-cleanup`, junctiony v `shared-assets` nemazat — `git worktree remove` na junction smaže cíl).
5. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
