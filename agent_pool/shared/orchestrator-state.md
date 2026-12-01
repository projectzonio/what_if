# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~00:45 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-067 rework + WI-064):**
- **WI-067 `done`** (merge `44379ac` + approve, review `agent_pool/shared/reviews/WI-067.md`): `zonio-preflight.ps1` (env IP vs. `.env`, `tcp_refused` z tabulky listenerů, TLS, 401/403, `mqttBroker`), `run-lab -Upstream mock` na `/ai/v1/health`, `-MockReadOnly`, `lab-oracle` reality2. Reviewer sám: test 37/37, živě bez stacku `tcp_refused`, oracle přes mock s klientem z `claude-WI-056/artifacts/wi015/build` (console-basic 37 kroků PASS, console-readonly 20 PASS), check 40/40 (1. běh flaky `ZonioObserverTests.cs:142` pod zátěží → follow-up), hygiene. Wiki `workshop.md` + RAG případ `workshop-zonio-preflight` (69/69).
- **WI-064 `review`, čeká na uživatele** (review `agent_pool/shared/reviews/WI-064.md`, větev NEmergovaná): server telemetrie + control hotové a ověřené (weather `temp=25.5 ok`, stale 11,7 s, INVALID RUN bez upstreamu, 0× 5xx, mutant `plain=null→0` shozen, check 40/40). FAIL acc. 1/3 jen na `light`: fw-lab tap (`zonio_app/.../viz/server.mjs:323`) volá `decodeForDisplay` s deviceId 0, crypto v2 rodiny (light/blind/contact_c3/ambient_light) mají vlastní deviceId → `plain:null` → `unreadable`. Oprava je v `zonio_app` (z what_if read-only) nebo změna acceptance → uživatel. Acc. 4 throttle WS nezměřen → do dalšího kola. Research WI-057 §3.1 bod 4 (`:67`) se v tomhle mýlil.
- **Předány WI-069** (P1, push dopadu do briefu/promptu) a **WI-068** (P2, indexace + isStale + rozdělení `workshop.md`), oba sonnet/medium, bez GPU, worktree z `c5f0322`.

## Stav poolu
- `in_progress`/předané: WI-069, WI-068 (2 workery = strop). `review`: WI-064 (čeká na verdikt uživatele), WI-017 (stopka uživatele 2026-11-28).
- Čekají na závislost: WI-065 (WI-064), WI-066 (WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 z WI-058/059/060).

## Decisions inbox (user)
- **2026-12-01 ~22:50, uživatel (přes AI dohled), doslova: "A".** Verdikt WI-064: varianta A — zonio lane upraví tap fw-lab na deviceId instance (crypto v2 telemetrie čitelná); B ani C se nevolí. Odblokuj WI-065/066 podle A, založ/předej ticket pro zonio lane. Pokračuj bez ptaní.
- **Otevřeno 2026-12-02 (WI-064):** čitelná telemetrie crypto v2 rodin — A (doporučeno) zonio lane upraví tap fw-lab na deviceId instance; B server dešifruje sám (nedoporučeno); C změna acceptance (light = `unreadable`, schválit server teď, light po A). Na verdiktu závisí WI-065/066.
- **2026-12-01 ~21:00/21:10 (GraphRAG):** zpracováno (WI-068/069 předány).
- **2026-12-01 ~16:10/16:20 (směr Dílny):** zpracováno (`USER_DECISIONS.md` § „směr Dílny“). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, psaní, Esc zavře, kurzor se vrátí. Nález → follow-up pro WI-065.

## Pending from the user
- WI-064 verdikt A/B/C (výše).
- Otázky k rozpadu elektro research (jeden blok): WI-057 §7, WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV s Home Sim; role `SolaxSimulatorV5`), WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100`, stroj na Wi-Fi `172.20.10.5` → živý `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `node D:/workspace/zonio_app/tools/maintenance/sync-bench-ip.js --ip <ip>` dělá uživatel.
- `fw_twin_weather_c3.exe` chybí v `zonio_app/simulace/fw_twin_cpp/build` (info pro zonio lane).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-069 a WI-068, až doběhnou (`pool.py review-template WI-0xx`). WI-069: testy nad fixturami + `brief-graph-check.py WI-064` ukáže volající v `engine-unity/**`; pak zapiš `brief-graph-check.py`/fixtures do `sources:` `wiki/entity/rag-knowledge-tools.md`. WI-068: `evaluate_rag.py` bez regresí, žádný zdroj z `workshop.md` nevypadl, `lint-wiki.js` 0 fatal.
2. Po verdiktu uživatele k WI-064: A → ticket/požadavek do zonio lane (tap s deviceId), WI-064 zůstává v review do živého PASS; C → zapsat verdikt do `USER_DECISIONS.md`, upravit acceptance v `task_pool.json` (`pool.py validate` + `render`), v rework změřit throttle WS (acc. 4), pak merge + approve. Po merge: PROTOCOL-v0 (control, WS `zonio-unit-telemetry`, pole deskriptoru z outboxu WI-064), wiki telemetrie do stránky, kterou určí WI-068, oprava tvrzení WI-057 §3.1 bod 4.
3. Po WI-064 `done` → WI-065 (klient `//values`, `zonio-unit-telemetry` do `_zonioEvents`, follow-upy z WI-056: GC +30 %, popup, HUD) → WI-066.
4. Rozpad WI-043 (E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01) z WI-058 §4 / WI-059 §4 / WI-060 §5; WI-057 C/D až po §7.
5. Follow-upy (`agent_pool/shared/follow-ups.md`): `test-zonio-preflight.ps1` do `scripts/test.ps1`, flaky `ZonioObserverTests.cs:142`, `DashboardProbe` loopback refused, retained zprávy fw-lab, `build_seasonal_vegetation.py` na `store_paths`, `--store` u fetcherů, PROTOCOL-v0 (`/v0/log/tail`, `/v0/zonio/dashboard`), úklid worktree hotových ticketů (WI-054..063, WI-067; `wi-cleanup`, junctiony v `shared-assets` nemazat).
6. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
