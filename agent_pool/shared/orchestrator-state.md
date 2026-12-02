# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~17:25 (orchestrátor pod pipeline, Claude Opus 5.5, effort medium = test):** zpracován pokyn uživatele 17:00 (motokára). Doslova + výklad: `USER_DECISIONS.md` § „Pokyn uživatele 2026-12-02 ~17:00“.
- **Nové tickety** (commit `cbebcfb`): WI-077 Blender model motokáry (headless Blender 5.2, balíček `assets/original/whatif-kart` v kontraktu `nr-placeholder-car`, rendery), WI-078 trať z WI-017 do what_if Unity (`KartTrack.cs` z what_if větve `d962464`, `KartTrackBuilder` z race_game větve `4c63ba2b`, průchod od výtahu k boxům, oracle `kart-track-walk.json`), WI-079 motokára ve hře (závisí na 077+078; brief hotový, handoff po schválení obou).
- **Předáno:** WI-077 (opus high, `--runner agy`, ne GPU) a WI-078 (sonnet high, `--runner agy`, GPU). Runner vynucen pokynem uživatele „tickety pro agy“.
- **WI-017 zrušen** jako nahrazený: `blocked` s důvodem ZRUŠENO (precedent WI-008), vlastnictví v briefu předáno WI-078/079.
- **Lak:** „lak z race_game“ = `Assets/Materials/Car/body_paint.mat` (URP Lit, smoothness 0,55, race_game `GameBuilder.cs:132`); `Kn5Lit` je KN5 → do what_if ne (D-045). Uživatel může upřesnit při jízdě.
- **local_tools + IP:** spouštěč `local_tools/workshop-lab/Start-Workshop-Lab.cmd` (git-ignored) existuje, `upstream: zonio`; brání mu `.env` `MQTT_BROKER_URL=192.168.1.100` vs. IP notebooku `172.20.10.5` → `requests/ZONIO-REQ-003-bench-ip-auto-sync.md`. Zonio agenta jsem nespouštěl (supervizor zakazuje spouštět agenty); předání přes AI dohled.
- Mem vrstva (pokyn 14:50) dál čeká na upřesnění uživatele; ostatní funkční tickety dál nevydávat.

## Stav poolu
- `in_progress`/queued: WI-077, WI-078. `todo`: WI-079 (čeká na 077+078).
- `blocked`: WI-008 (zrušen), WI-017 (zrušen, nahrazen), WI-043 (GATE uživatele: validace elektro návrhu). `review`: žádný.

## Decisions inbox (user)
- **2026-12-02 ~17:00:** zpracováno (výše a `USER_DECISIONS.md`).
- **2026-12-02 ~14:50:** zpracováno → `USER_DECISIONS.md`. Platí: orchestrace Opus (medium = test), subagenti v orchestraci NE, BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat, ostatní nové tickety blokované do dokončení mem vrstvy (výjimka = motokára 17:00).
- Starší (2026-12-01/02) zpracováno v `USER_DECISIONS.md`. `.env` v `zonio_app` z what_if nepřepisovat.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.
- Po WI-079: spuštění z `local_tools/workshop-lab/Start-Workshop-Lab.cmd`, výtah na patro 5, nasednout do motokáry, jízda; vzhled motokáry a laku (verdikt WI-077/079).

## Pending from the user
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **Mem vrstva „nebyla dostatečná“ (14:50):** co chybí, uživatel neřekl. Doporučení: audit podle `wi-cleanup` (velikost převzetí, duplicity `ORCH_RULES` vs. skill); návrh uživateli, ticket až na pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Review WI-077 a WI-078 (kdo doběhne): 077 = sám 2× headless build `kart_model.py` + SHA-256 proti commitnutému glb, `tools/car-asset/validate.py`, prohlídka 4 renderů (vzhled: bedny = FAIL); 078 = `dotnet test tests/WhatIf.Workshop.Tests`, `run-lab.ps1 -Upstream none -Scenario kart-track-walk.json` PASS + `-OracleMutant kart-track-none` FAIL, screenshoty, `tools/game-unity/compile-check.ps1`. Wiki: nová stránka pro `assets/original/whatif-kart` + `tools/assets/blender/kart_model.py` (brief-graph-check hlásil MISSING), `workshop.md` sekce trať.
2. Po schválení obou: doplnit `## Prepared handoff` WI-079 (datum, worktree), `pool.py handoff WI-079`, `launch-line WI-079 --model sonnet --effort high --runner agy --gpu yes`.
3. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Scenario console-values.json` PASS sám, připiš `## Uzavřeno`.
4. Pozdější ticket (neotevírat bez pokynu): trať v2 podle verdiktu 2026-11-28 (širší vnější zatáčky, členitější, přesah do patra, podjezdy/nadjezdy).
5. Follow-upy: `follow-ups.md` § WI-064/065/066/072 a § „Z review WI-075 / WI-076“; úklid worktree hotových ticketů (`wi-cleanup`, junctiony v `shared-assets` nemazat).
6. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
