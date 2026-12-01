# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB). Doslovné verdikty uživatele patří do `decisions/USER_DECISIONS.md`, ne sem.

## Resume here
**2026-12-01 ~16:50 (orchestrátor pod pipeline, Claude Opus 5.5; Claude 5h okno ~95 %):**
- **WI-057, WI-058, WI-060 `done`** — merge `f38c523`, `799ad48`, `eaee606`; review `agent_pool/shared/reviews/WI-057.md`, `WI-058.md`, `WI-060.md` (7–8 citací otevřeno, vše souhlasí; check 37/37 + hygiene 0 ve všech worktree). Manuály SolaX zkopírovány do git-ignored `artifacts/tmp/solax-manuals/` (main).
- **Předáno (Claude, sonnet/high, bez GPU):** WI-062, WI-063 (`launch-line` zapsán). WI-059 čeká na slot (PD-005).
- **WI-055 v `review`** (doběhl během relace, nebyl v zadání dávky): NEOVĚŘENO, neschvalovat bez vlastního oracle.
- **Dluh z této relace (rozpočet):** wiki po approve WI-057/058/060 nezapsána.

## Stav poolu
- `review`: WI-055 (čeká na vlastní oracle), WI-017 (stopka uživatele 2026-11-28). Předané ve frontě: WI-062, WI-063. `todo`: WI-056 (dep WI-055), WI-059 (slot). `blocked`: WI-008 (zrušen), WI-043 (rozpad E1–E4 teď možný z WI-058/060).

## Decisions inbox (user)
- **2026-12-01 ~20:30, uživatel (pipeline byla PŘERUŠENA):** Pipeline přerušil limit Claude (obnova 2 h+, cold cache), uživatel ji proto vypnul, aby obnova nebyla drahá; k tomu výpadek internetu. Spojka pipeline znovu nastartovala (supervizor bez `--adopt`, s `--kick`).
  - Co to pro tebe znamená: okna workerů i orchestrátora z ~17:30 jsou mrtvá. Po výpadku může být rozdělaná práce ve worktrees (`git status` před čímkoli). Stav poolu 20:27: `review` WI-017 (stopka), WI-055 (NEOVĚŘENO), WI-062 (doběhl, čeká na review); `todo` WI-063 (předaný, čeká na spuštění), WI-056, WI-059. Kvóty zjisti znovu (`PS usage --fresh`), panel z 17:19 je zastaralý. `task_pool.json` je kanonický, nic se neztratilo; wiki dluh po WI-057/058/060 je dál otevřený.
- **2026-12-01 ~16:20, uživatel (doplnění k tokenu):** „v zonio serveru se musí nastavit env na správnou IP adresu, jinak server nefunguje. V zoniu jsou nástroje pro zjištění IP a nastavení .env. Možná proto server neodpovídá- backend běží, ale není ready...“
  - Spojka ověřila (jen čtení): `zonio_app/vanilla_v1.11/.env` `MQTT_BROKER_URL=192.168.1.100`, stroj je teď na Wi-Fi `172.20.10.5`; `node tools/maintenance/sync-bench-ip.js --dry-run` (v zonio_app) → `FAILED: no local IPv4 on the gate's subnet (192.168.21.90)` → `--ip` nutné. `.env` tedy míří na neexistující broker — kandidát příčiny „backend běží, není ready“.
  - Do WI-055 kroku 1 (`run-lab.ps1`): před startem porovnat IP z `.env` s lokálními IPv4 a ověřit readiness app (ne jen TCP/health); nesoulad = INVALID RUN s hláškou a příkazem `sync-bench-ip.js --dry-run` / `--ip <ip>`. `.env` zonio_app z what_if nepřepisovat (zonio lane, read-only) — přepis dělá uživatel nebo jeho pokyn.
- **2026-12-01 ~16:10, uživatel (směr Dílny, PRIORITA):** „Propsaly se do ticketů úpravy směru podle l2j? Resp zrušení bočního panelu, integrace chat okna + příkazy? Dashboard má být ingame obrazovka, otevření prohlížeče je nám k ničemu. Navíc zonio server odmítá připojení, asi kvůli vadnému tokenu.“
  - Chat konzole + příkazy: v WI-056 ano. Boční (pravé) panely: WI-056 je jen skrývá (`//panel`) → uživatel chce **zrušit**; `//panel` a acceptance U2/T19 kolem panelů upravit (důvod zakázané akce řeší konzole).
  - Dashboard: WI-055 krok 4 a WI-056 `//dash` otevírají prohlížeč → **mimo směr**. Dashboard = herní obrazovka v Dílně (data z Zonio API/twinu přes server). WI-055 krok 4 zúžit (bez OpenURL; jen to, co herní obrazovka potřebuje) — WI-055 právě běží, řeš reworkem nebo pokynem přes `PS resume`. Na herní obrazovku chybí ticket (navázat na WI-057 telemetrii).
  - „Zonio server odmítá připojení, asi vadný token“: hypotéza uživatele, neověřeno. Spojka: `play.ps1` ani klient Dílny žádný token Zonio app nepředávají (grep), dashboard se otevíral naslepo bez přihlášení; „odmítá spojení“ v Chrome bývá spíš TCP než auth. Ověření (token/přihlášení vs nedostupnost) přidej do WI-055 kroku 1/4 nebo do ticketu herní obrazovky.
  - Zapiš doslova do `USER_DECISIONS.md` a uprav briefy WI-055/056 (+ nový ticket). Otázky na uživatele jen pokud něco opravdu nejde rozhodnout.
- **2026-12-01 16:05, uživatel ruční relaci:** „a přeber funkci spojky, orchestrátora nasaď pod pipeline, ať funguje usage a handoff“.
  - Ruční orchestrace skončila (commity `172140d`, `0137ea3`); orchestraci od teď vede okno supervizoru, ruční relace dělá jen AI dohled (spojku).
  - Pipeline ON od 15:58 (supervizor bez `--adopt`, WI-017 má stopku). Běží WI-055 (claude sonnet, GPU) a WI-057 (agy); fronta WI-058, WI-060.
  - Handoff WI-062 a WI-063 hotov 2026-12-01 ~16:50.
  - Kvóty 15:58: Claude 5h 70 % (reset 18:09), týden 17 %; agy ~0 %. Pool-monitor běží.
- Podklad chyb Dílny 2026-12-01 zpracován (briefy WI-055..057, WI-062); T17 a T22 rozhodnuty (D-047, ADR-018). Fáze 2 ADR-018 (přesun dat, záloha binárek) až před vyřazením race_game — tehdy otázka pro uživatele.
- Otevřené z dřívějška: datová páteř `zonio:261`, CC0 dat Dílny (F4), katalog `PROVISIONAL`/`CALIBRATED`, `audit/` jen rejstřík ID, velikost věže WI-016; WI-017 rework až po stopce.

## Pending from the user
- ~~Zapnutí pipeline~~ hotovo 2026-12-01 15:58 (uživatel: „ok, zapni pipeline“): supervizor bez `--adopt` (WI-017 má stopku) a bez `--kick`; WI-055 claude sonnet, WI-057 agy, WI-058/060 ve frontě.
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše lokálně.
- Disk C: (PD-007): nezapisovat, nemazat; `TEMP`/`TMP`/`TMPDIR` jen per proces na `<worktree>/artifacts/tmp/temp`.

## Next step
1. Review WI-055: spusť oracle sám (`run-lab.ps1 -Oracle`: PASS + `--oracle-mutant` FAIL + bez upstreamu INVALID RUN), branch-scope, check, hygiene; pak `wi-qa` do `wi-orchestrator` (follow-up WI-054); po `done` handoff WI-056.
2. Wiki dluh: stránky workshop/elektro doplnit o research WI-057/058/060 (`sources:` + wikilinky), `node tools/knowledge/lint-wiki.js`, `build-rag-index.js`, případ do `rag-evaluation.v1.json`.
3. Rozpad research do ticketů: WI-057 → A (server per-unit telemetrie z fw-lab, dep WI-055), B (Unity `//values`, dep A + WI-056), C (zařízení v místnosti, GPU; štítek majáku vyřadit, dodá-li ho WI-056), D (interaktivní stůl, GPU). WI-058/060 → rozpad WI-043 na E1/E2/E-FVE/E-SOLAX/E3/E4 + E-PM-01 (E1 doplnit výsledkový test PD-009); ZPM-01..04 jsou zonio lane mimo tento pool. Otázky uživatele z §7 WI-057, §5 WI-058, §6 WI-060 sebrat do jednoho bloku.
4. Při volném slotu handoff WI-059 (research, sonnet/medium).
5. Follow-upy: T20 (`context-router.js` v what_if relacích `--explain`), zbytky KN5 z review WI-061, úklid worktree hotových ticketů (`wi-cleanup`).
6. Na konci relace `trim-handover.py` a přepiš tento soubor.
