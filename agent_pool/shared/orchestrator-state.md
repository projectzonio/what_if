# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~19:00 (orchestrátor pod pipeline, Claude Opus 5.5):** review WI-079 kolo 1 → **Rework 1** (sonnet medium, runner auto, GPU).
- Vlastní běh ve worktree: orch-check 5/5, `compile-check` 0, `build-client` OK (glb `97b22345…` beze změny), `run-lab … -Oracle kart-drive.json` PASS 18/18 (`dist 71 m`, `geoCheck wb 1.0500 track 1.0400 True`, `plugin=arcade-u2`, KN5 0×), mutant `kart-enter-ignored` FAIL. Run `claude-WI-079/artifacts/workshop-lab/runs/20261202-185008-kart-drive`.
- **FAIL acceptance 4:** `02-kart-driving.png` motokáru nezabírá — chase kamera z `camera.default.json` pro auto 4,5 m. Rework 1 v briefu: vlastní `CameraSettings` pro motokáru v `WorkshopKartBridge`, oracle `kartOnScreen=true`, screenshot z boxu bez `teleport`. Review `agent_pool/shared/reviews/WI-079.md` (verdikt REWORK; při approve přepsat).
- Ticket větev má sloučený `main` (`2787567`), prompt `agent_pool/shared/prompts/WI-079-rework.md` s řádkem SPUŠTĚNÍ.
- Follow-upy: `follow-ups.md` § „Z review WI-079 kolo 1“.

## Stav poolu
- `in_progress` (rework 1): WI-079, worktree `D:/workspace/what_if-worktrees/claude-WI-079`.
- `blocked`: WI-008 (zrušen), WI-017 (zrušen, nahrazen 077–079), WI-043 (GATE uživatele: validace elektro návrhu). Další `todo`/ready není (`pool.py next`: no ready ticket).

## Decisions inbox (user)
- **2026-12-02 ~17:00 a ~14:50:** zpracováno → `USER_DECISIONS.md`. Platí: orchestrace Opus, subagenti v orchestraci NE, BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat, ostatní nové tickety blokované do dokončení mem vrstvy (výjimka = motokára 17:00).
- Starší (2026-12-01/02) zpracováno v `USER_DECISIONS.md`. `.env` v `zonio_app` z what_if nepřepisovat.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.
- WI-078 (done): trať na patře 5 — chůze od výtahu po žlutém chodníku do boxu, bariérou neprojít.
- Po WI-079: `local_tools/workshop-lab/Start-Workshop-Lab.cmd` (`floor: 0`), výtah na patro 5, k motokáře v boxu, **F** nasednout/vystoupit (E = řazení), WASD/šipky, R reset, C kamera; verdikt vzhledu motokáry, laku a jízdy (WI-077/079).

## Pending from the user
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **Mem vrstva „nebyla dostatečná“ (14:50):** co chybí, uživatel neřekl. Doporučení: audit podle `wi-cleanup`; návrh uživateli, ticket až na pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-079 rework 1, až doběhne: `orch-check.py WI-079`, sám `build-client.ps1`, `run-lab.ps1 -Mode reality2 -Upstream none -Oracle tools/whatif-workshop/oracle/kart-drive.json` PASS (vč. `kartOnScreen=true`) a **prohlédni `02-kart-driving.png` — celá motokára zezadu v laku**; mutant `kart-enter-ignored` FAIL; `compile-check.ps1`; glb SHA `97b22345…`. Pak přepiš `reviews/WI-079.md` (APPROVE, acceptance 5 = položka v Pending manual tests výše), merge `--no-ff`, `pool.py approve`.
2. Po approve wiki: `workshop-kart-track` + `whatif-kart` (nová sekce „ve hře“: `WorkshopKart/**`, `WhatIfKart.prefab`, `oracle/kart-drive.json`, F/HUD, arcade-u2), `rag-evaluation.v1.json` případ, `wiki-rag-gate.py`.
3. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
4. Nové funkční tickety nevydávat (hold 14:50, výjimka motokára); trať v2 až na pokyn.
5. Follow-upy `follow-ups.md`; úklid worktree hotových ticketů (`wi-cleanup`, junctiony v `shared-assets` nemazat).
6. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
