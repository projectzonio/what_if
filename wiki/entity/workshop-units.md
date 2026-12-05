---
type: entity
sources:
  - architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md
  - decisions/ADR/ADR-017-workshop-bidirectional-units.md
  - agent_pool/shared/reviews/WI-037.md
  - src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs
  - src/WhatIf.Workshop.Server/ZonioControlClient.cs
  - src/WhatIf.Workshop.Server/ZonioRequestStore.cs
  - tests/WhatIf.Workshop.Server.Tests/ZonioUnitBridgeTests.cs
  - agent_pool/shared/reviews/WI-038.md
  - agent_pool/shared/reviews/WI-049.md
  - agent_pool/shared/reviews/WI-051.md
  - data/workshop/zonio-boards.v0.json
  - src/WhatIf.Workshop.Server/ZonioBoardCatalog.cs
  - tests/WhatIf.Workshop.Server.Tests/ZonioBoardCatalogTests.cs
  - src/WhatIf.Workshop.Server/ZonioTelemetry.cs
  - tests/WhatIf.Workshop.Server.Tests/ZonioTelemetryTests.cs
  - tests/WhatIf.Workshop.Server.Tests/MockUpstreamPort.cs
  - agent_pool/shared/reviews/WI-099.md
  - tools/whatif-workshop/telemetry-check.ps1
  - agent_pool/shared/reviews/WI-064.md
  - agent_pool/shared/requests/README.md
  - agent_pool/shared/requests/ZONIO-REQ-001-fw-lab-tap-deviceid.md
  - architecture/workshop/PROTOCOL-v0.md
  - agent_pool/shared/reviews/WI-072.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioUnitAssembler.cs
  - architecture/workshop/ZONIO-MQTT-DIAGNOSTIC.md
  - tools/whatif-workshop/zonio-mqtt-probe.mjs
  - tools/whatif-workshop/oracle/zonio-mqtt-diag.json
  - agent_pool/shared/reviews/WI-083.md
  - src/WhatIf.Workshop.Server/WorkshopSpawnService.cs
  - tests/WhatIf.Workshop.Server.Tests/WorkshopSpawnTests.cs
  - tools/whatif-workshop/oracle/zonio-spawn-identity.json
  - agent_pool/shared/reviews/WI-084.md
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Placement/WorkshopCatalogModal.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Placement/WorkshopPlacementController.cs
  - tools/whatif-workshop/oracle/spawn-catalog-placement.json
  - agent_pool/shared/reviews/WI-086.md
  - src/WhatIf.Workshop.Server/WorkshopMountService.cs
  - tests/WhatIf.Workshop.Server.Tests/WorkshopMountTests.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Fixtures/WorkshopFixtureManager.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/Fixtures/WorkshopFixtureModels.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/FloorBuilder.cs
  - tools/whatif-workshop/oracle/zone-fixture-mounts.json
  - agent_pool/shared/reviews/WI-087.md
updated: 2026-12-06
status: provisional
aliases:
  - zonio-unit-bridge
  - ZonioUnitRegistry
  - katalog desek
  - board-catalog
  - obousměrné jednotky
  - telemetrie jednotky
  - zonio-unit-telemetry
  - telemetry-check
  - ZONIO-REQ
  - okna a žaluzie
  - fixtures
  - montážní kotvy
---

# Dílna: obousměrné jednotky Zonio (most, katalog desek)

Součást [[workshop]] (rozcestník); rozdělení `WI-068`.

## Obousměrné jednotky Zonio (`WI-037`, `WI-038`, `WI-051`)
- **Obousměrné sestavování jednotek v Dílně Reality 1 (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md`, `WI-037`, `D-044` bod 2, [[planetary-engine-research]]):** autorita stavu jednotek zůstává výhradně v Zonio sim a čtecí větev (`WI-030`/`032`/`033`) i Realita 2 (`404 zonio-observer-disabled`) zůstávají zachovány; `WhatIf.Workshop.Server` vystaví loopback gateway (`GET /v0/zonio/units`, `POST /v0/zonio/units`, `POST /v0/zonio/units/{unitId}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{requestId}`, `WS /v0/events` `zonio-units-delta` + `zonio-request-status`) s povinným `idempotencyKey` (SHA-256 kontrola těla -> `409`), atomickou perzistencí `zonio-units.v0.json` / `zonio-assembly-requests.v0.json` a striktním zachováním sim-only pojistek z `D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:19-25` (zákaz `gate.configcmd.real`, MAC mimo `AA:BB:CC:DD:EE:`, `base_topic` mimo `zonio/sim/...`, `controllers.db`, zápisu proti `:4174`/`:3000`). Mezery v `zonio_app` HTTP `/ai/v1/control` (`link.create`/`link.remove`/`fw.close`, `/ai/v1/families`) jsou zdokumentovány pro samostatný krok; všechna prahová čísla (`1000 ms`, `4 Hz / 250 ms`, `45 s`, `1000` záznamů) jsou „návrh, nezměřeno“ a technický kontrakt `ADR-017` byl `Proposed` do ověření implementace — od 2026-11-29 je `Accepted` (`D-045`), prahy zůstávají návrh, nezměřeno.

- **Obousměrná vrstva v `WhatIf.Workshop.Server` (Krok 2, `WI-038`):** role `zonio-unit-bridge` (`"http-bridge-v1"`, aktivní pouze v `data/workshop/modules.reality1.v0.json`; Realita 2 vrací `404 zonio-observer-disabled`, absence bridge `404 zonio-unit-bridge-disabled`). `ZonioUnitRegistry` se napojuje na `ZonioReadObserver.PollObservedAsync`, probuje `/api/families` (jen při výchozím prefixu `/ai/v1`) nebo `<prefix>/families` a při `404`/`405` nastavuje `capabilities.canAssemble = false` (`501 write-upstream-readonly` při zachované čtecí větvi), rekonstruuje `units[]`/`links[]` s deterministickým umístěním sim-first jednotek na patře `0` a posílá `WS zonio-units-delta` (throttle `250 ms` / `4 Hz` — „návrh, nezměřeno“; při `NEW_RUN`/`CURSOR_EVICTED` okamžité `resetRequired = true`). `ZonioControlClient` + `ZonioRequestStore` obsluhují `GET /v0/zonio/units`, `POST /v0/zonio/units`, `POST /v0/zonio/units/{unitId}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{requestId}` + `WS zonio-request-status` s `idempotencyKey` (`^[A-Za-z0-9_.:-]{1,128}$` + SHA-256 kanonického těla -> `200` replay / `409` mismatch), `expectedRunId` (`409 run-mismatch`), kontrolou slotu (`409 slot-occupied`), atomickou perzistencí `zonio-units.v0.json` + `zonio-assembly-requests.v0.json` (retence `1000`, timeout `45 s` — „návrh, nezměřeno“), kill/restart obnovou proti prvnímu `snapshot` bez tichého opakování `fw.mount` a `403` pojistkami (`gate.configcmd.real`, `x-fwtwin-hw-token`, MAC mimo `AA:BB:CC:DD:EE:`, `base_topic` mimo `zonio/sim/...` nebo `> 63` B UTF-8). `src/WhatIf.Workshop/**` zůstává beze změny, `0` NuGet balíčků; opravena poznámka v `PROTOCOL-v0.md:5` a vše ověřeno v `ZonioUnitBridgeTests.cs`.
- **Katalog desek/periferií a DTO (Krok 1, `WI-051`):** `data/workshop/zonio-boards.v0.json` pokrývá všech 6 SoC z `zrfw` (`esp32`, `esp32c3`, `esp32c6`, `esp32s3`, `esp8266`, `esp32s2`), `12` breakout modulů, `2` protoboardy (`breadboard-400`, `perfboard-50x70`) s roztečí `2,54 mm` a `18` mapování `familyBindings` (`dimensionsProvisional: true`, `notes` s označením `provisional` / `navrh, nezměřeno`). `ZonioBoardCatalog` (`src/WhatIf.Workshop.Server/ZonioBoardCatalog.cs`) validuje unikátnost ID/pinů a formát svorky `<unitId>:pin:<pinId>` (`FormatTerminalUid`), `WorkshopServerHost` vystavuje `GET /v0/zonio/board-catalog` (`200` v Realitě 1, `404 zonio-observer-disabled` v Realitě 2); `ProtocolModels.cs` a `ZonioModels.cs` zrcadlí `JsonUtility`-kompatibilní DTO bez `Dictionary`, ověřeno v `ZonioBoardCatalogTests.cs` + `compile-check.ps1`.

## Per-unit telemetrie a ovládání jednotky (`WI-064`)
- **Zdroj:** fw-lab `/ai/v1/events` `mqtt.publish` `data.plain` (bez MQTT klienta, bez NuGet — `research/claude/wi057-zonio-unit-telemetry.md` §3.1). Parser `ZonioTelemetry.cs` pro `weather`, `weather_c3`, `light`, `blind`, `contact_c3`, `ambient_light`; deskriptor jednotky nese `values[]`, `actuators[]`, `telemetryQuality` (`ok|stale|fault|unreadable`) a `lastTelemetryUtc`. Nečitelný payload je `unreadable`, nikdy `0`; `stale` po 15 s bez vzorku (návrh; přechod změřen 11,7 s a 13,3 s). Kontrakt: `architecture/workshop/PROTOCOL-v0.md` § 4 bod 6 a § 5.
- **Ovládání:** `POST /v0/zonio/units/{unitId}/control` `{idempotencyKey, command}` → `/ai/v1/control` `fw.control` (např. `bme temp 25.5`, `button press`); request log ho zapisuje. Klient (konzole `//control`, `//values`) je [[workshop-console]] (`WI-065`).
- **WS `zonio-unit-telemetry`:** jen při změně otisku hodnot/kvality, max 1× / 250 ms / jednotku; změřeno (review WI-064, 30 s) max 1 zpráva/s, min. mezera 1991 ms — limit dává kadence upstreamu, kódový throttle se živě neuplatní (bez unit testu, follow-up). Vzorek neposílá `zonio-units-delta`.
- **Výsledkový test bez Unity:** `tools/whatif-workshop/telemetry-check.ps1` (spustí nebo připojí viz :4175 a server :5280, postaví `weather` + `light`, PASS / FAIL / INVALID RUN do `telemetry-result.json`); patří k [[workshop-qa-lab]].
- **Crypto v2:** do 2026-12-02 byly `light`, `blind`, `contact_c3`, `ambient_light` (a weather od v28) `unreadable`, protože fw-lab tap dešifroval s deviceId 0. Oprava v `zonio_app` (simulace `8aadd31`, link-bridge a world binding `de94804`) přišla přes požadavek ZONIO-REQ-001; `wi057-zonio-unit-telemetry.md:67` („všech 6 rodin čitelných“) platí až od ní.

## Požadavky do zonio_app (ZONIO-REQ)
what_if do `zonio_app` nezapisuje. Když ticket stojí na změně v Zoniu, orchestrátor napíše požadavek do `agent_pool/shared/requests/` a zonio relace ho vyřídí ve svém repu; postup (formát, předání, uzavření výsledkovým testem what_if) vlastní `agent_pool/shared/requests/README.md`. První případ ZONIO-REQ-001 (2026-12-01 → 2026-12-02) odblokoval `WI-064` → `WI-065` → `WI-066`/`WI-072`. Zonio stranu (crypto v2, twiny, light v4) popisuje zonio wiki `wiki/concept/crypto-protocol-v2-chip-id-nonce.md`; nástroje Zonia používané z what_if: [[external-tools-zonio]].

## Placement a slot (`WI-072`)
`placement.x/z` v deskriptoru je roh slotu, ne střed: tak ho posílá klient (`ZonioWorkshopClient.CreateUnit`) i serverové umístění (`ZonioUnitRegistry.AssignDeterministicFloor0PlacementLocked`); pro `f0-s0` vychází `(0,0,0)` ve fasádě. Klient při kreslení přepočítá na střed slotu podle `placement.slotId` (`ZonioUnitAssembler.ResolveUnitPosition`), viz [[workshop-console]] § WI-072. Sjednocení dat (střed slotu na serveru i v `CreateUnit`) je follow-up (`agent_pool/shared/follow-ups.md` § „Z review WI-072“).

## Živá diagnostika MQTT (`WI-083`)
Dokument `architecture/workshop/ZONIO-MQTT-DIAGNOSTIC.md` vychází z reprodukce od herního `//spawn` přes viz twin až po externí příkaz. Oracle je `zonio-mqtt-diag.json` (2× `light` + `blind`) a nezávislý klient je `tools/whatif-workshop/zonio-mqtt-probe.mjs`. Klient při každém běhu založí vlastní `runId` a stav v `artifacts/tmp/zonio-mqtt-probe/<runId>/`; když chybí instance nebo `deviceId`, skončí `INVALID RUN`. Zjištění:
- FW přijme jen crypto v2. Plaintext i v1 (`deviceId = 0`) zahodí, přestože broker vrátí `PUBACK`. Broker ACK proto není potvrzením efektu.
- `light` používá jako `deviceId` přímo `chipId`. ESP32 rodiny `blind_controller`, `hrv_controller` a `csi_node` ho berou z `getEfuseMac() >> 16`, a protože shim `Arduino.cpp:612` posouvá hodnotu o 24 bitů, vychází `chipId << 8`. Externí klient s `chipId` u `blind` selže, s `chipId << 8` projde (`SET n`, `STOP`).
- Zonio web (`01b-crypto-layer.js`) bez řádku v `controllers.db` padá na v1, takže výstup sandboxového twinu je nečitelný.

Hranici pro WI-084 a WI-085 určují §5–§7 dokumentu, opravy na straně Zonia ZONIO-REQ-003/004/005. Lab a oracle popisuje [[workshop-qa-lab]].

## Identita výskytu, revize a připravenost (`WI-084`)
`WorkshopSpawnService.cs` přiřazuje každé jednotce `spawnId` (`spn_…`), `definitionId`, `sessionId`, `generation` (run upstreamu) a monotónní `revision`. Mutace `create`/`grab`/`place`/`move`/`release` zvyšují revizi a starou revizi odmítnou; souběžný a opakovaný create s týmž `idempotencyKey` vrátí jednu položku. Migrace starých slotů přiřazuje `spawnId` deterministicky. Stav připravenosti: `mount_accepted` → `mqtt_ready` (s `readinessReason`) → `online`; chybějící, nečitelná nebo stará retained publikace jednotku do `online` nepustí, upstream offline ji shodí na `offline` a reconnect vrátí; akce pro starou generaci vrací 409.
Past z Rework 1: `ZonioRequestStore.CloneResponse` musí kopírovat všechna pole požadavku, jinak klient (`ConsoleActions.cs`) závodí s `zonio-units-delta` a `//spawn` odpoví bez `spawn=`/`rev=`. `CloneUnit` je jediná klonovací funkce jednotky. Testy `WorkshopSpawnTests.cs`, oracle `zonio-spawn-identity.json` (reviewer 3× PASS, mutant `create-no-listener` FAIL). `chipId` zůstává prázdné, dokud ho `viz` nevystaví (ZONIO-REQ-004). Navazuje [[workshop-qa-lab]].

## Katalog Alt+G, držení a let do slotu (`WI-086`)
`Alt+G` otevře `WorkshopCatalogModal.cs` (vyhledávání podle typu předmětu a rodiny). `//spawn_id <definitionId>` založí jednotku v držení (`held=true`, `spawnId` hned). `WorkshopPlacementController.cs` zamíří raycastem, vystřelí a animuje let do slotu, kde server umístění potvrdí (`POST /v0/zonio/units/{id}/placement`, `place`/`grab`/`move`/`release-hold`). Obsazený slot vrátí 409 `slot-occupied`, stará revize 409 `revision-mismatch`. `FlightDurationS = 0.35`, `RaycastMaxDist = 80` jsou návrh, nezměřeno.
Past z Rework 1: `ZonioControlClient.ApplyPlacementIdentity` musí zapsat `spawnId`/`definitionId`/`generation`/`revision` i do uloženého `r.response`, jinak idempotentní replay a `GET /requests/{id}` vrátí `revision=0`. Mezi `fw.mount` a `ConfirmCreatedUnit` drží `ZonioUnitRegistry` rezervaci `simInstanceId`, aby ji `PollObservedAsync` neadoptoval jako druhou jednotku. Oracle `spawn-catalog-placement.json` (reviewer 3× PASS, mutant `catalog-altg-broken` FAIL, `-Upstream none` INVALID RUN). Navazuje [[workshop-qa-lab]].

## Okna, svítidla, žaluzie a montážní kotvy (`WI-087`)
`WorkshopMountService.cs` odvozuje sémantické ID fasádního otvoru `gen:<buildingId>:opening:f<patro>:<zeď>:x<cx>:z<cz>` (formát podle `wi098` §2.3, slot `f{f}-s{n}` zůstává pro desky). Procedurální předměty: `window.facade.v0` (do otvoru, kotva `window_blind`), `luminaire.ceiling.v0` (kotva `luminaire_relay`, svorky `L_IN`, `L_SW`, `N`, `PE`), `touch_anchor.wall.v0` (kotva `wall_touch`). API `GET /v0/workshop/mounts`, `POST /v0/workshop/fixtures`, `.../{spawnId}/placement`, `.../{spawnId}/remove`, perzistence `zonio-fixtures.v0.json`. Chyby: 409 `opening-occupied`/`anchor-occupied`/`fixture-collision`/`has-dependents`, 422 `incompatible-target`. Odebrání okna se závislou žaluzií se odmítá, dokud ji hráč neodmontuje. Jednotky nesou `openingId`/`mountId`/`parentSpawnId`/`parentUnitId` (kopírují je `CloneUnit`/`CloneResponse`/`ClonePlacement`).
Unity: `Fixtures/WorkshopFixtureManager.cs` kreslí okna, svítidla a žaluzii; poloha závěsu se interpoluje z potvrzené `position`/`target`/`motion`/`travel_ms` a při `IDLE` přebírá potvrzenou polohu FW, bez potvrzení se zastaví. `FloorBuilder.cs` přidává trigger collidery otvorů, aby raycast nezaměnil sousední okno za obvod. Oracle `zone-fixture-mounts.json` (reviewer 3× PASS, mutanty `blind-ignore-stop` a `fixture-wrong-window` FAIL, `-Upstream none` INVALID RUN). Nález: oracle po `STOP` neporovnává vizuál s potvrzenou polohou (`follow-ups.md`). Navazuje [[workshop-qa-lab]].

## Mock upstreamy v testech: retry portu (`WI-099`)
`tests/WhatIf.Workshop.Server.Tests/MockUpstreamPort.cs` sdílí `GetFreeTcpPort()` a `StartListener(port)`: při `HttpListenerException` (port mezi zjištěním a `Start()` obsadil jiný proces) zkusí až 8× nový port a vrátí skutečné `BaseUrl`. Používají ho mock upstreamy v `ZonioTelemetryTests`, `ZonioUnitBridgeTests` a `ZonioObserverTests` (vzor z `WorkshopSpawnTests`/`WorkshopMountTests`). Past: `mock.BaseUrl` číst až po `mock.Start()`. Reviewer 30× `WhatIf.Workshop.Server.Tests` bez FAIL; četnost původního závodu nezměřena.
