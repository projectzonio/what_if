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

## 5. Otevřené pro uživatele
- Žádná blokující otázka. Výběr rodin pro první zařízení v místnosti a „live“ režim Home Sim položí WI-057 (otázka 7).
