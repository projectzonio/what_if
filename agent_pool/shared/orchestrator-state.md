# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-11-29 (orchestrátor Claude Opus 5.5, převzetí po Gemini sérii WI-030..053):** Uživatel hlásí, že Dílna prakticky nefunguje (tlačítka bez odezvy, žádná zpětná vazba, jednotka neměří, dashboard odmítá spojení, chybí světla/žaluzie) a že Gemini pipeline ukázala nedostatky prostředí. Průzkum pěti read-only subagenty (PD-008) + vlastní ověření: `research/claude/env-gaps-20261129.md`.
- **Hlavní nález:** acceptance série WI-038..053 nikdy nežádala akci cestou hráče; v jízdě uživatele 2026-11-28 (`local_tools/workshop-lab/runs/20261128-221958/player.log`) nepřišel z UI ani jeden POST (kurzor zamčený do Tab, `WorkshopBootstrap.cs:79`; UI akce se nelogují). Observer čte jen grow-LED běh, Home Sim se nečte, server nemá MQTT.
- **Rozhodnutí zapsaná:** PD-008 (subagenti pro orchestraci, uživatel), PD-009 (funkční akceptace — návrh orchestrátora, čeká na potvrzení), AGENTS.md jedna věta o PD-008/PD-009. Verdikty 2026-11-28 (elektro, R1–R3, priorita, WI-017) přeneseny doslova do `decisions/USER_DECISIONS.md` (sekce „Odpovědi uživatele 2026-11-28“), dnešní zadání v sekci 2026-11-29.
- **Nové tickety (fáze W3 + W2):** WI-054 paměťová vrstva/cleanup, WI-055 QA prostředí + oracle + `wi-qa`, WI-056 příkazová konzole (čeká na WI-055), WI-057 research telemetrie/zařízení, WI-058/059/060 elektro R1/R2/R3 (research).
- **Předáno (`pool.py handoff`, nic nespuštěno):** WI-054 (`D:/workspace/what_if-worktrees/claude-WI-054`, sonnet/high, runner claude) a WI-055 (`claude-WI-055`, sonnet/high, runner claude, GPU). Runner Claude kvůli výroku uživatele o slabých výsledcích Gemini — čeká na potvrzení.
- **WI-017:** cesty race_game ve vlastnictví dostaly předponu `../race_game/` (falešný překryv v `pool.py next`); ticket dál stojí se stopkou (uživatel 2026-11-28).
- **Paměť relace:** `D:/workspace/.claude-memory/D--workspace-what-if/` byla prázdná; založeny `feedback-orchestrator-subagents.md`, `feedback-dev-feedback-surfaces.md`, `MEMORY.md`. Sloučení se starými poznámkami v `D--workspace/` dělá WI-054.

## Stav poolu
- `in_progress`/queued: WI-054, WI-055. `todo`: WI-056 (dep WI-055), WI-057, WI-058, WI-059 (dep WI-058), WI-060 — research čeká na volný slot (PD-005: 2 implementační = plno).
- `review`: WI-017 (stopka). `blocked`: WI-008 (zrušen), WI-043 (elektro GATE prošel 2026-11-28; rozpad E1–E4 až z výstupů WI-058..060).

## Decisions inbox (user)
1. **PD-009** funkční akceptace (výsledkový test cestou hráče, PASS/FAIL/INVALID RUN, reviewer ho spouští sám) — potvrdit/upravit.
2. **Runner** pro W3 tickety Claude místo agy — potvrdit.
3. **Sada příkazů konzole** (WI-056 brief, tabulka `//help`, `//units`, `//spawn`, `//remove`, `//link`, `//unlink`, `//assign`, `//values`, `//dash`, `//log`, `//tp`, `//panel`) — co přidat/změnit, význam „přiřazení funkce“.
4. **`local_tools/workshop-lab/play.ps1`** — smí WI-055 převzít jeho logiku do repo `tools/whatif-workshop/run-lab.ps1`?
5. **race_game cesty a NightRacer testy** v what_if (follow-ups 2026-11-29) — sdílené úložiště vs. odstranění; KN5 část ven.
6. Trvající: ADR-017 bod 3 → `Accepted`?; WI-017 rework až po stopce; souhlas se stažením manuálů SolaX pro WI-058 (C7); otevřené body z dřívějška (datová páteř `zonio:261`, CC0 dat Dílny, katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016).

## Pending from the user
- Spuštění workerů WI-054 a WI-055 (prompty v `agent_pool/shared/prompts/WI-054.md`, `WI-055.md`).
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně.
- Disk C: (PD-007): nezapisovat, nemazat; `TEMP`/`TMP`/`TMPDIR` jen per proces na `<worktree>/artifacts/tmp/temp`.

## Next step
1. Review WI-054 / WI-055 podle `wi-orchestrator` §1; u WI-055 **spusť `run-lab.ps1 -Oracle` sám** (PD-009) a prohlédni screenshot, čísla z logu workera nestačí.
2. Po WI-055 `done`: doplň do `wi-orchestrator` odkaz na `wi-qa` (pokud ho WI-054 nedal), aktualizuj `wiki/entity/workshop.md` (`sources:` run-lab/oracle/RequestLog/WorkshopUiLog) a předej WI-056.
3. Při volném slotu předej research WI-057 + WI-058 + WI-060 (1 slot = 3 research).
4. Na konci relace spusť `wi-cleanup` audit (po WI-054) a přepiš tento soubor.
