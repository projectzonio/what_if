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
updated: 2026-12-01
status: provisional
aliases:
  - zonio-unit-bridge
  - ZonioUnitRegistry
  - katalog desek
  - board-catalog
  - obousměrné jednotky
---

# Dílna: obousměrné jednotky Zonio (most, katalog desek)

Součást [[workshop]] (rozcestník); rozdělení `WI-068`.

## Obousměrné jednotky Zonio (`WI-037`, `WI-038`, `WI-051`)
- **Obousměrné sestavování jednotek v Dílně Reality 1 (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md`, `WI-037`, `D-044` bod 2, [[planetary-engine-research]]):** autorita stavu jednotek zůstává výhradně v Zonio sim a čtecí větev (`WI-030`/`032`/`033`) i Realita 2 (`404 zonio-observer-disabled`) zůstávají zachovány; `WhatIf.Workshop.Server` vystaví loopback gateway (`GET /v0/zonio/units`, `POST /v0/zonio/units`, `POST /v0/zonio/units/{unitId}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{requestId}`, `WS /v0/events` `zonio-units-delta` + `zonio-request-status`) s povinným `idempotencyKey` (SHA-256 kontrola těla -> `409`), atomickou perzistencí `zonio-units.v0.json` / `zonio-assembly-requests.v0.json` a striktním zachováním sim-only pojistek z `D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:19-25` (zákaz `gate.configcmd.real`, MAC mimo `AA:BB:CC:DD:EE:`, `base_topic` mimo `zonio/sim/...`, `controllers.db`, zápisu proti `:4174`/`:3000`). Mezery v `zonio_app` HTTP `/ai/v1/control` (`link.create`/`link.remove`/`fw.close`, `/ai/v1/families`) jsou zdokumentovány pro samostatný krok; všechna prahová čísla (`1000 ms`, `4 Hz / 250 ms`, `45 s`, `1000` záznamů) jsou „návrh, nezměřeno“ a technický kontrakt `ADR-017` zůstává `Proposed` do ověření implementace.

- **Obousměrná vrstva v `WhatIf.Workshop.Server` (Krok 2, `WI-038`):** role `zonio-unit-bridge` (`"http-bridge-v1"`, aktivní pouze v `data/workshop/modules.reality1.v0.json`; Realita 2 vrací `404 zonio-observer-disabled`, absence bridge `404 zonio-unit-bridge-disabled`). `ZonioUnitRegistry` se napojuje na `ZonioReadObserver.PollObservedAsync`, probuje `/api/families` (jen při výchozím prefixu `/ai/v1`) nebo `<prefix>/families` a při `404`/`405` nastavuje `capabilities.canAssemble = false` (`501 write-upstream-readonly` při zachované čtecí větvi), rekonstruuje `units[]`/`links[]` s deterministickým umístěním sim-first jednotek na patře `0` a posílá `WS zonio-units-delta` (throttle `250 ms` / `4 Hz` — „návrh, nezměřeno“; při `NEW_RUN`/`CURSOR_EVICTED` okamžité `resetRequired = true`). `ZonioControlClient` + `ZonioRequestStore` obsluhují `GET /v0/zonio/units`, `POST /v0/zonio/units`, `POST /v0/zonio/units/{unitId}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{requestId}` + `WS zonio-request-status` s `idempotencyKey` (`^[A-Za-z0-9_.:-]{1,128}$` + SHA-256 kanonického těla -> `200` replay / `409` mismatch), `expectedRunId` (`409 run-mismatch`), kontrolou slotu (`409 slot-occupied`), atomickou perzistencí `zonio-units.v0.json` + `zonio-assembly-requests.v0.json` (retence `1000`, timeout `45 s` — „návrh, nezměřeno“), kill/restart obnovou proti prvnímu `snapshot` bez tichého opakování `fw.mount` a `403` pojistkami (`gate.configcmd.real`, `x-fwtwin-hw-token`, MAC mimo `AA:BB:CC:DD:EE:`, `base_topic` mimo `zonio/sim/...` nebo `> 63` B UTF-8). `src/WhatIf.Workshop/**` zůstává beze změny, `0` NuGet balíčků; opravena poznámka v `PROTOCOL-v0.md:5` a vše ověřeno v `ZonioUnitBridgeTests.cs`.
- **Katalog desek/periferií a DTO (Krok 1, `WI-051`):** `data/workshop/zonio-boards.v0.json` pokrývá všech 6 SoC z `zrfw` (`esp32`, `esp32c3`, `esp32c6`, `esp32s3`, `esp8266`, `esp32s2`), `12` breakout modulů, `2` protoboardy (`breadboard-400`, `perfboard-50x70`) s roztečí `2,54 mm` a `18` mapování `familyBindings` (`dimensionsProvisional: true`, `notes` s označením `provisional` / `navrh, nezměřeno`). `ZonioBoardCatalog` (`src/WhatIf.Workshop.Server/ZonioBoardCatalog.cs`) validuje unikátnost ID/pinů a formát svorky `<unitId>:pin:<pinId>` (`FormatTerminalUid`), `WorkshopServerHost` vystavuje `GET /v0/zonio/board-catalog` (`200` v Realitě 1, `404 zonio-observer-disabled` v Realitě 2); `ProtocolModels.cs` a `ZonioModels.cs` zrcadlí `JsonUtility`-kompatibilní DTO bez `Dictionary`, ověřeno v `ZonioBoardCatalogTests.cs` + `compile-check.ps1`.
