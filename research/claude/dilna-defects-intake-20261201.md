# Dílna po agy pipeline — podklad pro orchestrátora (2026-12-01)

Sestaveno na pokyn uživatele 2026-12-01: „V té předchozí session jsem sepsal chyby implementace z agy pipeline, agent navrhnul tickety, ale upřednostnil jsem opravu mem vrstvy. Vytáhni ty problémy a připrav data pro orchestrátora.“

Zdroje: hlášení uživatele 2026-11-29 20:56 (doslova v `decisions/USER_DECISIONS.md` § „Odpovědi uživatele 2026-11-29 (převzetí orchestrace)“), nálezy `research/claude/env-gaps-20261129.md` §1–§2, briefy `agent_pool/shared/briefs/WI-055..057.md`, `decisions/DECISION_LOG.md` D-045/D-046, `agent_pool/shared/orchestrator-state.md` (2026-12-01). Citace kódu jsem 2026-12-01 znovu ověřil na `main` `2da3d63` (`WorkshopBootstrap.cs:79`, `WorkshopWalker.cs:62`, `ZonioHudPanel.cs:20,201`, `WorkshopAutomation.cs:188`, `ZonioLabBeacon.cs:57-69`, `WorkshopServerHost.cs:654`): sedí. `player.log` jízdy `local_tools/workshop-lab/runs/20261128-221958/` neobsahuje ani jeden `POST ` (0 shod). **X** = ověřeno čtením, **I** = odvození, **N** = návrh tohoto podkladu (rozhoduje orchestrátor).

## 1. Hlášené chyby → příčina → ticket

| # | Uživatel (2026-11-29) | Ověřená příčina (env-gaps §1) | Ticket | Stav 2026-12-01 | Mezera (N) |
|---|---|---|---|---|---|
| U1 | „Integrace zonia prakticky nefunguje“ | repo spouštěč `tools/whatif-workshop/run-manual.ps1` startuje server bez `modules.reality1.v0.json` a bez upstreamu → `404 zonio-observer-disabled` (`WorkshopServerHost.cs:654`); funguje jen uživatelův `local_tools/workshop-lab/play.ps1` (X) | WI-055 krok 1 (`run-lab.ps1`, převzetí `play.ps1` povoleno D-045 bod 4) | todo, job zrušen, worktree `claude-WI-055` na `5dce4f9` | — |
| U2 | „tlačítka nic nedělají, zpětnou vazbu nemám“ | kurzor zamčený od startu (`WorkshopBootstrap.cs:79`), odemyká jen Tab (`WorkshopWalker.cs:62`), nikde nápověda; UI akce se nelogují; zpětná vazba 14pt text (X); že klik neprošel kvůli zámku = I | WI-055 kroky 2–3 (UI log, server request log, oracle s kontrolou odemčeného kurzoru), WI-056 (konzole, popupy, Enter uvolní kurzor) | todo; WI-056 závisí na WI-055 | Tab u pravých panelů opraví jen nepřímo: WI-056 je skryje (`//panel` je ukáže). Doplnit do WI-056 acceptance: po `//panel` je kurzor odemčený nebo je vidět nápověda „Tab“ (N) |
| U3 | „spawn jednotek a přiřazení funkcí asi také ne“ | z UI nikdy neodešel POST (0 v `player.log`); automatizace volá `Boot.Zonio.CreateUnit` přímo (`WorkshopAutomation.cs:188`), tlačítko nikdo neklikl (X) | WI-055 oracle `create-link-remove.json`; WI-056 `//spawn`, `//assign` (= `home.bind`, D-045 bod 3) | todo | `//assign` funguje jen pokud upstream umí `home.bind` (`ZonioControlClient.cs:731-752`), jinak čitelná chyba — skutečné přiřazení funkce závisí na WI-057 (I) |
| U4 | „Ze zonia … konzoli, logy a komentáře jako součást kodu, z l2j na admin panel a příkazy … vlevo dole chat panel na příkazy + vyskakovací okna“ | konzole, log view ani admin příkazy v klientu nejsou (grep, X); server má vypnuté ASP.NET logování (`WorkshopServerHost.cs:24,262-264`, X) | WI-056 (registr 12 příkazů `//help…//panel`, přijato D-045 bod 3), WI-055 (logy) | todo | „komentáře jako součást kódu“ řeší jen WI-056 (popis u handleru). Obecné pravidlo pro workery nikde není — kandidát na řádek ve skillu `wi-worker` nebo PD (N) |
| U5 | „Ten ingame panel je strašný“ | dva pravé panely 420×520, `UI.Text`, výběr surových ID šipkami (`ZonioBuildPanel.cs:300-340`, `ZonioHudPanel.cs:99-160`, X) | WI-056 (konzole nahrazuje, panely skryté ve výchozím stavu) | todo | — |
| U6 | „Crafting table (stůl) je textura bez funkce“ | `ZonioDesk3D.cs:59-92` jen kostky + spot, žádná interakce (X) | WI-057 otázka 5 (research) | todo | implementační ticket vznikne až z rozpadu WI-057 (otázka 6) |
| U7 | „esp weather je koule“ | koule = hlava majáku stavu labu `ZonioLabBeacon.cs:57-69` (válec + koule); jednotka `weather` je procedurální deska (X); že ji uživatel vnímal jako stanici = I | WI-057 otázka 4 (meteostanice jako model) | todo | rychlá úleva bez research: popisek/tooltip majáku „stav labu“ (N, malé; patří do WI-056 nebo follow-up) |
| U8 | „Chybí světla, žaluzie“ | rodiny `light`, `blind` v katalogu (`data/workshop/zonio-boards.v0.json:417-419`) i ve fw-lab, ve světě jen PCB (X) | WI-057 otázka 4 | todo | implementace až z WI-057 |
| U9 | „Jednotka nic neměří, pravděpodobně svět nečte hodnoty ze zonio home sim“ | observer čte jen jeden grow-LED běh (`ZonioReadObserver.cs:262-445`); `ZonioUnitDescriptor` bez hodnot (`ZonioModels.cs:117-136`); server bez MQTT klienta, Home Sim :5204 se nečte (X) — hypotéza uživatele potvrzena | WI-057 otázky 1–3 (kontrakt per-unit `values`/`actuators`, MQTT vs fw-lab HTTP); WI-056 `//values` zatím vypíše „telemetrie jednotky zatím není (WI-057)“ | todo | implementace až z WI-057 |
| U10 | „otevřít dashboard → google chrome … server odmítá spojení“ | `ZonioHudPanel.cs:20,201` otevírá `https://localhost:3000/home.html` naslepo; app v jízdě běžela, zastavena s hrou (`play.ps1` `finally`); příčina odmítnutí **neověřena** (`::1` vs `0.0.0.0`, nebo klik po zastavení) — I | WI-055 krok 4 (kontrola dosažitelnosti + změřit `localhost` vs `127.0.0.1`) | todo | — |

## 2. Požadavky na prostředí a proces

| # | Uživatel (2026-11-29) | Výsledek | Stav |
|---|---|---|---|
| P1 | „Gemini workflow předvedla slabé výsledky“, „orchestrace je stavěná pro Claude Opus … heavy kontext“ | příčina hlavně v prostředí: acceptance bez akce cestou hráče, reviewer neověřoval sám, 23/24 schváleno napoprvé (env-gaps §2) | PD-009 přijato (D-045); `ORCH_RULES` v supervizoru doplněno 2026-12-01; runner D-046 (Claude výchozí, agy paralelně, `spread`) — hotovo |
| P2 | „1. Chci orchestrátorům povolit subagenty“ | PD-008; `.claude/agents/wi-explore.md` (haiku), `wi-verify.md` (sonnet) | hotovo (WI-054 `done`) |
| P3 | „2. založit cleanup (rozpory a duplikace v mem vrstvě)“ | `tools/knowledge/audit-memory-layer.py` + skill `wi-cleanup` | hotovo (WI-054 `done`, merge `7ff4b25`) |
| P4 | „… a QA skilly/nástroje/agenty“ | skill `wi-qa` + `run-lab.ps1` + oracle = WI-055 | todo. **Mezera (N):** „QA agent“ nemá žádný ticket — pojmenovaný subagent pro reviewera (např. `.claude/agents/wi-qa-run.md`, model sonnet: spustí `run-lab.ps1 -Oracle`, vrátí PASS/FAIL/INVALID RUN s cestami, verdikt nedělá; vzor Zonio `zonio-run.md`). Přidat do WI-055 nebo jako navazující malý ticket |
| P5 | „Proveď research“ (nedostatky prostředí) | `research/claude/env-gaps-20261129.md` | hotovo |
| P6 | „Projekty navzájem sdílí společné funkce (bez kn5 personal use only částí)“ | KN5 pryč z what_if = WI-061 | `review` (čeká na orchestrátora). Navazující follow-upy: race_game cesty mimo KN5 (`follow-ups.md:83,89`), 14 projektů `tests/NightRacer.*` (`follow-ups.md:84`), přejmenování `--kn5-*` CLI (`follow-ups.md:88`) |
| P7 | „Znalosti projektů si načti přes levnější agenty … hlubší research/práce přes ticket“, „hodně nástrojů a znalostí … v /zonio_app“ | PD-008; Zonio nástroje na místě (`wiki/concept/external-tools-zonio.md`, env-gaps §4); WI-055 a WI-057 je čtou na místě | hotovo / zabudováno v briefech |

## 3. Co je potřeba udělat s tickety (pořadí podle handoveru 2026-12-01)

1. **Review WI-061** (`review`): rozhoduje před herními tickety jen tím, že uvolní cesty; s WI-055..057 nesdílí soubory.
2. **Re-handoff WI-055** (první herní ticket, GPU): `pool.py handoff WI-055`, ve worktree `git merge main` (worktree je na `5dce4f9`, chybí mu WI-054 vrstva, `.agents/skills.json` a runner D-046), `launch-line --gpu yes` bez `--runner`. **Brief je zastaralý v bodě runneru:** „Runner Claude (důvod: Gemini …)“ → po D-046 rozhoduje supervizor; GPU ticket ale přirozeně poběží jen jeden. Doplnit do briefu případně P4 (QA agent) a nic jiného neměnit.
3. **WI-056** po `done` WI-055 (závislost v poolu); zvážit doplnění acceptance z U2 (Tab/kurzor u `//panel`) a U7 (popisek majáku).
4. **WI-057** (Research, 1/3 slotu, bez GPU) může běžet hned souběžně s WI-055 — disjunktní cesty (`research/claude/wi057-zonio-unit-telemetry.md`). Je to jediná cesta k U6, U8, U9; implementační tickety vzniknou z jeho otázky 6.
5. WI-058/WI-060 (elektro research) nezávisle; WI-059 po WI-058.

## 4. Rozhodnutí uživatele, která platí (neptat se znovu)
- D-045: PD-009 funkční akceptace; sada příkazů konzole WI-056 přijata; „přiřazení funkce“ = vazba jednotky na zařízení Home Sim (`home.bind`); WI-055 smí převzít `play.ps1`; KN5 jen NightRacer; stažení manuálů SolaX povoleno; pořadí: mem vrstva → herní tickety (mem vrstva je hotová).
- D-046: runner výchozí Claude, agy paralelně podle limitů.

## 5. Návrhy úprav nástrojů (z pěti průzkumů 2026-11-29 + stav k 2026-12-01)

Zdroj: zprávy subagentů relace `69ab0f43` (audit paměti, Gemini pipeline, chyby Dílny, nástroje Zonia, existence cest; výpisy v git-ignored `artifacts/tmp/intake-20261201/`), shrnuté v env-gaps §1–§4. Ověřeno 2026-12-01: `pin-subagent-model.js` není zapnutý v žádném `settings*.json` (globálně běží jen Zonio `context-router.js`); `mutate.js` má kořen natvrdo Zonio (`findProjectRoot(__dirname)`, `mutate.js:36-38`).

**a) Pokryto tickety nebo hotovo**

| # | Návrh | Zdroj nálezu | Stav |
|---|---|---|---|
| T1 | Kanonický spouštěč labu místo `run-manual.ps1` (moduly Reality 1, upstream, porty) | Dílna #master: `run-manual.ps1:8-12`, `WorkshopServerHost.cs:40,789-803` | WI-055 krok 1 |
| T2 | Server request log (ASP.NET logování vypnuté `WorkshopServerHost.cs:24,262-264`, `run-server.ps1` bez log souboru) | Dílna „Console/log“ | WI-055 krok 2 (`RequestLog.cs`) |
| T3 | Klientský UI log (kliky, OpenURL, zámek kurzoru), nikdy `persistentDataPath` (C:) | Dílna #3, #7 | WI-055 krok 2 (`WorkshopUiLog.cs`) |
| T4 | Oracle cestou hráče: klik přes `EventSystem.RaycastAll` místo přímého `Boot.Zonio.CreateUnit` (`WorkshopAutomation.cs:188`); screenshot z hráče (`ScreenCapture`), protože `PrintWindow`/`CopyFromScreen` hráče nezachytí (follow-up WI-017) | Gemini #2, Dílna #3 | WI-055 krok 3 |
| T5 | Kontrola dosažitelnosti dashboardu před `OpenURL` | Dílna #7 | WI-055 krok 4 |
| T6 | Sjednotit porty upstreamu: `viz/server.mjs` 4173, Workshop výchozí 4174 (`ZonioReadObserver.cs:22-23`), `play.ps1` 4175 | Dílna „data path“ | WI-055 krok 1 (parametr, nic nehádat) |
| T7 | Skill `wi-qa` (PASS/FAIL/INVALID RUN, mock-zelený ≠ živý) | Gemini #1 (WI-038..040 mock vs WI-044 živý) | WI-055 krok 5 |
| T8 | `ORCH_RULES` v supervizoru tlačily ke schválení na důkazech workera | Gemini #2 | hotovo 2026-12-01 |
| T9 | Audit duplicit/rozporů/cest v paměťové vrstvě (místo Zonio `instruction-duplicate-audit.js`, `lint-instruction-links.js` bez `--root`) | audit paměti, Zonio inventura | hotovo, WI-054 |
| T10 | Neutrální jádro + runner přílohy; agy instrukce (`~/.gemini/GEMINI.md` 0 B, žádný `GEMINI.md`) | Gemini #2, audit paměti §4 | hotovo, WI-054 + `.agents/skills.json` (D-046 commit `2da3d63`) |
| T11 | Pojmenovaní subagenti s připnutým modelem (vzor Zonio `.claude/agents/`) | Zonio inventura D | hotovo, WI-054 (`wi-explore`, `wi-verify`) |
| T12 | Runner podle kvót, Claude + agy paralelně (kvóta agy „Individual quota reached“ zastavila orchestraci na 167 min) | Gemini #1 | hotovo, D-046 |

**b) Otevřené návrhy bez ticketu (N, rozhoduje orchestrátor)**

| # | Návrh | Proč (zdroj) | Doporučení |
|---|---|---|---|
| T13 | **Approve brána podle acceptance:** review soubor s řádkem PASS/FAIL/neměřeno ke každému acceptance kritériu; `pool.py approve` odmítne, když je některé FAIL nebo neměřeno bez výslovné výjimky | WI-052 schválen, ač `measure-reality1-assembly.ps1` skončil `linkStatus="rejected"` a kroky 3–5 neběžely; WI-034 schválen s `observations: 0` (Gemini #1) | malý ticket na `agent_pool/scripts/pool.py` + šablona review; je to přesně díra, kterou PD-009 popisuje slovy, ale nic ji nevynucuje |
| T14 | **Commit stavu poolu hlídaný nástrojem:** konec relace orchestrátora (nebo supervizor po jeho běhu) ověří, že projekce poolu (`agent_pool/{jobs,agents/*/state,agents/*/inbox,_pool.md,events.jsonl}`, `TASKS.md`) nejsou necommitnuté | 40+ souborů WI-030..053 necommitnuto, dohnáno `1276aee` (Gemini #1) | kontrola v `trim-handover.py` nebo nový krok `verify-hygiene.ps1` (varování) |
| T15 | **QA runner subagent** `.claude/agents/wi-qa-run.md` (vzor Zonio `zonio-run`: haiku/sonnet, spustí připravený `run-lab.ps1 -Oracle`, vrátí verdikt s cestami, sám nerozhoduje) | uživatel „QA skilly/nástroje/agenty“; Zonio inventura D | přidat do WI-055 (zná `run-lab.ps1`) nebo hned po něm |
| T16 | **Mutant bez Zonio `mutate.js`:** `mutate.js` cílí jen na Zonio kořen → WI-055 musí použít vlastní `--oracle-mutant`; obecný malý Python mutační runner do `tools/review/` (myšlenka už v `wiki/concept/external-tools-zonio.md`, řádek `mutate.js`) | ověřeno `mutate.js:36-38` | do WI-055 brief jen poznámku; obecný runner až když bude druhý uživatel |
| T17 | **`pin-subagent-model.js` (PreToolUse nad Agent) pro what_if** | nepřipnutý subagent dědí Opus (Zonio měření 43 % relace, `wiki/concept/delegation-cost-of-subagents.md` v zonio); dnes v what_if hlídá jen disciplína + frontmatter `wi-*` | změna hooků = konfigurace Claude Code → nabídnout uživateli |
| T18 | **Konvence logování a komentářů v kódu** (Zonio `vanilla_v1.11/doc_23_12_25/debug/README.md`: debug výstup se nemaže, je za kategorií/flagem, neočividný debug se komentuje; `service-logger.js` kategorie a úrovně) | uživatel „konzoli, logy a komentáře jako součást kodu“ (U4) | jedna stránka wiki + odkaz z `wi-worker`; WI-055/056 ji naplní v Dílně |
| T19 | **UI vysvětlí, proč je akce zakázaná:** tlačítka `interactable` jen při `canAssemble` + volném slotu (`ZonioBuildPanel.cs:197-200`), read-only upstream dá `canAssemble=false` bez vysvětlení (I) | Dílna #3 | do acceptance WI-056 (každý příkaz vrací OK nebo důvod — rozšířit i na skryté panely) |
| T20 | **Globální Zonio `context-router.js` v what_if relacích** | běží z `~/.claude/settings.json` pro všechny projekty; jeho karty mají Zonio slovník (Zonio inventura A); zda v what_if přidává šum, neověřeno | ověřit `--explain` na what_if promptech, případně podmínit cestou projektu (zonio lane) |
| T21 | Follow-upy z review WI-054: `tests/knowledge` do `scripts/test.ps1`; RAG případ pro paměťovou vrstvu; `make-prompt.py` kopíruje PD-002 do promptů | `follow-ups.md:92-94` | jeden malý údržbový ticket |
| T22 | race_game cesty mimo KN5 (`veg_lab_species.py:60`, `build_vegetation.py:33`, `osm_extract.py:67`, `run_ab.py:65`), 14 projektů `tests/NightRacer.*`, přejmenování `--kn5-*` | `follow-ups.md:83-84,88-89` | potřebuje rozhodnutí uživatele: sdílené úložiště dat/assetů mimo oba repa, nebo povinná env proměnná |
| T23 | Home Sim port: `5204` v komentáři kódu vs `3004` v README (`zonio_app/simulace/home/server.js`) | Dílna „data path“ | vyřeší WI-057 (otázka 2) |

## 6. Otevřené pro uživatele
- Žádná blokující otázka. Výběr rodin pro první zařízení v místnosti a „live“ režim Home Sim položí WI-057 (otázka 7).
- Neblokující, k rozhodnutí: T17 (zapnout hook `pin-subagent-model.js` pro what_if — změna konfigurace Claude Code), T22 (kam s daty/assety sdílenými s race_game mimo KN5).

## 7. Stav zpracování (doplněno 2026-12-01 večer)
- T13, T14, T21 → WI-062; T15, T16, T18 → brief WI-055; T19 + U2, U7 → brief WI-056; T23 → brief WI-057 (commity `a358a79`, `a608780`).
- T17, T22 rozhodnuty uživatelem 2026-12-01 → D-047: hook `pin-subagent-model.js` v `.claude/settings.json` (ověřeno: nepřipnutý `general-purpose` odmítnut, `wi-explore` projde), ADR-018 + WI-063 (commit `9401627`). §6 tím uzavřen.
- T18 jako obecné pravidlo pro workery a T20 → `agent_pool/shared/follow-ups.md` (§ Z review WI-054).
