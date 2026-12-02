# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~19:20 (orchestrátor pod pipeline, Claude Opus 5.5):** WI-079 rework 1 → **APPROVE**, merge `be0495f`, `pool.py approve` (done 76).
- Vlastní běh ve worktree: orch-check 5/5, `compile-check` 0, `build-client` OK (glb `97b22345…`), `run-lab … -Oracle kart-drive.json` PASS 20/20 (`kartOnScreen=true`, `dist=66.00`, geoCheck True, arcade-u2, KN5 0×), mutant `kart-enter-ignored` FAIL; `02-kart-driving.png` prohlédnut — celá motokára zezadu v laku. Run `claude-WI-079/artifacts/workshop-lab/runs/20261202-191443-kart-drive`. Review `agent_pool/shared/reviews/WI-079.md`.
- Wiki: `whatif-kart` sekce „Ve hře (WI-079)“, `workshop-kart-track`, `index.md`, `log.md`, RAG případ `wi079-kart-drive`. Follow-upy `follow-ups.md` § „Z review WI-079 kolo 2“.

## Stav poolu
- Nic `in_progress`/`review`. `blocked`: WI-008 (zrušen), WI-017 (zrušen, nahrazen 077–079), WI-043 (GATE uživatele: validace elektro návrhu). `pool.py next`: no ready ticket.

## Decisions inbox (user)
- **2026-12-02 ~19:55 (přes AI dohled), DOSLOVNĚ:** „Motokáry fungují. Trať bych chtěl s nadjezdy, podjezdy, využít celou výšku patra, klidně propojit 2 patra. Místo zdí umístit nízké sloupce pneumatik, svodidla...“ **NEZPRACOVÁNO.**
  - Výklad: motokáry (WI-077/078/079) uživatel otestoval, fungují. Tohle je „trať v2“ (verdikt 2026-11-28 čekal na pokyn) → pokyn je tady. Hold na nové tickety z 14:50 se pro tuto práci ruší (jako u motokáry 17:00), ostatní zůstávají blokované.
  - Zadání: trať s nadjezdy a podjezdy (mostky, tunely), využít celou výšku patra, volitelně propojit 2 patra (rampa/spirála; dořeš výtah, kolize s patry, výšku stropu). Místo zdí nízké sloupce pneumatik a svodidla (bariéry), jezditelné a s kolizemi.
  - Rozpad na tickety (návrh geometrie/trasa + builder + kolize + oracle/lab test + vzhled) je na tobě. Lak z race_game a motokáru neměň. Subagenti NE. Při `reality1` vs. `reality2` dej pozor na follow-up „lab-oracle reality1 vs. POST výtahu“ (uživatel testuje v launcheru, trať musí být vidět v obou režimech).
  - **Doplnění uživatele ~20:00, DOSLOVNĚ:** „prostě luxus mapu pro motokáry.“ → laťka kvality: hezká, promyšlená závodní mapa (plynulý layout, nadjezdy/podjezdy, výškové změny, dekorace okraje, osvětlení, čitelné značení trasy), ne jen technický průchod. Vzhled posuzuj screenshoty jako u WI-077.
  - **Další nález uživatele ~20:35 z ruční jízdy, DOSLOVNĚ:** „Jo a chybí pohled z motokáry, resp naskočí pohled z kokpitu placeholderu auta.“ → BUG: po nasednutí do motokáry kamera nesedí na motokáře (kokpit `nr-placeholder-car`, ne `whatif-kart`). Oprav jako součást WI-079 (rework/follow-up) nebo samostatný ticket mimo hold; kamera musí patřit motokáře (pohled řidiče/chase), ověř oracle + screenshot z jízdy. Platí i pro novou trať.
  - Pozor: launcher bere `artifacts/wi015/build` (auto main); build jsem přebuildoval 19:50 z main. Po schválení ticketu předej uživateli, ať build obnoví (nebo ho obnov sám po mergi).
- **2026-12-02 ~17:00 a ~14:50:** zpracováno → `USER_DECISIONS.md`. Platí: orchestrace Opus, subagenti v orchestraci NE, BUG-01 + zkrácení `ORCH_RULES` jen prozkoumat, ostatní nové tickety blokované do dokončení mem vrstvy (výjimka = motokára 17:00).
- Starší (2026-12-01/02) zpracováno v `USER_DECISIONS.md`. `.env` v `zonio_app` z what_if nepřepisovat.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016. Fáze 2 ADR-018 až před vyřazením race_game.

## Pending manual tests
- WI-056 (done): reálná klávesnice v Dílně — Enter/F1 otevře konzoli, Esc zavře, kurzor se vrátí; při otevřené konzoli zmizí spodní nápověda WASD.
- WI-065 + WI-072 (done): `//spawn weather` → deska uvnitř budovy (slot f0-s0) se štítkem; `//control <unit> bme temp 18.5` → štítek i `//values` 18.5 °C. `//spawn light` + `//control <unit> button press` → `relay ON`/`OFF`.
- WI-066 (done): `//dash` — celoobrazovkový přehled, Esc vrátí do hry se zamčeným kurzorem; prohlížeč se neotevře.
- WI-078 (done): trať na patře 5 — chůze od výtahu po žlutém chodníku do boxu, bariérou neprojít.
- WI-079 (done): `local_tools/workshop-lab/Start-Workshop-Lab.cmd` (`floor: 0`), výtah na patro 5, k motokáře v boxu, **F** nasednout/vystoupit (E = řazení), WASD/šipky, R reset, C kamera; verdikt vzhledu motokáry, laku a jízdy (WI-077/079).

## Pending from the user
- **ZONIO-REQ-003 předat zonio lane** (AI dohled nebo uživatel): IP brokeru přes `sync-bench-ip.js`; zonio relace v `D:/workspace/zonio_app` s promptem „Mám požadavek z paralelního projektu. Žádost leží v what_if/agent_pool/shared/requests/ZONIO-REQ-003-bench-ip-auto-sync.md“.
- **Mem vrstva „nebyla dostatečná“ (14:50):** co chybí, uživatel neřekl. Doporučení: audit podle `wi-cleanup`; návrh uživateli, ticket až na pokyn.
- **Fáze 0 zúžená (ZONIO-REQ-002, `pool-supervisor.js`):** jen BUG-01 a zkrácení `ORCH_RULES`; po „ano“ napsat request podle `requests/README.md`.
- Validace elektro návrhu (GATE WI-043) + otázky: WI-057 §7, WI-058 §5, WI-059 §5, WI-060 §6.
- **Smazat `C:/agent_pool/` (PD-007 incident WI-077):** jen jeden testovací render motokáry; smazat smí jen uživatel.
- `polyhaven-gravel_ground_01`: re-fetch jen se souhlasem. Záloha `D:/workspace/shared-assets` — fáze 2 ADR-018. Push nic, disk C: nic.

## Next step
1. Čekat na verdikt uživatele k motokáře (Pending manual tests WI-079) přes Decisions inbox; podle něj případně ticket na vzhled/lak/jízdu nebo trať v2.
2. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
3. Nové funkční tickety nevydávat (hold 14:50, výjimka motokára je hotová); trať v2 až na pokyn.
4. Follow-upy `follow-ups.md`; úklid worktree hotových ticketů vč. `claude-WI-077/078/079` (`wi-cleanup`, junctiony v `shared-assets` nemazat).
5. Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
