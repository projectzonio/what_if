# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~16:00 (orchestrátor pod pipeline, Claude Opus 5.5, effort medium = TEST uživatele; dávka WI-075 + WI-076):**
- **WI-075 → done** (merge `28f3f21`, review `agent_pool/shared/reviews/WI-075.md`). Reviewer sám: `orch-check.py WI-075` 5/5 (check 47/47, hygiene, scope, merge-tree), `orch-check.py WI-076 --skip-check` 4/4, mutant „brána vrátí 1 → wrapper PASS“ chycen oběma testy, `wiki-rag-gate.py --end` na main 5/5 (eval 90/90, audit PASS). **Od teď review = `orch-check.py WI-0xx --worktree <wt>`, konec dávky = `wiki-rag-gate.py --end`** (skill `wi-orchestrator` §1/§4).
- Skill `wi-orchestrator` §2.4 opraven orchestrátorem po approve: pod supervizorem je handover prompt soubor, prompty se nevypisují.
- **WI-076 → rework 1** (sonnet medium, GPU, `SPUŠTĚNÍ` zapsán; prompt `agent_pool/shared/prompts/WI-076-rework.md`; main sloučen do větve `586cf3b`). Důvod: `console-dash-offline.json` pod `-Upstream none` celkově INVALID RUN (`lab-oracle.ps1:63`) → design `expectUpstream: "none"` (pravidla a–c + testy v briefu § Rework 1, `lab-oracle.ps1` přidán do ownership); chybí `compile-check.ps1`, celý `check.ps1` s přejmenovaným `artifacts/wi015/build`, 3× check pod souběžným `dotnet build`; nit duplicitní `$script:Root/Art/Exe` v `env.ps1`. Ověřeno už teď: diff, scope, screenshot `01-dash-offline.png` (banner UPSTREAM OFFLINE viditelný).
- Pokyn uživatele 14:50 zapsán doslova do `USER_DECISIONS.md`. **Nové tickety se nevydávají** (mem vrstva má přednost) — proto po review nic nového nepředáno.
- Test effort medium (pozorování, ne měření): review obou ticketů proběhl bez zbytečných kroků, výsledkové testy spuštěny; počet inferencí/kontext nezměřen — změř `loop-stats.py --session <id>` této relace vs. relace 2026-12-02 ~15:00 (high).

## Stav poolu
- `in_progress` (rework, čeká na spuštění supervizorem): WI-076.
- `review`: WI-017 (stopka uživatele 2026-11-28).
- `todo`: žádný. `blocked`: WI-008 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu).

## Decisions inbox (user)
- **2026-12-02 ~14:50 (přes AI dohled):** zpracováno → `USER_DECISIONS.md` § „Pokyn uživatele 2026-12-02 ~14:50“. Platí: orchestrace Opus (medium = test), subagenti v orchestraci NE (BUG-02 vypuštěn), BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat, nové tickety blokované do dokončení mem vrstvy.
- **2026-12-02 ~12:30**, **2026-12-01 ~22:50 „A“**, **2026-12-01 ~16:10/16:20**: zpracováno (`USER_DECISIONS.md`). `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.

## Pending from the user
- **Mem vrstva „nebyla dostatečná“ (14:50):** co konkrétně chybí, uživatel neřekl. Doporučení: další krok = audit podle skillu `wi-cleanup` (`audit-memory-layer.py` je PASS, orch takeover 28893 B) se zaměřením na velikost převzetí a duplicity mezi `ORCH_RULES` supervizoru a skillem; výsledek jako návrh uživateli, ticket až na jeho pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 (lehčí profil / kvótové volení modelu orchestrátora) a zkrácení `ORCH_RULES`; bez subagentů. Po „ano“ orchestrátor napíše request podle `agent_pool/shared/requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL` vs. Wi-Fi → `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel (`-Upstream viz` funguje).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Po doběhnutí WI-076 rework 1: `orch-check.py WI-076 --worktree D:/workspace/what_if-worktrees/claude-WI-076`; sám spusť `build-client.ps1` (pak `git checkout -- engine-unity/WhatIf/Assets/Scenes/Workshop.unity`), `run-lab -Upstream none -Oracle …/console-dash-offline.json` → PASS exit 0, totéž `-OracleMutant dash-empty` → FAIL, `-Upstream viz` s offline scénářem → INVALID RUN, `console-dash.json` na viz PASS, `-OracleMutant placement-ignore-slot` na `console-values.json` FAIL, `compile-check.ps1` 0, check s přejmenovaným `artifacts/wi015/build` PASS, measure skript se starým stampem → chyba bez `.git/nightracer-slot.lock`. Po merge obnov `artifacts/wi015/build` v main. Druhý rework = změň mechanismus.
2. Nové funkční tickety NEVYDÁVEJ (pokyn 14:50). Kandidáti na později: placement na střed slotu + krok oraclu „teleport k `{lastUnit}`“ (`follow-ups.md` § WI-072), `ElevatorPanel`, rozpad WI-043.
3. Follow-upy: `follow-ups.md` § WI-064/065/066/072 a § „Z review WI-075 / WI-076“; úklid worktree hotových ticketů (WI-054..075 kromě 017; `wi-cleanup`, junctiony v `shared-assets` nemazat — `git worktree remove` na junction smaže cíl).
4. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
