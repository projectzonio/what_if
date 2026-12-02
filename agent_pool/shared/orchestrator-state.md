# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~02:30 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-069 rework 1 + WI-065):** obě vráceny, commit `554fb78`, main předmergován do obou větví (`9dd11bf`, `2de6047`).
- **WI-069 → Rework 2** (review `agent_pool/shared/reviews/WI-069.md` § Review Rework 1, brief § Rework 2): pravidla (a)/(b) implementována přesně, ale `WI-064 --impact-only` vypíše 3 BCL volání `GetString` (`Limits.cs:102`, `AgentTransport.cs:110`, `Fsb5.cs:130`) bez odkazu na `WhatIf.Workshop.Server`. Chyba byla v mém zadání (pravidlo (a) „celé `to` vlastněné“ nic nedokazuje, graf nezná BCL). Nově: cíl s namespace jen přes odkaz na namespace; bez namespace jen celé `to` vlastněné + stejný projektový adresář. Testy 8/8 OK, determinismus OK. Předán **opus/high** (druhý rework), bez GPU.
- **WI-065 → Rework 1** (review `agent_pool/shared/reviews/WI-065.md`, brief § Rework 1): oracle `console-values.json` nemá krok „nastavení teploty přes server control“ (výmluva na `WorkshopAutomation.cs` neplatí — `ConsoleCommands.cs` je v ownership → `//control <unit> bme temp 22.5`); gen0 GC 110/124 vs WI-056 85/98 bez A/B/A a bez nalezeného zdroje; unreadable živě přes `//spawn light` (scénář `console-values-unreadable.json`). Scope vlastního diffu PASS (FAIL `branch-scope` = jen předmerge WI-064). Předán **sonnet/high**, GPU (Unity).

## Stav poolu
- `in_progress` (rework, 2 workery = strop): WI-069, WI-065. `review`: WI-064 (čeká na ZONIO-REQ-001), WI-017 (stopka uživatele 2026-11-28).
- Čeká na závislost: WI-066 (WI-065).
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
- ZONIO-REQ-001 předat zonio lane (oprava ve `zonio_app`, z what_if read-only).
- Otázky k rozpadu elektro research (jeden blok): WI-057 §7, WI-058 §5, WI-059 §5 (baterie `per_inverter` vs `shared_virtual`; autorita PV s Home Sim; role `SolaxSimulatorV5`), WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100` vs. Wi-Fi `172.20.10.5` → živý `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel.
- `fw_twin_weather_c3.exe` chybí v `zonio_app/simulace/fw_twin_cpp/build` (info pro zonio lane).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-069 rework 2: `test_brief_graph_check.py`, `brief-graph-check.py WI-064 --impact-only` 2× shodně, `Select-String WhatIf.Workshop.Server` na každém vypsaném souboru (očekávám 0 vypsaných), check, hygiene. Po PASS merge + approve; wiki `sources:` `wiki/entity/rag-knowledge-tools.md` + `review-tools.md` (`brief-graph-check.py`, test, `fixtures/impact/**`, `make-prompt.py`), RAG případ.
2. Review WI-065 rework: oracle `console-values.json` + `console-values-unreadable.json` na živém viz spusť sám (PD-009, GPU), mutant FAIL, `-Upstream none` INVALID RUN, A/B/A gen0/P95 z outboxu porovnej. `branch-scope` FAIL na `src/WhatIf.Workshop.Server/*` = předmerge WI-064 (porovnávej `6854924..HEAD`). **WI-065 nemerguj před WI-064 `done`**; schválený nech v `review` s poznámkou, nebo merguj 064 → 065. Po merge opravit `oracle/console-basic.json:43` (starý zástupný text `//values`).
3. Po opravě ZONIO-REQ-001 (dá vědět uživatel/AI dohled): WI-064 rework — živý `telemetry-check.ps1` (light ON/OFF `ok`) + throttle WS acc. 4; pak merge + approve, PROTOCOL-v0, wiki `workshop-units.md`, oprava `research/claude/wi057-zonio-unit-telemetry.md:67` ve wiki. Scénář `console-values-unreadable.json` pak přestane platit (light bude `ok`).
4. WI-066 po WI-065 (jestli mu odebrat závislost podle verdiktu A, rozhodni po review WI-065).
5. Rozpad WI-043 (E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01) z WI-058 §4 / WI-059 §4 / WI-060 §5; WI-057 C/D až po §7.
6. Follow-upy (`agent_pool/shared/follow-ups.md`): nová sekce „Z review WI-068/WI-069“, `test-zonio-preflight.ps1` do `scripts/test.ps1`, flaky `ZonioObserverTests.cs:142`, `DashboardProbe` loopback, retained zprávy fw-lab, úklid worktree hotových ticketů (WI-054..063, WI-067, WI-068; `wi-cleanup`, junctiony v `shared-assets` nemazat).
7. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
