# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~13:30 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-017/WI-064/WI-065 + pokyn uživatele 12:30 „integrovat zonio workflow“):**
- **ZONIO-REQ-001 uzavřen:** zonio opravilo tap (simulace `8aadd31`) + link-bridge/world binding (`de94804`); postup požadavků do jiných repo nově vlastní `agent_pool/shared/requests/README.md` (rejstřík tam). Zonio agent nespawnut (nebylo co zapsat). Doslova + provedení: `decisions/USER_DECISIONS.md` § 2026-12-02 ~12:30.
- **WI-064 → done** (merge `2f629c8`, approve `5b6cb99`): reviewer sám `telemetry-check.ps1 -CheckStale` živě PASS (light OFF→ON ok, weather 25.5 ok, stale 13,3 s); WS změřen vlastním skriptem (max 1 zpráva/s/jednotku, min. mezera 1991 ms, 0× `zonio-units-delta`). PROTOCOL-v0 § 4 bod 6 + § 5 doplněn. Wiki [[workshop-units]] (telemetrie + ZONIO-REQ), RAG `wi064-unit-telemetry`.
- **WI-065 → done** (předmerge main `d850834`, approve `d7af226`): build + check 45/45, `console-values.json` PASS (screenshot popupu 18.5 °C), mutant FAIL, none INVALID RUN. `console-values-unreadable.json` teď FAIL (light čitelný) → nahrazení ve WI-072. `console-basic.json:43` opraven (main PASS 37/37). Wiki [[workshop-console]], RAG `wi065-values-control` (eval 87/87).
- Main checkout: klient přestavěn s otiskem (`artifacts/wi015/build`, stamp `b46733e2…`); bez něj padal `zonio-preflight-selftest` (follow-up).
- **WI-066 předán** (sonnet high, GPU; ownership + `ConsoleCommands.cs` jen registrace `//dash`). **WI-072** brief hotový (`agent_pool/shared/briefs/WI-072.md`, scope + `console-values-light.json`), `next` = WAIT jen kvůli jednomu GPU jobu.
- WI-017 beze změny (stopka uživatele 2026-11-28).

## Stav poolu
- `in_progress`/queued: WI-066 (handoff 2026-12-02 ~13:30, worktree `claude-WI-066`).
- `review`: WI-017 (stopka uživatele 2026-11-28).
- `todo`: WI-072 (připraven, čeká na GPU slot po WI-066).
- `blocked`: WI-008 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu; rozpad E1–E4 z WI-058 §4 až po ní).

## Decisions inbox (user)
- **2026-12-02 ~12:30 (integrace zonio workflow):** zpracováno (výše; `USER_DECISIONS.md`).
- **2026-12-01 ~22:50 „A“:** zpracováno (ZONIO-REQ-001 uzavřen 2026-12-02).
- **2026-12-01 ~21:00/21:10 (GraphRAG):** zpracováno (WI-068, WI-069 done).
- **2026-12-01 ~16:10/16:20 (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, psaní, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 (done): `//spawn weather`, `//control <unit> bme temp 18.5`, `//values <unit>` — hodnoty v popupu (štítek uvidíš až po WI-072).

## Pending from the user
- Validace elektro návrhu (GATE WI-043) + otázky jedním blokem: WI-057 §7, WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV s Home Sim; role `SolaxSimulatorV5`), WI-060 §6.
- Informace: WI-065 acceptance 1 vedena jako VÝJIMKA (štítek mimo záběr, jednotka na `(0,0,0)`; oprava WI-072). Námitka uživatele → vrátit.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100` vs. Wi-Fi → živý `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel (`-Upstream viz` funguje).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Po doběhnutí WI-066: review podle briefu (build-client, oracle `console-dash.json` živě, mutant, none, A/B/A `measure-reality1.ps1`), pak **handoff WI-072** (`pool.py next` → START, `pool.py handoff WI-072`, `launch-line … WI-072 --model sonnet --effort medium`). Pokud WI-066 skončí `blocked`, rozhodni podle briefu a WI-072 předej hned.
2. Po WI-072: review (`console-values.json` se screenshotem štítku uvnitř budovy, `console-values-light.json` PASS), změřit `ElevatorPanel` u dveří (`follow-ups.md`).
3. WI-043 rozpad (E1/E2/E-FVE/E-SOLAX/E3/E4) až po validaci uživatele; zdroje WI-058 §4, WI-059 §4, WI-060 §5.
4. Follow-upy (`agent_pool/shared/follow-ups.md` § „Z review WI-064 / WI-065 kolo 2“): selftest závislý na `artifacts/wi015/build`, throttle bez unit testu, retained zprávy fw-lab, otisk před slotem v `measure-reality1*`, nit `rag-query.js`, úklid worktree hotových ticketů (WI-054..065, WI-067..071, WI-073, WI-074; `wi-cleanup`, junctiony v `shared-assets` nemazat — `git worktree remove` na junction smaže cíl).
5. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
