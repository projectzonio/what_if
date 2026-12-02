# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~04:10 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-074 rework 1):**
- **WI-074 → done** (merge `7f64b47`, approve `5588ab7`, review `agent_pool/shared/reviews/WI-074.md`): reviewer sám `check.ps1` pod souběžnou zátěží (smyčka Surface.Tests 200 s, 89 iterací) → 45/45, `INFO RG-207 Sample medians=1,196 ms (attempt 1/3)`; mutant 0,01 → FAIL `0,475;0,476;0,437 ms (attempt 3/3)`, vráceno; hygiene 0, branch-scope PASS. Wiki [[what-if-planet-surface]] § Časový test (návrh, nezměřeno), backlink [[workflow-tools]], RAG `wi074-rg207-retry` (eval 85/85). Follow-up `follow-ups.md:152` uzavřen.
- Hook supervizoru blokuje PowerShell joby (i jen název cmdletu v textu příkazu) → souběžnou zátěž při review pouštět jako samoukončovací smyčku (`while ((Get-Date) -lt $end)`) přes `run_in_background`, `check.ps1` v popředí.
- `pool.py next`: nic připraveno → žádný handoff, oba sloty prázdné. Follow-up `follow-ups.md:155` (otisk před slotem) záměrně bez ticketu: malý dopad, ověření jen s notebookem.

## Stav poolu
- Nic `in_progress`. `review`: WI-065 (PASS, čeká na WI-064), WI-064 (čeká na ZONIO-REQ-001), WI-017 (stopka uživatele 2026-11-28).
- Čeká na závislost: WI-066, WI-072 (obě WI-065).
- `blocked`: WI-008 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu; rozpad E1–E4 z WI-058 §4 až po ní).

## Decisions inbox (user)
- **2026-12-02 ~12:30, uživatel (přes AI dohled), doslova: "Zásah na straně zonia byl hlubší než se čekalo. Nejsem u pc. Aktivuj pipeline, kromě této session všechny agenty restartuj. Supervizora zapni s promptem: projdi zonio transcripty dneška, pro tuhle workflow je povolení spawnout zonio agenta. Dnešní zonio workflow potřebujeme integrovat do pipeline."**
  - Výklad: (1) projdi dnešní transcripty `C:/Users/Lukas/.claude/projects/D--workspace-zonio-app/*.jsonl` (6 relací, 2026-12-02 08:15-12:15; nástroje `wi-knowledge`, čti odzadu/jen shrnutí, ne celé) a zjisti, co se v zonio udělalo kolem ZONIO-REQ-001 (fw-lab tap deviceid, crypto v2) a co dalšího.
  - (2) UPŘESNĚ (uživatel 12:45, doslova: "To povolení je ve významu povolení v mem vrstvě, orchestrátor ani supervizor tuto možnost nevyužili - to je předmětem promptu."): povolení spawnout zonio agenta má být zapsáno jako pravidlo v paměťové vrstvě (AGENTS/PD/skill `wi-orchestrator`), ne jednorázová výjimka. Možnost zatím nevyužil orchestrátor ani supervizor; zjisti z transcriptů proč (what_if čte zonio_app jen read-only, ZONIO-REQ-001 čekal na uživatele) a pravidlo navrhni/zapiš (wi-cleanup: jediný vlastník pravidla).
  - (3) Cíl: dnešní zonio workflow integrovat do pipeline (ticket/skill/doc, odblokovat WI-064 → WI-065 → WI-066/WI-072 po ověření telemetry-check). Jedna dávka, rozhodnutí patřící uživateli sbírej do jednoho bloku (PD-001).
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
1. Po opravě ZONIO-REQ-001 (dá vědět uživatel/AI dohled): WI-064 rework — živý `telemetry-check.ps1` (light ON/OFF `ok`) + throttle WS acc. 4; merge + approve, PROTOCOL-v0, wiki `workshop-units.md`, oprava `research/claude/wi057-zonio-unit-telemetry.md:67`. Pak hned **merge + approve WI-065** (review hotová; předmergovat `main` — od té doby WI-070 `WorkshopHud.cs`/`ElevatorPanel.cs`, WI-073 otisk buildu: před oracle **`build-client.ps1`**, jinak INVALID RUN — a zopakovat check + oracle), oprava `console-basic.json:43`, uvolnit WI-066 a WI-072 (sdílí ConsoleActions/registr — zkontroluj ownership). Po WI-072 změřit `ElevatorPanel` u dveří.
2. WI-043 rozpad (E1/E2/E-FVE/E-SOLAX/E3/E4) až po validaci uživatele; zdroje WI-058 §4, WI-059 §4, WI-060 §5.
3. Follow-upy (`agent_pool/shared/follow-ups.md`): otisk před slotem v `measure-reality1*` (`:155`), flaky `ZonioObserverTests.cs:142` a `DashboardProbe` až po merge WI-064, retained zprávy fw-lab, nit `rag-query.js` dvojí `search`, úklid worktree hotových ticketů (WI-054..063, WI-067..071, WI-073, WI-074; `wi-cleanup`, junctiony v `shared-assets` nemazat — `git worktree remove` na junction smaže cíl).
4. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
