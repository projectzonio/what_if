# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~15:00 (orchestrátor pod pipeline, Claude Opus 5.5; dávka WI-072):**
- **WI-072 → done** (merge `705b808`, approve `2c70027`, review `agent_pool/shared/reviews/WI-072.md`). Runner agy. Reviewer sám na buildu `f655bd82`: `compile-check.ps1` 0, `console-values.json` na viz PASS 30/30 + screenshot štítku `temp 18.5 °C` uvnitř budovy (UI log `unit pos … slot=f0-s0 pos=(4,0,4) inside=true`), `console-values-light.json` PASS 33/33 (relé OFF→ON→OFF), mutant `placement-ignore-slot` FAIL, `-Upstream none` INVALID RUN, check 45/45, hygiene 0, citace 5/5. Oprava jen při kreslení (`ZonioUnitAssembler.ResolveUnitPosition`, střed slotu); data dál roh slotu → follow-up § „Z review WI-072“.
- Main: `artifacts/wi015/build` zrcadlen z worktree WI-072 (stejný otisk) → check na main nespadne na selftestu.
- Wiki: [[workshop-console]] odstavec WI-072, [[workshop-units]] § „Placement a slot“, index, log; RAG `wi072-slot-placement` (eval 89/89), lint 0 fatal.
- Jiná relace (Antigravity `6f112d11…`, ne slova uživatele) commitla do main `research/claude/orchestrator-qa-tools-buglist-20261202.md` + `…-plan-20261202.md` (BUG-01..14). Z něj založeny a předány:
  - **WI-075** (Fáze 1: `orch-check.py`, `wiki-rag-gate.py`, oprava `orchestrator-review.md` a exportu `rag-query.js`, skill `wi-orchestrator`) — sonnet medium, bez GPU.
  - **WI-076** (Fáze 2: `-OracleMutant`, selftest bez buildu, zámek slotu po stampu, `console-dash-offline.json`, flaky `ZonioObserverTests`, skilly `wi-qa`/`wi-worker`) — sonnet medium, GPU.
  - **Fáze 0 (ZONIO-REQ-002, `pool-supervisor.js`: povolit read-only subagenty orchestrátoru, kvótové volení modelu orchestrátora, zkrácení `ORCH_RULES`) nezaložena** — mění pravidla supervizoru nad skillem → rozhodnutí uživatele (blok níže). WI-075/076 ji nepředpokládají.
- Past: `pool.py next` bere slova „Unity build/player“ v briefu jako GPU (`pool.py:307`) — v briefu bez GPU je nepiš.

## Stav poolu
- queued (handoff 2026-12-02 ~14:50): WI-075, WI-076.
- `review`: WI-017 (stopka uživatele 2026-11-28).
- `todo`: žádný další připravený.
- `blocked`: WI-008 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu; rozpad E1–E4 z WI-058 §4 až po ní).

## Decisions inbox (user)
- **2026-12-02 ~14:50, uživatel (přes AI dohled), doslova: "Předej orchestrátorovi research/claude/orchestrator-qa-tools-plan-20261202.md - předchozí cleanup mem vrstvy nebyl dostatečný. Změnu workflow doporučuji prozkoumat- pro orchestraci preferuji Oppus (můžeme otestovat Oppus medium). Ohledně subagentů v orchestrační session- testovali jsme a bylo to drahé. Oppus si nastavil Sonnet na high, což bylo ve 4-5 paralelních agentech s 80-100k kontextem dost drahé. Nové tickety nech zablokovat, mem vrstva má přednost."**
  - Výklad: (1) zpracuj plán `research/claude/orchestrator-qa-tools-plan-20261202.md` (Fáze 0 = ZONIO-REQ-002 podle `requests/README.md`, Fáze 1 = ticket nástrojů, buglist BUG-01..14); mem vrstva (wi-cleanup, jediný vlastník pravidla, `audit-memory-layer.py`) má PŘEDNOST před novými tickety.
  - (2) Orchestrace: Opus; supervisor.json nastaven na `orchestrator.model=opus`, `effort=medium` jako TEST (porovnej počet inferencí/kontext/kvalitu review s `high`, výsledek zapiš).
  - (3) Subagenti v orchestrační session: NE (zkoušeno, drahé: Opus nastavil Sonnet high, 4-5 paralelních agentů s 80-100k kontextem). Plán BUG-02 (odblokovat read-only subagenty, změna ORCH_RULES/denyTools Agent) NEIMPLEMENTUJ ani nežádej v ZONIO-REQ-002; pokud subagent, jen s pevným modelem/effortem v definici a jednotlivě. BUG-01 (lehčí profil, kvótové vyvažování) a BUG-05 (zkrácení ORCH_RULES) zkoumej.
  - (4) Nové tickety nevydávej: ty `todo` (WI-072) drž `blocked`, dokud nebude mem vrstva hotová; uvolnění jen na pokyn uživatele.
- **2026-12-02 ~12:30 (integrace zonio workflow):** zpracováno (`USER_DECISIONS.md`).
- **2026-12-01 ~22:50 „A“:** zpracováno (ZONIO-REQ-001 uzavřen 2026-12-02).
- **2026-12-01 ~16:10/16:20 (směr Dílny):** zpracováno. `.env` v `zonio_app` z what_if nepřepisovat; IP přepisuje uživatel (`sync-bench-ip.js`).
- **2026-12-01 16:05:** orchestraci vede okno supervizoru, ruční relace jen AI dohled.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-017 (stopka uživatele 2026-11-28) — nic na něm nezávisí.
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska na podlaze uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled jednotek, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.

## Pending from the user
- **Fáze 0 plánu oprav (ZONIO-REQ-002, `zonio_app/tools/agents/pool-supervisor.js`):** povolit orchestrátoru read-only subagenty PD-008 (`wi-explore`, `wi-verify`, `wi-qa-run`) místo plošného zákazu, volit model/effort orchestrátora podle kvót (běžné dávky lehčí profil), zkrátit `ORCH_RULES`. Doporučení: ano pro subagenty read-only a kvótové volení; detail `research/claude/orchestrator-qa-tools-plan-20261202.md` § Fáze 0. Po „ano“ orchestrátor napíše request podle `agent_pool/shared/requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky jedním blokem: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL` vs. Wi-Fi → `run-lab -Upstream zonio` končí `env_ip_mismatch`; přepis `sync-bench-ip.js --ip <ip>` dělá uživatel (`-Upstream viz` funguje).
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Po doběhnutí WI-075: review — spusť sám `orch-check.py WI-075` na větvi (tabulka + log v `<wt>/artifacts/tmp/`, exit 0) a mutantní FAIL; po merge `wiki-rag-gate.py --end` na main; ověř, že `orchestrator-review.md` už nežádá vypsání promptů. Od merge používej oba skripty místo řetězu bran.
2. Po doběhnutí WI-076: review — `build-client.ps1`, `console-dash-offline.json` pod `-Upstream none` PASS + screenshot banneru, mutant FAIL; `console-dash.json` na viz PASS; `-OracleMutant placement-ignore-slot` na `console-values.json` FAIL; `check.ps1` s přejmenovaným `artifacts/wi015/build` PASS; measure skript se starým stampem → chyba bez visícího zámku. Po merge Unity ticketu obnov `artifacts/wi015/build` v main, dokud WI-076 neodstraní závislost.
3. Kandidáti na další ticket: sjednocení placement na střed slotu (klient `CreateUnit` + server + test) a krok oraclu „teleport k `{lastUnit}`“ (`follow-ups.md` § „Z review WI-072“); změřit `ElevatorPanel` u dveří.
4. WI-043 rozpad (E1/E2/E-FVE/E-SOLAX/E3/E4) až po validaci uživatele; zdroje WI-058 §4, WI-059 §4, WI-060 §5.
5. Follow-upy (`follow-ups.md` § WI-064/065/066/072): throttle bez unit testu, retained zprávy fw-lab, otisk před slotem v `measure-reality1*` (řeší WI-076), nit `rag-query.js` (řeší WI-075), úklid worktree hotových ticketů (WI-054..072 kromě 017, WI-073, WI-074; `wi-cleanup`, junctiony v `shared-assets` nemazat — `git worktree remove` na junction smaže cíl).
6. Na konci relace `trim-handover.py` (exit 3 = commitni pool) a přepiš tento soubor.
