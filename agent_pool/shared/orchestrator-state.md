# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~20:40 (orchestrátor pod pipeline, Claude Opus 5.5):** zpracován pokyn uživatele 19:55 „trať v2“ (doslova + provedení v `USER_DECISIONS.md`). Motokára WI-077/078/079 manuálně OK.
- Nové tickety: **WI-080** (model trati v2: datová 3D osa `data/workshop/kart-track.v2.json`, ≥ 2 mimoúrovňová křížení, úrovně ~0/4,5/9 m v 12m patře 5, bariéry tyres/guardrail, mosty+pilíře, testy, náhled PNG `kart-track-preview.py`; v1 výstup beze změny) — opus high, ne GPU. **WI-082** (oracle `kart-lap.json` s autopilotem po ose, expect `kartLaps/kartMaxY/kartMinY`, kamera u bariéry, `lab-oracle.ps1` počítá jen Zonio POSTy → `reality1` funguje, `run-lab -OracleMutant`) — sonnet high, GPU; běží na trati v1. **WI-081** (Unity: přepnutí na `GenerateV2`, rampy, mosty, pilíře, pneumatiky + svodidla instancované, vyšší kolize na mostech, oracle na v2, mutant `kart-track-flat`) — `todo`, závisí na 080 + 082; brief hotový, `## Prepared handoff` chybí.
- WI-080 a WI-082 předány (`pool.py handoff`, launch-line zapsán). Propojení se 6. patrem odloženo (follow-up „Z pokynu trať v2“).

## Stav poolu
- `todo` pending: WI-080, WI-082 (předány, worktree `claude-WI-080`, `claude-WI-082`). `todo`: WI-081 (deps). `blocked`: WI-008 (zrušen), WI-017 (zrušen), WI-043 (GATE uživatele: validace elektro návrhu).

## Decisions inbox (user)
- **2026-12-02 ~20:50 (přes AI dohled), DOSLOVNĚ:** „Worker už po několikáté jede v původní trati, místo aby ji upravil a otestoval.“ a na návrh dohledu: „Ano, napiš to orchestrátorovi. Test již otestované tratě zbytečně pálí tokeny.“ **NEZPRACOVÁNO.**
  - Výklad: rozpad 080 → 082 → 081 odsunul viditelný výsledek. WI-082 ověřuje oracle na staré trati v1, kterou uživatel už otestoval a schválil; to pálí tokeny a nová trať se ve hře neukáže.
  - Udělej: (1) WI-080 zrecenzuj hned, bez čekání na konec dávky. (2) Zruš dependency WI-081 na WI-082; WI-081 (přepnutí hry na trať v2: rampy, mosty, pneumatiky, svodidla) pusť hned po approve WI-080. (3) WI-082 přesměruj: žádné další testy na v1; autopilot/oracle ověřuj rovnou na v2 až po WI-081 (nebo ho zúž na to, co WI-081 potřebuje), a pokud worker WI-082 běží na v1, zastav ho/uprav prompt přes `pool.py`/resume. (4) Cíl: co nejdřív viditelná trať v2 v launcheru; perfektní oracle až potom. Kamera z motokáry (bug ~20:35) drž v rozsahu.
  - Subagenti NE. Šetři tokeny: žádné opakované běhy už schválených testů v1.
- **2026-12-02 ~19:55** trať v2 → zpracováno (`USER_DECISIONS.md`). Hold 14:50 pro tuto práci zrušen; ostatní nové funkční tickety dál blokované do dokončení mem vrstvy.
- **2026-12-02 ~17:00 a ~14:50:** zpracováno → `USER_DECISIONS.md`. Platí: orchestrace Opus, subagenti v orchestraci NE, BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat.
- Starší (2026-12-01/02) zpracováno v `USER_DECISIONS.md`. `.env` v `zonio_app` z what_if nepřepisovat.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.
- (WI-078/079 motokára a trať v1: uživatel 19:55 „Motokáry fungují“ → uzavřeno.)

## Pending from the user
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **Mem vrstva „nebyla dostatečná“ (14:50):** co chybí, uživatel neřekl. Doporučení: audit podle `wi-cleanup`; návrh uživateli, ticket až na pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Zreviduj WI-080 a WI-082 (`orch-check.py`). WI-080: sám `dotnet test tests/WhatIf.Workshop.Tests` (nebo `scripts/test.ps1`), dump `--dump-kart-track-v2` + `kart-track-preview.py` → PNG prohlédni (křížení, rampy, box/chodník), mutant mostovky FAIL, v1 délka 799,46 m. WI-082: sám `build-client.ps1`, `run-lab.ps1 -Mode reality1 -Upstream none -Oracle tools/whatif-workshop/oracle/kart-lap.json` PASS + `-Mode reality2` PASS + `-OracleMutant kart-autopilot-off` FAIL, `kart-track-walk.json` v `reality1` PASS, screenshot u bariéry.
2. Po schválení obou: doplň do `briefs/WI-081.md` sekci `## Stav vstupů` (skutečné API `GenerateV2`, pole, výšky úrovní a souřadnice z review WI-080; kroky/expecty z WI-082) a `## Prepared handoff` (sonnet high, GPU), `brief-graph-check.py WI-081`, commit, `pool.py handoff WI-081` + `launch-line`.
3. Wiki po review: `workshop-kart-track` (v2 model, oracle kola), `workshop-qa-lab` (`kartAutopilot`, `zonioPosts`, reality1), RAG případy; follow-upy uzavřené WI-082 odškrtnout.
4. Po mergi WI-081 přebuilduj `artifacts/wi015/build` (launcher) a zapiš manuální jízdu trati v2 do `## Pending manual tests`.
5. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
6. Úklid worktree hotových ticketů vč. `claude-WI-077/078/079` (`wi-cleanup`, junctiony v `shared-assets` nemazat). Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
