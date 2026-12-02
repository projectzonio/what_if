# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB; exit 3 = necommitnutý stav poolu → commitni, pak `--check` = 0). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-02 ~21:35 (orchestrátor pod pipeline, Claude Opus 5.5):** zpracován pokyn uživatele 20:50 („nepálit tokeny na trati v1“, doslova v `USER_DECISIONS.md`).
- **WI-080 APPROVE + merge** (review `reviews/WI-080.md`; testy, dump, náhled PNG a mutant spuštěny reviewerem). Wiki `workshop-kart-track` sekce „Model v2“, RAG případ `wi080-kart-track-v2`, `wiki-rag-gate` PASS.
- **WI-081 předán** (bez závislosti na WI-082, zúžen na viditelnou trať v2: GenerateV2 přes `StreamingAssets/Track/kart-track.v2.json`, rampy, mosty, pilíře, pneumatiky, svodidla s vyšší kolizí, `kart-track-walk` na v2 + `kart-drive` PASS). sonnet high, GPU, `launch-line` zapsán.
- **WI-082 `blocked`** (`pool.py block`, důvod = přesměrování) + závislost na WI-081; acceptance bod 6: vše na v2, `kartMaxY >= 8 m`, screenshot na mostě, mutant `kart-track-flat`. Rozpracované změny (necommitnuté) leží ve worktree `claude-WI-082`. Proces `agy.exe` (pid 18700, běží od 14:15) nezabit — sdílená aplikace; pokud v něm worker WI-082 ještě běží, zastaví ho AI dohled/uživatel (jeho `pool.py review` teď selže, ticket není `in_progress`).

## Stav poolu
- `queued`: WI-081 (worktree `claude-WI-081`). `blocked`: WI-082 (čeká na WI-081), WI-008 + WI-017 (zrušeny), WI-043 (GATE elektro).

## Decisions inbox (user)
- **2026-12-02 ~21:20 (přes AI dohled), DOSLOVNĚ:** „worker jede už 3. jízdu staré trati, orchestrátor ho nekiknul“ a „Ano, připiš to“. **NEZPRACOVÁNO.**
  - Provedeno dohledem na pokyn uživatele: worker WI-082 (run `20261202T194021Z_worker_WI-082`, pid 1740) zastaven `pool-supervisor.js stop` v 21:16 místního času (supervisor.log 20:16 UTC „okno zavřel uživatel…“). Ticket WI-082 zůstává `in_progress` bez workera; worktree `claude-WI-082` beze změny, nic nemazáno.
  - Udělej: WI-082 nespouštěj znovu na trati v1 (uživatel ji už otestoval, 3 jízdy zbytečně pálí tokeny). Rozhodni: zúžit na autopilot/oracle pro v2 až po WI-081, nebo odložit/block. Pokyn z ~20:50 platí (review WI-080 hned, WI-081 bez závislosti na WI-082, viditelná v2 co nejdřív). Zapiš, co jsi s WI-082 udělal.
- **2026-12-02 ~20:50** nepálit tokeny na v1 → zpracováno (`USER_DECISIONS.md`, výše).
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
1. WI-081 v review: `orch-check.py WI-081 --worktree D:/workspace/what_if-worktrees/claude-WI-081`; sám `build-client.ps1`, `run-lab.ps1 -Oracle tools/whatif-workshop/oracle/kart-track-walk.json` PASS a `-Oracle kart-drive.json` PASS (režim jako dnes, reality2), screenshoty mostu/podjezdu/bariér prohlédni, `player.log` počty instancí. Žádné běhy na v1. Po approve: přebuilduj `artifacts/wi015/build` (launcher), do `## Pending manual tests` zapiš jízdu trati v2, wiki `workshop-kart-track` sekce Unity v2.
2. Hned po mergi WI-081: do větve `agent/claude/WI-082` mergni `main` (worktree má necommitnuté změny workera → nejdřív je ve worktree commitni jako WIP workera, nic neměň), v briefu WI-082 `## Rework 1` (pokračuj na v2, bod 6 acceptance), `pool.py retry WI-082` + `handoff` + `launch-line --model sonnet --effort high`.
3. Wiki `workshop-qa-lab` (`kartAutopilot`, `zonioPosts`, reality1) až po review WI-082.
4. ZONIO-REQ-003: až zonio lane hlásí hotovo, ověř `git -C D:/workspace/zonio_app log` + `run-lab.ps1 -Upstream zonio -Oracle tools/whatif-workshop/oracle/console-values.json` PASS sám, připiš `## Uzavřeno`.
5. Úklid worktree hotových ticketů vč. `claude-WI-077/078/079/080` (`wi-cleanup`, junctiony v `shared-assets` nemazat). Na konci relace `trim-handover.py`, `wiki-rag-gate.py --end` (exit 0) a přepiš tento soubor.
