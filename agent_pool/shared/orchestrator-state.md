# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~17:55 (orchestrátor pod pipeline, Claude Opus 5.5):** review dávky WI-077 + WI-078, obě schválené, WI-079 předán.
- **WI-077 done** (`reviews/WI-077.md`): 2× headless build + commit = SHA-256 `97b22345…`, `validate_variant.py --car whatif-kart` 0 failures, 4 rendery prohlédnuty (motokára, ne bedna), 5 citací sedí. Wiki `whatif-kart`.
- **WI-078 done** (`reviews/WI-078.md`): vlastní `run-lab.ps1 -Mode reality2 -Upstream none -Oracle .../kart-track-walk.json` PASS 13/13 (run `claude-WI-078/artifacts/workshop-lab/runs/20261202-174038-kart-track-walk`), mutant `kart-track-none` FAIL, testy KartTrack 9× PASS, compile-check 0, build-client OK. Wiki `workshop-kart-track`.
- **WI-079 předán** (sonnet high, `--runner agy` z pokynu uživatele, GPU). Brief doplněn o `-Oracle` místo `-Scenario`, `-Mode reality2`, souřadnice boxu/trati, data motokáry.
- **PD-007 incident WI-077:** worker relativní cestou zapsal `C:/agent_pool/agents/claude/outbox/wi077/front_3q.png` (688 kB). Nemazal jsem (C: = uživatel) → Pending from the user.
- Follow-upy: `follow-ups.md` § „Z review WI-077 / WI-078“ (test.ps1 glob blender testů, lab-oracle reality1 vs. POST výtahu, `-Scenario` v šablonách, IMGUI výtah).

## Stav poolu
- `queued`: WI-079 (handoff 2026-12-02 ~17:55, worktree `D:/workspace/what_if-worktrees/claude-WI-079`).
- `blocked`: WI-008 (zrušen), WI-017 (zrušen, nahrazen 077–079), WI-043 (GATE uživatele: validace elektro návrhu). `review`: žádný. Další `todo` není.

## Decisions inbox (user)
- **2026-12-02 ~17:00:** zpracováno (výše a `USER_DECISIONS.md`).
- **2026-12-02 ~14:50:** zpracováno → `USER_DECISIONS.md`. Platí: orchestrace Opus (medium = test), subagenti v orchestraci NE, BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat, ostatní nové tickety blokované do dokončení mem vrstvy (výjimka = motokára 17:00).
- Starší (2026-12-01/02) zpracováno v `USER_DECISIONS.md`. `.env` v `zonio_app` z what_if nepřepisovat.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.
- WI-078 (done): trať na patře 5 — chůze od výtahu po žlutém chodníku do boxu, bariérou neprojít.
- Po WI-079: spuštění z `local_tools/workshop-lab/Start-Workshop-Lab.cmd`, výtah na patro 5, nasednout do motokáry, jízda; vzhled motokáry a laku (verdikt WI-077/079).

## Pending from the user
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **Mem vrstva „nebyla dostatečná“ (14:50):** co chybí, uživatel neřekl. Doporučení: audit podle `wi-cleanup` (velikost převzetí, duplicity `ORCH_RULES` vs. skill); návrh uživateli, ticket až na pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen složka s jedním testovacím renderem motokáry, nic jiného tam není; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-079, až doběhne: sám `build-client.ps1`, `run-lab.ps1 -Mode reality2 -Upstream none -Oracle tools/whatif-workshop/oracle/kart-drive.json` PASS + `-OracleMutant kart-enter-ignored` FAIL, screenshoty motokáry v laku (body_paint, ne KN5), `compile-check.ps1`, SmokeTest-like kontrola rozvoru/rozchodu 1 mm; že worker neměnil `whatif-kart.glb` (SHA-256 `97b22345…`). Po approve doplň manuální jízdu do Pending manual tests (už tam je) a wiki `workshop-kart-track` + `whatif-kart`.
2. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
3. Nové funkční tickety dál nevydávat (hold 14:50, výjimka motokára); trať v2 (verdikt 2026-11-28) až na pokyn.
4. Follow-upy: `follow-ups.md` § „Z review WI-077 / WI-078“ a starší; úklid worktree hotových ticketů (`wi-cleanup`, junctiony v `shared-assets` nemazat).
5. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
