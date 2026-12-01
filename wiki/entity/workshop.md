---
type: entity
sources:
  - src/WhatIf.Workshop/BuildingModel.cs
  - src/WhatIf.Workshop/BuildingGenerator.cs
  - src/WhatIf.Workshop/SiteModel.cs
  - src/WhatIf.Workshop/SiteLayout.cs
  - src/WhatIf.Workshop/Modules.cs
  - src/WhatIf.Workshop/Elevator.cs
  - src/WhatIf.Workshop/Clock.cs
  - src/WhatIf.Workshop/WorkshopDefaults.cs
  - tests/WhatIf.Workshop.Tests/Program.cs
  - src/WhatIf.Workshop.Server/WorkshopServerHost.cs
  - src/WhatIf.Workshop.Server/WorkshopEventHub.cs
  - src/WhatIf.Workshop.Server/WorkshopStateStore.cs
  - src/WhatIf.Workshop.Server/ProtocolModels.cs
  - src/WhatIf.Workshop.Server/Program.cs
  - tests/WhatIf.Workshop.Server.Tests/Program.cs
  - architecture/workshop/PROTOCOL-v0.md
  - data/workshop/building.skyscraper.v0.json
  - data/workshop/site.v0.json
  - data/workshop/modules.v0.json
  - tools/whatif-workshop/run-server.ps1
  - agent_pool/shared/reviews/WI-014.md
  - agent_pool/shared/reviews/WI-013.md
  - research/claude/wi016-megatower-sizing.md
  - agent_pool/shared/briefs/WI-013.md
  - agent_pool/shared/briefs/WI-014.md
  - agent_pool/shared/briefs/WI-015.md
  - agent_pool/shared/reviews/WI-016.md
  - agent_pool/shared/reviews/WI-015.md
  - agent_pool/shared/reviews/WI-025.md
  - research/claude/wi057-zonio-unit-telemetry.md
  - agent_pool/shared/reviews/WI-057.md
  - tools/whatif-workshop/run-lab.ps1
  - tools/whatif-workshop/lab-oracle.ps1
  - tools/whatif-workshop/zonio-preflight.ps1
  - tools/whatif-workshop/test-zonio-preflight.ps1
  - agent_pool/shared/reviews/WI-067.md
  - src/WhatIf.Workshop.Server/RequestLog.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopUiLog.cs
  - agent_pool/shared/reviews/WI-055.md
  - agent_pool/shared/briefs/WI-025.md
  - architecture/workshop/ZONIO-REALITY1-BASELINE.md
  - architecture/workshop/ZONIO-AB-EXPERIMENT-PROTOCOL.md
  - agent_pool/shared/reviews/WI-028.md
  - agent_pool/shared/reviews/WI-029.md
  - src/WhatIf.Workshop.Server/ZonioReadObserver.cs
  - src/WhatIf.Workshop.Server/wwwroot/viewer/index.html
  - src/WhatIf.Workshop.Server/wwwroot/viewer/viewer.js
  - src/WhatIf.Workshop.Server/wwwroot/viewer/viewer.css
  - tests/WhatIf.Workshop.Server.Tests/ZonioObserverTests.cs
  - data/workshop/modules.reality1.v0.json
  - agent_pool/shared/reviews/WI-030.md
  - tools/zonio-lab/zonio-lab.mjs
  - tools/zonio-lab/lib.mjs
  - tools/zonio-lab/test.mjs
  - tools/zonio-lab/contracts/negative-control-sensor-loss.json
  - agent_pool/shared/reviews/WI-031.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopBootstrap.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopClient.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopHud.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopOptions.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopAutomation.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopWalker.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WhatIf.Workshop.Client.asmdef
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioModels.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioWorkshopClient.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDesk3D.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioLabBeacon.cs
  - engine-unity/WhatIf/Assets/Scenes/Workshop.unity
  - engine-unity/WhatIf/Assets/Editor/WorkshopBuilder.cs
  - tools/whatif-workshop/measure-reality1.ps1
  - tools/whatif-workshop/mock-zonio-upstream.mjs
  - agent_pool/shared/reviews/WI-032.md
  - agent_pool/shared/reviews/WI-033.md
  - agent_pool/shared/reviews/WI-034.md
  - architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md
  - decisions/ADR/ADR-017-workshop-bidirectional-units.md
  - agent_pool/shared/reviews/WI-037.md
  - experiments/zonio-lab-ab/RESULTS.md
  - experiments/zonio-lab-ab/summary.json
  - agent_pool/shared/reviews/WI-036.md
  - src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs
  - src/WhatIf.Workshop.Server/ZonioControlClient.cs
  - src/WhatIf.Workshop.Server/ZonioRequestStore.cs
  - tests/WhatIf.Workshop.Server.Tests/ZonioUnitBridgeTests.cs
  - agent_pool/shared/reviews/WI-038.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioUnitAssembler.cs
  - tools/whatif-workshop/measure-reality1-assembly.ps1
  - agent_pool/shared/reviews/WI-039.md
  - agent_pool/shared/reviews/WI-040.md
  - agent_pool/shared/reviews/WI-041.md
  - agent_pool/shared/reviews/WI-042.md
  - tools/zonio-lab/test-reality1-live.ps1
  - experiments/zonio-lab-ab/REALITY1-LIVE-E2E.md
  - agent_pool/shared/reviews/WI-044.md
  - agent_pool/shared/reviews/WI-046.md
  - agent_pool/shared/reviews/WI-047.md
  - agent_pool/shared/reviews/WI-049.md
  - agent_pool/shared/reviews/WI-050.md
  - agent_pool/shared/reviews/WI-051.md
  - agent_pool/shared/reviews/WI-052.md
  - agent_pool/shared/reviews/WI-053.md
  - architecture/workshop/ZONIO-3D-BOARDS-PERIPHERALS.md
  - data/workshop/zonio-boards.v0.json
  - src/WhatIf.Workshop.Server/ZonioBoardCatalog.cs
  - tests/WhatIf.Workshop.Server.Tests/ZonioBoardCatalogTests.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioBoardMeshBuilder.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDupontWireRenderer.cs
  - research/claude/wi041-elektro-architecture.md
  - research/claude/wi042-elektro-mtp-hdo.md
  - decisions/USER_DECISIONS.md
  - decisions/DECISION_LOG.md
updated: 2026-12-01
status: provisional
aliases:
  - dílna
  - workshop
  - mrakodrap
  - megatower
  - holá patra
  - velkoměsto
  - motokárová hala
  - střelnice
  - datacentrum
  - trafostanice
  - venkovní parcela
---

# Dílna (Workshop): mrakodrap s holými patry ve velkoměstě Planety 2.0

Fáze W1. Uživatel 2026-11-23: „Mrakodrap ve městě, trafostanice + generátory, rozvodná síť, datová síť, datacentrum... stačí holá patra“; týž den: „Mrakodrap chci obrovský, aby se vešela dráha na motokáru, střelnice, datacentrum.“ Stav: model (WI-013), localhost server (WI-014) a Unity klient (WI-015) hotové a schválené 2026-11-24, další je motokárová hala WI-017; velikost navrhl research WI-016 (schválen).

## Architektura (rozhodnuto 2026-11-23)
- Model `src/WhatIf.Workshop` (`netstandard2.1`, bez balíčků a Unity typů) sdílí server i Unity jako DLL, stejně jako knihovny [[what-if-planet-runtime]].
- I single-player = localhost server (WI-014, HTTP + WebSocket, protokol v0) + klient; autoritu má server.
- Unity scéna se staví v `engine-unity/WhatIf` (importováno z `race_game` v `WI-027`, [[what-if-unity-vehicle-base]]). Viz [[what-if-project]].
- Budova = `BuildingSpec` → `BuildingGenerator` → holá patra (deska, sloupy, jádro, sloty). Pásy pater (`bands[]`) mají vlastní výšku a rastr sloupů. `columnSpacing = 0` znamená halu bez vnitřních sloupů (motokára, střelnice).
- Výtah je teleport (`TeleportElevator`), proto se kreslí jen aktuální patro.
- Moduly se vyměňují přes `ModuleRegistry` a `ModuleSelection` (role → implementace). Hodiny bere z PC (`SystemClock`).

## Model v kódu (WI-013, `src/WhatIf.Workshop`)
- DTO jsou `[Serializable]` třídy s veřejnými camelCase poli. Unity `JsonUtility` i `System.Text.Json` s `IncludeFields` je čtou bez další vrstvy. `ModuleSelection` je pole `bindings[{role, implementation}]`, ne slovník.
- Souřadnice budovy jsou lokální: půdorys `[0,width] × [0,depth]`, x = východ, z = sever, y = `floor.elevation`. Jádro i šachty mají absolutní `x, z` v rámci budovy (žádné `y`). Šachta nese `doorSide` a `landingOffset`, výstup `ShaftDef` přidává `doorX/Z` a `landingX/Z`.
- Pás (`FloorBandSpec`) má `id`, `fromFloor`, `floorCount`, `floorHeight`, `columnSpacing` a `slotKinds`. Překryv pásů nebo přesah `floorCount` hodí výjimku se jménem pásu. Hala (`columnSpacing = 0`) má sloupy jen po obvodu a nejvýš 4 velké sloty kolem jádra.
- Role v0: `clock` → `pc`, `elevator` → `teleport`, `building-generator` → `grid-v0` (`WorkshopDefaults.CreateRegistry`). Chybějící výběr vyhodí výjimku, tichý default neexistuje.
- Změřený objem (Release, WI-013): budova 150 × 150 m / 300 pater se generuje 38 ms. Běžné patro má 361 slotů a 391 sloupů, celá budova 107 229 slotů. Klient proto dostává jen hlavičku budovy a jednotlivá patra, ne celý `BuildingDef` (WI-014).

## Server v kódu (WI-014, `src/WhatIf.Workshop.Server`)
- `net8.0` + ASP.NET Core minimal API, 0 NuGet balíčků. Poslouchá jen `127.0.0.1` (výchozí port 5280, `0` = volný port). Spuštění: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-server.ps1 -Port 5280 -StateDir artifacts/workshop`.
- Protokol v0 popisuje `architecture/workshop/PROTOCOL-v0.md`. Každá odpověď nese `protocol: v0` a pole DTO na kořeni, takže Unity čte `JsonUtility.FromJson<FloorDef>` bez obálky.
- Endpointy:
  - `GET /v0/health`, `/v0/site`, `/v0/modules`, `/v0/clock`, `/v0/state`;
  - `GET /v0/buildings/{id}` vrací hlavičku bez `columns`/`slots` (11 kB pro 108 pater);
  - `GET /v0/buildings/{id}/floors/{index}` vrací celé patro, neznámé id nebo index = 404;
  - `POST /v0/elevator/request`;
  - WebSocket `/v0/events` (`clock` 1 Hz a `occupant-moved`).
- Data jsou v `data/workshop/`. `building.skyscraper.v0.json` = spec z WI-016: 160 × 120 m, 108 pater, 414,8 m, jádro 36 × 20 m na (62, 50), 8 výtahů 4 × 4 m a 2 schodiště, 6 pásů (patro 5 `karting` je hala, 0 vnitřních sloupů). `site.v0.json` obsahuje věž, trafostanici, generátory, venkovní střelnici `range-300` (320 × 30 m) a ulice. `modules.v0.json` určuje výběr modulů. Pořadí hledání výběru: `--modules-file` > `<state-dir>/modules.v0.json` > `data/workshop`.
- Stav osazenstva je `<state-dir>/state.v0.json`. Zapisuje se atomicky (tmp + rename) a po restartu se načte.
- `totalHeight` je součet floatů (`414.8000000000007`). Výšky proto porovnávej s tolerancí.

## Obsah venkovních parcel (WI-025, `src/WhatIf.Workshop/SiteLayout.cs`)
- `SiteLayoutGenerator.Generate(SiteDef)` vrací `SiteElementDef[]` (kvádry `x, y, z, width, height, depth`, lokálně v parcele, jen z jejího obdélníku). Neznámý druh parcely nevrací nic. Server ani Unity ho zatím nevolají, vykreslení je pozdější ticket.
- `site.v0.json` dává 45 prvků: střelnice (palebná a terčová čára přesně 300 m od sebe, zadní val, 2 boční), trafostanice (4 transformátory, domek, 4 díly plotu), generátory (27 kontejnerů, 4 díly plotu). Počty a 300 m jsou z WI-016 ř. 1.4, 1.14 a 1.15, rozměry prvků jsou „návrh, nezměřeno“.
- Příliš malá parcela hodí `ArgumentException`. Minimum se počítá z týchž konstant jako umístění (trafostanice 30 × 46 m).
- Past: kolo 1 mělo minimum psané zvlášť a 214 rozměrů trafostanice vrátilo překrývající se transformátory; test jedné velikosti to neviděl. Generátor nad libovolným obdélníkem proto testuj přes rozsah rozměrů.
- Druh `range-300` je `PlotKinds.Range300` (`SiteModel.cs:15`), přičemž `SiteLayoutGenerator.Range300PlotKind` (`SiteLayout.cs:45`) zůstává jako zpětně kompatibilní alias (`WI-047`).

## Unity klient (WI-015, v race_game, schválen 2026-11-24)
- Kód je v repu race_game (merge `9146628d`): `engine-unity/NightRacer/Assets/Scripts/Workshop/` (namespace `WhatIf.Workshop.Client`, asmdef bez `Assembly-CSharp`, jediná reference `WhatIf.Workshop.dll`), scéna `Assets/Scenes/Workshop.unity`, builder `Assets/Editor/WorkshopBuilder.cs`. Tento repo nese jen evidenci (`agent_pool/shared/reviews/WI-015.md`).
- Třídy: `WorkshopClient` (HTTP přes `UnityWebRequest` + `JsonUtility` do DTO z DLL, WebSocket `/v0/events` s reconnectem), `FloorBuilder` (jedna mesh a materiál na typ prvku, kreslí jen aktuální patro), `WorkshopWalker` (WASD + myš), `ElevatorPanel` (dosah `TeleportElevator.DefaultDoorReachMeters` = 2 m, `POST /v0/elevator/request`), `WorkshopHud` (patro, pás, výška, hodiny; bez serveru celoobrazovková chyba, žádný offline režim).
- DLL: race_game `tools/whatif-workshop/sync-workshop-dll.ps1` ji builduje z tagu `WHATIF_REF` (`workshop-v0`); volá ho `tools/game-unity/sync-sdk.ps1`. Spuštění pro člověka: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1` (z race_game; sám nastartuje server z `D:/workspace/what_if`).
- Změřeno (i3-1215U/UHD, 1080p): P95 4,5 ms patro 0, 4,3 ms patro 5. Jízda uživatele OK: „výtah funguje, patra čitelná“.
- Pasti: race_game `Directory.Build.props` vyřadí zdroje pod `artifacts/` z globu (zdroj DLL se rozbaluje do `D:/workspace/dev-cache/`); v manifestu chybí modul `screencapture` (snímky přes `ReadPixels`).

## Čas (uživatel 2026-11-24, USER-002)
„Simulace mají manipulaci času. what_if jako takový musí mít čas serveru, v časové bublině dílny (mrakodrapu) se řídíme zonio simulací.“ Svět = čas serveru, 1:1 s reálným časem, bez zrychlení. Dnešní `SystemClock` (role `clock` → `pc`) je jen v0.

**Konečné znění (uživatel 2026-11-25, D-029, znovu se neptat):** „V simulaci jednotek používáme zrychlení času, už jsem na to odpovídal v několika chatech, lab bude ve 2 realitách- 1 realita je čistě zobrazení zonio simulací- interaktivní frontend s fyzikou reálného světa. V 2. realitě online/kampaň čas serveru- neumožnuje manipulaci času.“ Realita 1 = Zonio lab (zrychlení času v simulacích jednotek, interaktivní frontend). Realita 2 = What If online i kampaň (čas serveru, žádná manipulace ani bublina). Citát z 2026-11-24 výše je v části o bublině mrakodrapu nahrazený. **Potvrzeno D-038 (2026-11-25 13:40):** realita 1 = frontend pro zonio s manipulací času, realita 2 = herní čas serveru; časová kapsle ani bublina nebude (D-040, uživatel: „Časovou bublinu/kapsli vynecháme- uděláme 2 reality.“).

**Fyzika reality 1 (D-043, uživatel 2026-11-25 „3. Ano“ na návrh dohledu):** počítá ji simulace Zonia podle fixních pravidel, server What If se reality 1 nedotkne. Unity kreslí a posílá zásahy jako události se simulovaným časem, geometrie je předpočítaná podle rozmístění. Kolize a gravitace v Unity běží jen při 1× a simulaci neovlivňují; se skutečnou jednotkou jen 1×. Reality sdílejí jen verzovaná data. Otevřený zůstává rozsah interaktivity zobrazovače.

**Dílna je dvojí (uživatel 2026-11-24, rozšířeno 2026-11-27 `D-044`):**
- *Zonio lab (Realita 1):* úplně odtržená od What If. Původně `D-019` („Unity dílna je pouze zobrazovač dat a plně se podřídí zonio simulacím“); od `2026-11-27` (`D-044` bod 2) rozšířeno pro sestavování Zonio jednotek na **obousměrnou interakci**: jednotka sestavená v Zonio sim (backend) se objeví/sestaví ve hře a jednotka postavená ve hře se vytvoří v Zonio sim, přičemž čtecí část Reality 1 i autorita stavu v Zonio sim zůstávají (kontrakt připraví `WI-037` / `ADR-017`).
- *What If (Realita 2):* kopie Dílny jako základna hráče, řízená časem serveru What If (dnešní server WI-014 + klient WI-015).
Rozhodnutí: `decisions/USER_DECISIONS.md` („Rozhodnutí 2026-11-24“, „Odpovědi uživatele 2026-11-27 (~13:10, přes dohled)“) a `decisions/DECISION_LOG.md`.

## Velikost (WI-016, všechno návrh, nezměřeno)
- Doporučení: 160 × 120 m, 108 pater, ≈ 415 m. Pásy: technika, 2 patra datacentra, motokárová hala 12 m bez sloupů (trať 800 m), střelnice 10 / 25 / 50 m. Střelnice 300 m se do věže nevejde (potřebuje ≥ 290 m otevřeno k nebi), patří na venkovní parcelu.
- Výška ani půdorys nenarážejí na přesnost floatu (ulp 0,061 mm v 1 km) ani na zakřivení (0,5 mm přes 160 m). Výška je volba uživatele, ne limit.
- Skutečné meze:
  - Budova za `UnloadRadius` 760 m zmizí, protože obsah existuje jen v blízkých sektorech ([[what-if-planet-far-layer]] kreslí jen terén). Potřebuje vlastní landmark LOD a kolider, nezávislé na sektorech. Dohled vrcholu je 72,7 km pro 415 m a 113 km pro 1 km.
  - Velkoměsto zatíží rozpočet stavby sektoru 3 ms. Sektor se sídlem už měřil 3,14 ms (FAIL).
  - Obsah pater.
- Budova je serverový objekt s vlastním rámcem (jedna kotva), ne obsah sektoru. Sektory pod ní dostanou rovnou podložku.

## Velkoměsto
- Dnes existují sídla `Village / Town / City` s poloměry 450 / 900 / 1400 m (`src/WhatIf.Planet.Anchors/Settlements.cs:30-36`, [[what-if-planet-anchors]]).
- Návrh WI-016: třída `Metropolis`, poloměr 2,5 km, bloky 120 m, výškové budovy jako low-poly obálky. Kandidátní místo je spawn `p20_city` (pobřežní nížina, reliéf 2,3 m). Zatím neověřeno, že tam kotva vznikne.

## Měření a navazující práce
- Plán m1..m9 (≤ 1 h): landmark z 10 / 50 / 100 km, cold worst stavby sektoru velkoměsta ≤ 3 ms, P95 v hale ≤ 16,7 ms, far plane, noční okna, kolize letadla. Detail je v research §6.
- Navržené tickety: velkoměsto, umístění věže + landmark, hala v Unity, měřicí běh, venkovní střelnice a parcela trafostanice/generátorů. Založí se po potvrzení velikosti uživatelem.

## Zonio Lab (Realita 1) — backend, `/viewer/`, Unity a A/B runner (`WI-028`..`WI-034`)
- **Čtecí kontrakt a server (`architecture/workshop/ZONIO-REALITY1-BASELINE.md`, `WI-028`, `WI-030`, `WI-033`):** `WhatIf.Workshop.Server` v Realitě 1 pouze čte (`HTTP GET` + read-only soubory stop), nikdy nepíše `POST /ai/v1/control`. Aktivní lokální zdroje pravdy v `D:/workspace/zonio_app`: Node backend `:3000` (proxy `/api/ai-bridge/v1/*` s autentizací), `fw_twin_cpp/viz/server.mjs` (`:4173`), `soak/read-only-bridge.mjs` (`:4174` jen `GET`). Pozor na past `event-bus.mjs`: `bufferMax = 20000`, neznámý kurzor v `eventsSince` tiše vrátí události od `0`; proto `ZonioReadObserver` parsuje `evt_(\d+)` a drží 5stavový automat (`CONTIGUOUS`, `CURSOR_EVICTED`, `NEW_RUN`, `FINISHED_ARCHIVE`, `UPSTREAM_OFFLINE`).
- **Implementace v `WhatIf.Workshop.Server` (`WI-030`, `WI-033`):** role `zonio-observer` (`IZonioObserver`, výchozí `"http-read-v1"`) je registrovaná v `WorkshopServerHost.cs` (`src/WhatIf.Workshop` zůstává beze změny); aktivuje se jen v profilu Reality 1 (`data/workshop/modules.reality1.v0.json`), zatímco výchozí `data/workshop/modules.v0.json` (Realita 2) observer nevytváří a `/v0/zonio/*` vrací `404 zonio-observer-disabled`. Od `WI-033` jsou upstream i autentizace konfigurovatelné přes CLI/env (`--zonio-upstream-url`/`ZONIO_UPSTREAM_URL`, `--zonio-upstream-prefix`/`ZONIO_UPSTREAM_PREFIX` včetně `/api/ai-bridge/v1`, `--zonio-upstream-token-env`/`ZONIO_UPSTREAM_TOKEN` bez logování hodnoty, `--zonio-dashboard-url`/`ZONIO_DASHBOARD_URL`, `--zonio-poll-ms`, `--zonio-runs-root`; výchozí zůstává `:4174` + `/ai/v1`). `dashboardUrl` je **HTTPS-only** (výchozí `https://localhost:3000/home.html`; `http://` vyhodí `ArgumentException` v serveru a v `/viewer/` zablokuje odkaz štítkem `HTTPS-only`). Statický interaktivní read-only `/viewer/` (`wwwroot/viewer/{index.html,viewer.js,viewer.css}`, 0 npm/CDN) podporuje přepínání křivek (`pwmPct`, `measuredLux`, `canopyTempC`), časové okno (`Last 60`/`200`/`All 600` + posuvník), výběr běhu z `/v0/zonio/runs` a detail bodu/`gap`. `ZonioPollIntervalMs` (`1000 ms`) a `maxPoints = 600` (`MaxSeriesCapacity = 20000`) jsou „návrh, nezměřeno“.
- **Unity klient Reality 1 (`WI-032`, `engine-unity/WhatIf/Assets/Scripts/Workshop/`):** čistě read-only vůči Zonio simulaci (D-019, D-043; při `404 zonio-observer-disabled` zůstává skrytý a Realita 2 běží beze změny). `ZonioModels.cs` (camelCase DTO pro `JsonUtility`), `WorkshopClient.cs` (single-slot `WS /v0/events` `zonio-state`), `ZonioWorkshopClient.cs` (polling `/v0/zonio/{state,series,runs}`, pevný kruhový buffer `ZonioRingBuffer[600]`, obnova `NEW_RUN`/`CURSOR_EVICTED`), `ZonioHudPanel.cs` (uGUI `1920x1080` přes `"UnityEngine.UI"` v `WhatIf.Workshop.Client.asmdef`, `LegacyRuntime.ttf`, předalokovaná `Texture2D` + `Color32[]` bez neomezeně rostoucích per-frame alokací, `Tab` zámek kurzoru v `WorkshopWalker.cs`, HTTPS-only `dashboardUrl` + `--zonio-dashboard-url` s odmítnutím `http://`), `ZonioDesk3D.cs` (3D pracovní stůl na patře 0 u výtahu `e1`) a `ZonioLabBeacon.cs` (5stavový automat `idle`/`ticket_claimed`/`process_alive`/`measuring`/`waiting_user` + `offline`). Ověřeno přes `tools/whatif-workshop/measure-reality1.ps1` + `mock-zonio-upstream.mjs`: kill/restart obnova (`run_002`, `gapCount=1`, `writeCount=0`), 1080p na i3-1215U/UHD (`vsync=0`) po reworku: patro 0 P95 `5.650 ms` (latence P50 `3.319 ms`, P95 `81.097 ms`), patro 5 P95 `4.697 ms` (latence P50 `4.913 ms`, P95 `144.245 ms`), `PeakWorkingSet64` `311.08 MB`. Past: `engine-unity/WhatIf/Library/` a `UserSettings/` nejsou v `.gitignore`, před `verify-hygiene.ps1` se `ScriptAssemblies` ukládají do `artifacts/`.
- **Opakovatelný A/B protokol a runner (`architecture/workshop/ZONIO-AB-EXPERIMENT-PROTOCOL.md`, `WI-029`, `WI-031`, `WI-034`, [[external-tools-zonio]]):** `run-grow-led-soak.mjs` v `zonio_app/simulace` (lokální commit `61a133b` schválený uživatelem 2026-11-27, bez pushe) izoluje `runId`, NVS (`--empty-nvs`), porty a MQTT prefix (`zonio/sim/v4/<last16>`), měří wall-clock (`time.speed = 1`) a nově podporuje zpětně kompatibilní `--grow-led-exe`/`SOAK_GROW_LED_EXE`, `--weather-exe`/`SOAK_WEATHER_EXE`, `--out-dir`/`SOAK_TEMP_ROOT` (vynucené `D:\` přes `ensureDPath`) a `--seed` (`50/50` soak unit testů). Wrapper `tools/zonio-lab/` (`zonio-lab.mjs`, `lib.mjs`, `contracts/negative-control-sensor-loss.json`, `9` unit testů v `test.mjs`) umí `run-aa`, `run-ab` (`--baseline-grow-led-exe`, `--baseline-weather-exe`, `--candidate-grow-led-exe`, `--candidate-weather-exe`, `--out-dir`, `--seed`), `run-negative` (`test-the-test`) a `compare`, zapisuje manifest (`whatif-zonio-ab-manifest.v1`) a `summary.json` (`whatif-zonio-ab-summary.v1`) s `idempotencyKey = <baselineRunId>__<candidateRunId>`, `fwPath`/`fwSha256`/`weatherPath`/`weatherSha256` a `seed`, vynucuje `D:\` (PD-007) a zámek `broker.lock`, a nastavuje `MQTT_BROKER_URL=127.0.0.1:1883` při zachování `.env` přihlašovacích údajů. Živě ověřeno `aa_wi031_live` (`PASS`, 30 s, `PARTIAL_PASS` povolen), `neg_wi031_live` (`observedVerdict: FAIL`, `testTheTestVerdict: PASS`) a `ab_wi034_live` (`INCONCLUSIVE`: baseline `PARTIAL_PASS` `15` pozorování, stávající `fw_twin_grow_led_v4_candidate.exe` z 2026-07-21 odmítl Gate config `500: {"status":"error"}`, `observations = 0`); všechny numerické prahy A/A a A/B jsou `provisional: true` („návrh, nezměřeno“).
- **Obousměrné sestavování jednotek v Dílně Reality 1 (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md`, `WI-037`, `D-044` bod 2, [[planetary-engine-research]]):** autorita stavu jednotek zůstává výhradně v Zonio sim a čtecí větev (`WI-030`/`032`/`033`) i Realita 2 (`404 zonio-observer-disabled`) zůstávají zachovány; `WhatIf.Workshop.Server` vystaví loopback gateway (`GET /v0/zonio/units`, `POST /v0/zonio/units`, `POST /v0/zonio/units/{unitId}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{requestId}`, `WS /v0/events` `zonio-units-delta` + `zonio-request-status`) s povinným `idempotencyKey` (SHA-256 kontrola těla -> `409`), atomickou perzistencí `zonio-units.v0.json` / `zonio-assembly-requests.v0.json` a striktním zachováním sim-only pojistek z `D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:19-25` (zákaz `gate.configcmd.real`, MAC mimo `AA:BB:CC:DD:EE:`, `base_topic` mimo `zonio/sim/...`, `controllers.db`, zápisu proti `:4174`/`:3000`). Mezery v `zonio_app` HTTP `/ai/v1/control` (`link.create`/`link.remove`/`fw.close`, `/ai/v1/families`) jsou zdokumentovány pro samostatný krok; všechna prahová čísla (`1000 ms`, `4 Hz / 250 ms`, `45 s`, `1000` záznamů) jsou „návrh, nezměřeno“ a technický kontrakt `ADR-017` zůstává `Proposed` do ověření implementace.

- **Obousměrná vrstva v `WhatIf.Workshop.Server` (Krok 2, `WI-038`):** role `zonio-unit-bridge` (`"http-bridge-v1"`, aktivní pouze v `data/workshop/modules.reality1.v0.json`; Realita 2 vrací `404 zonio-observer-disabled`, absence bridge `404 zonio-unit-bridge-disabled`). `ZonioUnitRegistry` se napojuje na `ZonioReadObserver.PollObservedAsync`, probuje `/api/families` (jen při výchozím prefixu `/ai/v1`) nebo `<prefix>/families` a při `404`/`405` nastavuje `capabilities.canAssemble = false` (`501 write-upstream-readonly` při zachované čtecí větvi), rekonstruuje `units[]`/`links[]` s deterministickým umístěním sim-first jednotek na patře `0` a posílá `WS zonio-units-delta` (throttle `250 ms` / `4 Hz` — „návrh, nezměřeno“; při `NEW_RUN`/`CURSOR_EVICTED` okamžité `resetRequired = true`). `ZonioControlClient` + `ZonioRequestStore` obsluhují `GET /v0/zonio/units`, `POST /v0/zonio/units`, `POST /v0/zonio/units/{unitId}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{requestId}` + `WS zonio-request-status` s `idempotencyKey` (`^[A-Za-z0-9_.:-]{1,128}$` + SHA-256 kanonického těla -> `200` replay / `409` mismatch), `expectedRunId` (`409 run-mismatch`), kontrolou slotu (`409 slot-occupied`), atomickou perzistencí `zonio-units.v0.json` + `zonio-assembly-requests.v0.json` (retence `1000`, timeout `45 s` — „návrh, nezměřeno“), kill/restart obnovou proti prvnímu `snapshot` bez tichého opakování `fw.mount` a `403` pojistkami (`gate.configcmd.real`, `x-fwtwin-hw-token`, MAC mimo `AA:BB:CC:DD:EE:`, `base_topic` mimo `zonio/sim/...` nebo `> 63` B UTF-8). `src/WhatIf.Workshop/**` zůstává beze změny, `0` NuGet balíčků; opravena poznámka v `PROTOCOL-v0.md:5` a vše ověřeno v `ZonioUnitBridgeTests.cs`.
- **Rozšíření Zonio Lab HTTP rozhraní (Krok 1, `WI-039`, `D:/workspace/zonio_app/simulace` lokální commit `c68dee6` bez pushe, [[external-tools-zonio]]):** do `ALLOWED_ACTIONS` v `fw_twin_cpp/viz/ai-routes.mjs` přidány `link.create`, `link.remove` a `fw.close` + ukládání volitelného `idempotencyKey` do `ai.control` + `GET /ai/v1/families` / `/api/fw-twin/families`; v `fw_twin_cpp/viz/server.mjs` přidány `linkCreateForSession`, `linkRemoveForSession` a `closeInstance` se zachováním `sim.assertSandboxPrefix` (`403` + `ai.control.rejected`) i existujících WS handlerů a `/api/families`; `9/9` route testů v `viz/test/ai-link-families-routes.test.mjs` a `ai-home-routes.test.mjs` (`2` pre-existující selhání `fw_twin_radar.exe` v celém adresáři mimo rozsah).
### Unity Dílna obousměrného sestavování jednotek (`WI-040` — `ZonioUnitAssembler`, `ZonioBuildPanel`, `ZonioWorkshopClient`, `measure-reality1-assembly.ps1`)
- **Krok 3 v `engine-unity/WhatIf` (`WI-040`):** `ZonioModels.cs` zrcadlí camelCase DTO z `ProtocolModels.cs` pro `JsonUtility`, `WorkshopClient.cs` přidává ohraničenou WS frontu (`MaxWsQueueSize = 256` pro `zonio-units-delta`/`zonio-request-status`) a `OnWebSocketReconnected`, `ZonioWorkshopClient.cs` synchronizuje `GET /v0/zonio/units`, `CreateUnit`/`RemoveUnit`/`CreateLink`/`QueryRequestStatus` s `idempotencyKey` a resetem požadavků po `NEW_RUN`, `ZonioUnitAssembler.cs` vykresluje jednotky a vazby na aktuálním patře (`Boot.CurrentIndex`) s předalokovanými materiály a `LegacyRuntime.ttf` (rebuild jen při změně `UnitsVersion`/patra), `ZonioBuildPanel.cs` zobrazuje uGUI stavbu/propojení/odebrání (`READ-ONLY` při `!canAssemble`) a `WorkshopWalker.cs` neuzamyká kurzor nad uGUI; v Realitě 2 (`404 zonio-observer-disabled`) zůstávají skryté. Ověřeno přes `measure-reality1-assembly.ps1` + `mock-zonio-upstream.mjs` (`sim -> Unity`, `Unity -> sim`, `NEW_RUN` `run_002` re-sync, Realita 2 `enabled=False`, 4× `compile-check.ps1`, read-only `measure-reality1.ps1` `writeCount=0`) a 1080p na i3-1215U/UHD (`vsync=0`): patro 0 `P95 = 3.296 ms` (vs `WI-032` `5.650 ms`), patro 5 `P95 = 2.755 ms` (vs `4.697 ms`), `PeakWorkingSet64 = 292.6 MB`. Živý E2E běh Unity -> `WhatIf.Workshop.Server` -> `zonio_app/simulace` (`viz/server.mjs`) zůstává nezměřen; prahová čísla kontraktu (`4 Hz / 250 ms`, `45 s`, `1000`) jsou „návrh, nezměřeno“.
- **První živý E2E kouřový test Reality 1 (`WI-044`, opravy a zelený běh `WI-046`, `tools/zonio-lab/test-reality1-live.ps1`, `experiments/zonio-lab-ab/REALITY1-LIVE-E2E.md`, [[external-tools-zonio]]):** spuštěn reálný `viz/server.mjs` (`19` rodin, izolace přes `MQTT_BROKER_URL=127.0.0.1` + `MQTT_BROKER_PORT=1883`) ↔ `WhatIf.Workshop.Server` (`modules.reality1.v0.json`, `upstreamKind="viz-lab"`) ↔ `WhatIfWorkshop.exe` bez zásahu do `zonio_app`. Ve `WI-044` prošel Směr A (`weather`) a API roundtrip `provision=false`, zatímco `--workshop-reality1-assembly` (`grow_led`, `provision=true`) a `POST /v0/zonio/links` odhalily 3 odchylky od mocku. Ve `WI-046` opraveno: (1) `ZonioControlClient.PostGateSelfConfigWithRetryAsync` (`200 ms` retry do `10 s`, `návrh, nezměřeno`) + `WaitForConfigGateMqttReadyAsync` (čekání na `fw.console` `[MQTT] connected` po restartu `configgate`), (2) `ZonioUnitRegistry` nastavuje `canLinkHttp = true` pro `viz-lab` a `ZonioControlClient.ExecuteLinkAsync` implementuje `link_bridge` (`link.create` + `RegisterLink`), (3) `WorkshopAutomation.cs:226` přepnuto na `canLinkHttp ? "link_bridge" : "home_binding"`. Živý `test-reality1-live.ps1` po opravě prošel `overallOk: true` (vč. `directionB_unityToSim.ok == true` pro `grow_led` `provision=true` + `link_bridge` a `POST /v0/zonio/links` `202 -> confirmed`). Ve `WI-049` doplněno předávání `matchPlain`/`outputPlain` (validace `outputPlain.Length <= 96` -> `400 invalid-output-plain`) a `operation = "remove"` (`link.remove` -> `ZonioUnitRegistry.RemoveLink`, WS `zonio-units-delta` `removedLinkIds`, `404 link-not-found`, `501 link-http-unsupported`) v `WhatIf.Workshop.Server` i Unity klientu (`ZonioModels.cs`, `ZonioWorkshopClient.RemoveLink`, `ZonioBuildPanel` `Unlink Selected`), bez spouštění Unity Editor/Player (`compile-check.ps1` `0` chyb). Pozor při buildu klienta: `build-client.ps1` (`WorkshopBuilder.SetupAndBuild`) přepisuje `Workshop.unity` (nutno zkontrolovat/vrátit mimo scope).
- **Inventář desek/periferií a návrh parametrické 3D knihovny (`WI-050`, `architecture/workshop/ZONIO-3D-BOARDS-PERIPHERALS.md`):** inventář všech 6 aktivních SoC adresářů v `D:/workspace/zonio_app/fw/zrfw` (`ESP32`, `esp32c3`, `esp32c6`, `esp32s3`, `esp8266`, `exp32s2` — překlep v `zonio_app`), mapování na `viz/graph_*.json` a profilů desek z `espressif-board-capabilities.v1.json` + `zonio_app/wiki/` s rozlišením oficiální desky (`esp32-c6-devkitc-1-v1.2`, pro `hatchery` `provisional-board-match`) od profilů třetích stran (`lolin-s2-mini-project-profile` s GPIO26–32 obsazenými PSRAM/flash, `esp32-c3-super-mini-project-profile` bez odhadnutého headeru a s jediným I2C `Wire` sdíleným s `GPIO9` BOOT) a fallbacků (`Wemos D1 mini`, `S3 DevKit`, `ESP32-WROOM`). Navrhuje 4 třídy procedurálních 3D komponent (`BoardModelSpec`, `PeripheralModuleSpec`, `ProtoBoardSpec` s mřížkou `2,54 mm`, `DupontWireSpec` napojitelný na `ZonioUnitLinkDef`), `JsonUtility`-kompatibilní DTO s unikátním ID svorky `<unitId>:pin:<pinId>` sladěným s `ElectroTerminalDef` (`[[workshop-elektro]]`) a rozpad na 3 implementační tickety (`BoardCatalog` + DTO, Unity generátor desek/modulů/protoboardů, Dupont vodiče); všechny odhadnuté rozměry a `VisualScale` vůči `ZonioDesk3D` jsou „návrh, nezměřeno“.
- **Katalog desek/periferií a DTO (Krok 1, `WI-051`):** `data/workshop/zonio-boards.v0.json` pokrývá všech 6 SoC z `zrfw` (`esp32`, `esp32c3`, `esp32c6`, `esp32s3`, `esp8266`, `esp32s2`), `12` breakout modulů, `2` protoboardy (`breadboard-400`, `perfboard-50x70`) s roztečí `2,54 mm` a `18` mapování `familyBindings` (`dimensionsProvisional: true`, `notes` s označením `provisional` / `navrh, nezměřeno`). `ZonioBoardCatalog` (`src/WhatIf.Workshop.Server/ZonioBoardCatalog.cs`) validuje unikátnost ID/pinů a formát svorky `<unitId>:pin:<pinId>` (`FormatTerminalUid`), `WorkshopServerHost` vystavuje `GET /v0/zonio/board-catalog` (`200` v Realitě 1, `404 zonio-observer-disabled` v Realitě 2); `ProtocolModels.cs` a `ZonioModels.cs` zrcadlí `JsonUtility`-kompatibilní DTO bez `Dictionary`, ověřeno v `ZonioBoardCatalogTests.cs` + `compile-check.ps1`.
- **Procedurální 3D generátor desek, modulů a protoboardů v Unity (Krok 2, `WI-052`):** `ZonioWorkshopClient.FetchBoardCatalogRoutine()` stahuje `GET /v0/zonio/board-catalog` jen v Realitě 1 (v Realitě 2 se nevolá, při `404`/chybě bezpečný fallback). `ZonioBoardMeshBuilder` (`VisualScale = 8.0f`, rozměry `návrh, nezměřeno`) předalokovává sdílený cube/cylinder mesh a sdílené materiály (`ShadowCastingMode.Off`, bez koliderů, úklid v `Dispose()`), staví `BoardModelSpec` (DPS podle `pcbColorHex`, `usb-c`/`micro-usb` na `-Z`, `RF_Shield` na `+Z`, stavová LED podle `lifecycleState`, `BootButton`, pinové lišty `2,54 mm`), `PeripheralModuleSpec` a `ProtoBoardSpec` a počítá světové souřadnice svorek `<unitId>:pin:<pinId>` / `<unitId>:<subComponentId>:pin:<pinId>` přístupné přes `ZonioUnitAssembler.TryGetTerminalPosition`; `ZonioDesk3D` přidává na `Tabletop` montážní podložku `AssemblyPad` a dokovací zónu (`DeskSurfaceY = 0.82f`, `návrh, nezměřeno`). V `measure-reality1.ps1` (1080p `i3-1215U`/UHD): patro 0 `P95 = 3.006 ms`, patro 5 `P95 = 2.731 ms`, `PeakWorkingSet64 = 315.0 MB` (`writeCount = 0`); `measure-reality1-assembly.ps1` ověřil `board-catalog -> 200` a `createStatus`/`removeStatus = confirmed`, ale narazil na `linkStatus = rejected` kvůli chybějícímu `link.create` v `mock-zonio-upstream.mjs` po `WI-046` (řeší navazující `WI-053`).
- **Dupont vodiče a plné ověření sestavení (Krok 3, `WI-053`):** `ZonioDupontWireRenderer` (`IDisposable`, sdílený cube/cylinder mesh a předalokované signální materiály, `ShadowCastingMode.Off`, bez koliderů, rozměry a `DefaultSegments = 10` `návrh, nezměřeno`) vykresluje deterministické `DupontWireSpec` kvadratické Bézierovy oblouky s M/F koncovkami uvnitř jednotky (deska `<unitId>:pin:<pinId>` <-> moduly / napájecí lišty protoboardu `<unitId>:<subComponentId>:pin:<pinId>`) i mezi jednotkami na patře pro `ZonioUnitLinkDef` (`hatchery_c6` -> `pwm_tester_s2`, signál + `gnd`) při zachování `Link_<linkId>` a `ActiveLinkVisualCount`; `ZonioUnitAssembler` vystavuje `ActiveDupontWireCount` a `ZonioBuildPanel` jej zobrazuje v `_capText` (`| Wires: <N>`) při zachování skrytí v Realitě 2. `tools/whatif-workshop/mock-zonio-upstream.mjs` nově obsluhuje `link.create` a `link.remove`, takže kompletní 1080p `measure-reality1-assembly.ps1` prošel se všemi 5 kroky (`createStatus`/`linkStatus`/`removeStatus = confirmed`, `NEW_RUN` `run_002`, Realita 2 `enabled=false`, patro 0 `P95 = 3.049 ms`, patro 5 `P95 = 2.593 ms`, `PeakWorkingSet64 = 317.45 MB`) a `measure-reality1.ps1` (`writeCount = 0`, `3.007` / `2.555 ms`, `313.73 MB`).
- **Živé A/B ověření `*_candidate.exe` (`WI-036`, `experiments/zonio-lab-ab/`):** po doplnění `Preferences.cpp` do `build_grow_led_v4.ps1` v `zonio_app/simulace` (lokální commit `fdfb99a`, bez pushe) a přebuildění `fw_twin_grow_led_v4_candidate.exe` + `fw_twin_weather_candidate.exe` proběhl živý běh `ab_wi036_live` (`--duration-sec 30 --allow-partial-pass --seed wi036-ab-1`): obě větve (`baseline` i `candidate`) prošly Gate configem bez HTTP 500, `observations = 15` (`PARTIAL_PASS`), celkový verdikt `PASS` (`relMeanPpfdPct: null`, prahy `provisional: true`, plný 4,5h soak zůstává nezměřen).
- **Elektro vrstva Dílny (`WI-041`, `WI-042`, [[workshop-elektro]]):** research architektury hratelné i generovatelné kabeláže/tras/prostupů (`ElectroComponentDef`, `ElectroTerminalDef`, `ElectroCableDef`, `ElectroBackboneGenerator` + `ElectroMutationLog`) a rozbor nepřímého měření s `MTP1–3`, `FA01 400A`, `FU01`, `ZS`, `ELM+BS`, `OR`, `HDO K1 -> N 0%` z `L1` a výrobny ≤ `100 kW` (`research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg`); veškerá elektro implementace (`WI-043`) zůstává `blocked` do ruční validace uživatele (elektrikáře z povolání).
- **QA lab Dílny (`WI-055`, skill `wi-qa`, [[agent-skills]]):** `tools/whatif-workshop/run-lab.ps1` (`-Upstream zonio|viz|mock|none`, `-DryRun`, `-Oracle <scénář>`, `-OracleMutant`) nastartuje server (`modules.reality1.v0.json`, request log `RequestLog.cs` do run adresáře), upstream a klienta (UI log `WorkshopUiLog.cs` vedle `-logFile`, nikdy `persistentDataPath`) a uklidí jen své procesy; oracle (`WorkshopAutomation.cs`, jen s `--oracle-scenario`) kliká na skutečná tlačítka s odemčeným kurzorem a raycastem (od `WI-056` hlavně kroky konzole `key`/`type`, scénáře `console-*.json`, [[workshop-console]]), `lab-oracle.ps1` křížově kontroluje logy a píše `oracle-result.json` PASS/FAIL/INVALID RUN (exit 0/1/3). Past: `build-client.ps1` před review, build musí být novější než skripty (review WI-055). Run adresáře `artifacts/workshop-lab/runs/<runId>/`.
- **Per-unit telemetrie a směr Dílny (`WI-057`, `research/claude/wi057-zonio-unit-telemetry.md`, uživatel 2026-12-01):** hodnoty jednotek končí ve `fw-lab` (`/ai/v1/events` `mqtt.publish` `data.plain`); server je bude číst přes HTTP, bez MQTT klienta (§3.1). Rozpad: `WI-064` server (telemetrie + `POST /v0/zonio/units/{id}/control`), `WI-065` klient (`//values`, štítek), `WI-066` dashboard jako **herní obrazovka** (prohlížeč se neotevírá), zařízení v místnosti a interaktivní stůl (WI-057 C/D) čekají na otázky §7. Pravé panely `ZonioBuildPanel`/`ZonioHudPanel` jsou zrušené, akce jdou příkazovou konzolí vlevo dole (`WI-056`, [[workshop-console]]); `WI-067` diagnostikuje „Zonio odmítá připojení“ (IP v `.env`, readiness, token). Verdikty: `decisions/USER_DECISIONS.md` § „směr Dílny“. Elektro: [[workshop-elektro]].
- **Zonio preflight (`WI-067`, review `agent_pool/shared/reviews/WI-067.md`):** `run-lab.ps1 -Upstream zonio` (i `-DryRun`) volá `tools/whatif-workshop/zonio-preflight.ps1`: fáze `env` porovná host z `MQTT_BROKER_URL` v `zonio_app/vanilla_v1.11/.env` (čte jen ten klíč, `.env` nikdy nepřepisuje) s lokálními IPv4 → `env_ip_mismatch` = INVALID RUN s příkazy `sync-bench-ip.js --dry-run` / `--ip <ip>` (přepis dělá uživatel); fáze `post` rozliší `tcp_refused` / `tcp_timeout` / `tcp_unreachable` / `tls_error` / `http_auth` (401/403) / `ready` na `/api/app-mode` (per adresa IPv4 i `::1`), viz `:4175` a `mqttBroker` (TCP na broker z `.env`, `mqtt_unreachable`; app jinak stav brokeru hlásí jen socket.io `mqtt:status`). Výsledek v `preflight.json` run adresáře, exit 0/3. **Past (změřeno 2026-12-01):** Windows vrací `ConnectionRefused` na zavřený loopback port až po ~2,05 s → odmítnutí se na loopbacku určuje z tabulky listenerů (`source: listener-table`), connect timeout `-ConnectTimeoutMs` 5000 (návrh, nezměřeno) je oddělen od HTTP `-TimeoutMs`. Odmítne-li jedna adresa a druhá vyprší, stav je `tcp_refused` (souhrn per adresa v hlášce). Od WI-067 také: `-Upstream mock` sonduje `/ai/v1/health`, `-MockReadOnly` (mock s `MOCK_READONLY=1`, zapsáno v `run-info.json`), `lab-oracle.ps1` dává INVALID RUN pro `upstream=none` jen v `reality1`, `-OracleMutant` přijme `spawn-broken`/`cover-popup`. Testy: `test-zonio-preflight.ps1` (zatím mimo `scripts/test.ps1`).

## Mezery
- Hodnoty near/far/shadow v Unity `Planet/**` (race_game) nejsou zdokumentované.
- Samostatná wiki stránka o sídlech a městech planety chybí.
