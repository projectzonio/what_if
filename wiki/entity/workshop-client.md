---
type: entity
sources:
  - agent_pool/shared/briefs/WI-015.md
  - agent_pool/shared/reviews/WI-015.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopBootstrap.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopClient.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopHud.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ElevatorPanel.cs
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
  - agent_pool/shared/reviews/WI-032.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioUnitAssembler.cs
  - tools/whatif-workshop/measure-reality1-assembly.ps1
  - agent_pool/shared/reviews/WI-040.md
  - agent_pool/shared/reviews/WI-050.md
  - agent_pool/shared/reviews/WI-052.md
  - agent_pool/shared/reviews/WI-053.md
  - architecture/workshop/ZONIO-3D-BOARDS-PERIPHERALS.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioBoardMeshBuilder.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDupontWireRenderer.cs
  - agent_pool/shared/reviews/WI-070.md
updated: 2026-12-02
status: provisional
aliases:
  - Dílna Unity klient
  - WorkshopClient
  - ZonioUnitAssembler
  - ZonioBoardMeshBuilder
  - Dupont vodiče
  - WorkshopHud gen0
---

# Dílna: Unity klient, Zonio panel a 3D desky

Součást [[workshop]] (rozcestník); rozdělení `WI-068`.

Motokárová trať na patře 5 (`KartTrackBuilder`, `WI-078`): [[workshop-kart-track]].

## Unity klient (WI-015, v race_game, schválen 2026-11-24)
- Kód je v repu race_game (merge `9146628d`): `engine-unity/NightRacer/Assets/Scripts/Workshop/` (namespace `WhatIf.Workshop.Client`, asmdef bez `Assembly-CSharp`, jediná reference `WhatIf.Workshop.dll`), scéna `Assets/Scenes/Workshop.unity`, builder `Assets/Editor/WorkshopBuilder.cs`. Tento repo nese jen evidenci (`agent_pool/shared/reviews/WI-015.md`).
- Třídy: `WorkshopClient` (HTTP přes `UnityWebRequest` + `JsonUtility` do DTO z DLL, WebSocket `/v0/events` s reconnectem), `FloorBuilder` (jedna mesh a materiál na typ prvku, kreslí jen aktuální patro), `WorkshopWalker` (WASD + myš), `ElevatorPanel` (dosah `TeleportElevator.DefaultDoorReachMeters` = 2 m, `POST /v0/elevator/request`), `WorkshopHud` (patro, pás, výška, hodiny; bez serveru celoobrazovková chyba, žádný offline režim).
- DLL: race_game `tools/whatif-workshop/sync-workshop-dll.ps1` ji builduje z tagu `WHATIF_REF` (`workshop-v0`); volá ho `tools/game-unity/sync-sdk.ps1`. Spuštění pro člověka: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1` (z race_game; sám nastartuje server z `D:/workspace/what_if`).
- Změřeno (i3-1215U/UHD, 1080p): P95 4,5 ms patro 0, 4,3 ms patro 5. Jízda uživatele OK: „výtah funguje, patra čitelná“.
- Pasti: race_game `Directory.Build.props` vyřadí zdroje pod `artifacts/` z globu (zdroj DLL se rozbaluje do `D:/workspace/dev-cache/`); v manifestu chybí modul `screencapture` (snímky přes `ReadPixels`).

## Unity Zonio panel, 3D desky a Dupont vodiče
- **Unity klient Reality 1 (`WI-032`, `engine-unity/WhatIf/Assets/Scripts/Workshop/`):** čistě read-only vůči Zonio simulaci (D-019, D-043; při `404 zonio-observer-disabled` zůstává skrytý a Realita 2 běží beze změny). `ZonioModels.cs` (camelCase DTO pro `JsonUtility`), `WorkshopClient.cs` (single-slot `WS /v0/events` `zonio-state`), `ZonioWorkshopClient.cs` (polling `/v0/zonio/{state,series,runs}`, pevný kruhový buffer `ZonioRingBuffer[600]`, obnova `NEW_RUN`/`CURSOR_EVICTED`), `ZonioHudPanel.cs` (uGUI `1920x1080` přes `"UnityEngine.UI"` v `WhatIf.Workshop.Client.asmdef`, `LegacyRuntime.ttf`, předalokovaná `Texture2D` + `Color32[]` bez neomezeně rostoucích per-frame alokací, `Tab` zámek kurzoru v `WorkshopWalker.cs`, HTTPS-only `dashboardUrl` + `--zonio-dashboard-url` s odmítnutím `http://`), `ZonioDesk3D.cs` (3D pracovní stůl na patře 0 u výtahu `e1`) a `ZonioLabBeacon.cs` (5stavový automat `idle`/`ticket_claimed`/`process_alive`/`measuring`/`waiting_user` + `offline`). Ověřeno přes `tools/whatif-workshop/measure-reality1.ps1` + `mock-zonio-upstream.mjs`: kill/restart obnova (`run_002`, `gapCount=1`, `writeCount=0`), 1080p na i3-1215U/UHD (`vsync=0`) po reworku: patro 0 P95 `5.650 ms` (latence P50 `3.319 ms`, P95 `81.097 ms`), patro 5 P95 `4.697 ms` (latence P50 `4.913 ms`, P95 `144.245 ms`), `PeakWorkingSet64` `311.08 MB`. Past: `engine-unity/WhatIf/Library/` a `UserSettings/` nejsou v `.gitignore`, před `verify-hygiene.ps1` se `ScriptAssemblies` ukládají do `artifacts/`.
### Unity Dílna obousměrného sestavování jednotek (`WI-040` — `ZonioUnitAssembler`, `ZonioBuildPanel`, `ZonioWorkshopClient`, `measure-reality1-assembly.ps1`)
- **Krok 3 v `engine-unity/WhatIf` (`WI-040`):** `ZonioModels.cs` zrcadlí camelCase DTO z `ProtocolModels.cs` pro `JsonUtility`, `WorkshopClient.cs` přidává ohraničenou WS frontu (`MaxWsQueueSize = 256` pro `zonio-units-delta`/`zonio-request-status`) a `OnWebSocketReconnected`, `ZonioWorkshopClient.cs` synchronizuje `GET /v0/zonio/units`, `CreateUnit`/`RemoveUnit`/`CreateLink`/`QueryRequestStatus` s `idempotencyKey` a resetem požadavků po `NEW_RUN`, `ZonioUnitAssembler.cs` vykresluje jednotky a vazby na aktuálním patře (`Boot.CurrentIndex`) s předalokovanými materiály a `LegacyRuntime.ttf` (rebuild jen při změně `UnitsVersion`/patra), `ZonioBuildPanel.cs` zobrazuje uGUI stavbu/propojení/odebrání (`READ-ONLY` při `!canAssemble`) a `WorkshopWalker.cs` neuzamyká kurzor nad uGUI; v Realitě 2 (`404 zonio-observer-disabled`) zůstávají skryté. Ověřeno přes `measure-reality1-assembly.ps1` + `mock-zonio-upstream.mjs` (`sim -> Unity`, `Unity -> sim`, `NEW_RUN` `run_002` re-sync, Realita 2 `enabled=False`, 4× `compile-check.ps1`, read-only `measure-reality1.ps1` `writeCount=0`) a 1080p na i3-1215U/UHD (`vsync=0`): patro 0 `P95 = 3.296 ms` (vs `WI-032` `5.650 ms`), patro 5 `P95 = 2.755 ms` (vs `4.697 ms`), `PeakWorkingSet64 = 292.6 MB`. Živý E2E běh Unity -> `WhatIf.Workshop.Server` -> `zonio_app/simulace` (`viz/server.mjs`) zůstává nezměřen; prahová čísla kontraktu (`4 Hz / 250 ms`, `45 s`, `1000`) jsou „návrh, nezměřeno“.
- **Inventář desek/periferií a návrh parametrické 3D knihovny (`WI-050`, `architecture/workshop/ZONIO-3D-BOARDS-PERIPHERALS.md`):** inventář všech 6 aktivních SoC adresářů v `D:/workspace/zonio_app/fw/zrfw` (`ESP32`, `esp32c3`, `esp32c6`, `esp32s3`, `esp8266`, `exp32s2` — překlep v `zonio_app`), mapování na `viz/graph_*.json` a profilů desek z `espressif-board-capabilities.v1.json` + `zonio_app/wiki/` s rozlišením oficiální desky (`esp32-c6-devkitc-1-v1.2`, pro `hatchery` `provisional-board-match`) od profilů třetích stran (`lolin-s2-mini-project-profile` s GPIO26–32 obsazenými PSRAM/flash, `esp32-c3-super-mini-project-profile` bez odhadnutého headeru a s jediným I2C `Wire` sdíleným s `GPIO9` BOOT) a fallbacků (`Wemos D1 mini`, `S3 DevKit`, `ESP32-WROOM`). Navrhuje 4 třídy procedurálních 3D komponent (`BoardModelSpec`, `PeripheralModuleSpec`, `ProtoBoardSpec` s mřížkou `2,54 mm`, `DupontWireSpec` napojitelný na `ZonioUnitLinkDef`), `JsonUtility`-kompatibilní DTO s unikátním ID svorky `<unitId>:pin:<pinId>` sladěným s `ElectroTerminalDef` (`[[workshop-elektro]]`) a rozpad na 3 implementační tickety (`BoardCatalog` + DTO, Unity generátor desek/modulů/protoboardů, Dupont vodiče); všechny odhadnuté rozměry a `VisualScale` vůči `ZonioDesk3D` jsou „návrh, nezměřeno“.
- **Procedurální 3D generátor desek, modulů a protoboardů v Unity (Krok 2, `WI-052`):** `ZonioWorkshopClient.FetchBoardCatalogRoutine()` stahuje `GET /v0/zonio/board-catalog` jen v Realitě 1 (v Realitě 2 se nevolá, při `404`/chybě bezpečný fallback). `ZonioBoardMeshBuilder` (`VisualScale = 8.0f`, rozměry `návrh, nezměřeno`) předalokovává sdílený cube/cylinder mesh a sdílené materiály (`ShadowCastingMode.Off`, bez koliderů, úklid v `Dispose()`), staví `BoardModelSpec` (DPS podle `pcbColorHex`, `usb-c`/`micro-usb` na `-Z`, `RF_Shield` na `+Z`, stavová LED podle `lifecycleState`, `BootButton`, pinové lišty `2,54 mm`), `PeripheralModuleSpec` a `ProtoBoardSpec` a počítá světové souřadnice svorek `<unitId>:pin:<pinId>` / `<unitId>:<subComponentId>:pin:<pinId>` přístupné přes `ZonioUnitAssembler.TryGetTerminalPosition`; `ZonioDesk3D` přidává na `Tabletop` montážní podložku `AssemblyPad` a dokovací zónu (`DeskSurfaceY = 0.82f`, `návrh, nezměřeno`). V `measure-reality1.ps1` (1080p `i3-1215U`/UHD): patro 0 `P95 = 3.006 ms`, patro 5 `P95 = 2.731 ms`, `PeakWorkingSet64 = 315.0 MB` (`writeCount = 0`); `measure-reality1-assembly.ps1` ověřil `board-catalog -> 200` a `createStatus`/`removeStatus = confirmed`, ale narazil na `linkStatus = rejected` kvůli chybějícímu `link.create` v `mock-zonio-upstream.mjs` po `WI-046` (řeší navazující `WI-053`).
- **Dupont vodiče a plné ověření sestavení (Krok 3, `WI-053`):** `ZonioDupontWireRenderer` (`IDisposable`, sdílený cube/cylinder mesh a předalokované signální materiály, `ShadowCastingMode.Off`, bez koliderů, rozměry a `DefaultSegments = 10` `návrh, nezměřeno`) vykresluje deterministické `DupontWireSpec` kvadratické Bézierovy oblouky s M/F koncovkami uvnitř jednotky (deska `<unitId>:pin:<pinId>` <-> moduly / napájecí lišty protoboardu `<unitId>:<subComponentId>:pin:<pinId>`) i mezi jednotkami na patře pro `ZonioUnitLinkDef` (`hatchery_c6` -> `pwm_tester_s2`, signál + `gnd`) při zachování `Link_<linkId>` a `ActiveLinkVisualCount`; `ZonioUnitAssembler` vystavuje `ActiveDupontWireCount` a `ZonioBuildPanel` jej zobrazuje v `_capText` (`| Wires: <N>`) při zachování skrytí v Realitě 2. `tools/whatif-workshop/mock-zonio-upstream.mjs` nově obsluhuje `link.create` a `link.remove`, takže kompletní 1080p `measure-reality1-assembly.ps1` prošel se všemi 5 kroky (`createStatus`/`linkStatus`/`removeStatus = confirmed`, `NEW_RUN` `run_002`, Realita 2 `enabled=false`, patro 0 `P95 = 3.049 ms`, patro 5 `P95 = 2.593 ms`, `PeakWorkingSet64 = 317.45 MB`) a `measure-reality1.ps1` (`writeCount = 0`, `3.007` / `2.555 ms`, `313.73 MB`).

## HUD bez alokací za snímek a nápověda pod konzolí (WI-070, 2026-12-02)
- **Zdroj gen0 byl `WorkshopHud.OnGUI`, ne konzole:** bisect (dočasný přepínač) HUD OFF 23/23 gen0 kolekcí (patro 0/5) proti 72/88; `ElevatorPanel.OnGUI` beze změny (hráč na spawnu je mimo dosah dveří). Vyvrací podezření z [[workshop-console]] (WI-056 +30 % gen0).
- `WorkshopHud`: `useGUILayout = false` (jen pevné `Rect`), text v poli `GUIContent` přestavěný jen při změně patra/pásu/výšky/WS/`LastClockUtc`/`Boot.Status` (`UpdateHudTextIfNeeded`); `ElevatorPanel` obdobně (`UpdateLabelsIfNeeded`). Spodní nápověda „WASD …“ se nekreslí při `Boot.Console.IsOpen`.
- Změřeno reviewerem (A/B/A, jedno okno, 1080p i3-1215U/UHD): gen0 main 94/113 a 96/111 → větev 20/23 (−79 %); P95 3.190/2.856 ms proti 3.391–3.240/2.847–2.973 ms (bez regrese). Oracle `console-basic.json` PASS 37/37. Review `agent_pool/shared/reviews/WI-070.md`.
- Pasti: build musí odpovídat zdroji (worker WI-070 měřil build starší než poslední úpravu; od WI-073 to hlídá otisk `whatif-build-stamp.json` — `run-lab`/`measure-reality1*` na starém buildu = INVALID RUN, [[workshop-qa-lab]] § Otisk); `gc_gen0/1/2_collections` jsou v `frametime.json` vždy stejné — Unity Boehm GC není generační, číslo = kolekce celkem (`WorkshopAutomation.cs:352-376`). Viz [[workshop-qa-lab]].
