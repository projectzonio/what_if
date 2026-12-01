---
type: entity
sources:
  - src/WhatIf.Workshop.Server/WorkshopServerHost.cs
  - src/WhatIf.Workshop.Server/WorkshopEventHub.cs
  - src/WhatIf.Workshop.Server/WorkshopStateStore.cs
  - src/WhatIf.Workshop.Server/ProtocolModels.cs
  - src/WhatIf.Workshop.Server/Program.cs
  - tests/WhatIf.Workshop.Server.Tests/Program.cs
  - architecture/workshop/PROTOCOL-v0.md
  - tools/whatif-workshop/run-server.ps1
  - agent_pool/shared/reviews/WI-014.md
  - agent_pool/shared/briefs/WI-014.md
  - architecture/workshop/ZONIO-REALITY1-BASELINE.md
  - agent_pool/shared/reviews/WI-028.md
  - src/WhatIf.Workshop.Server/ZonioReadObserver.cs
  - src/WhatIf.Workshop.Server/wwwroot/viewer/index.html
  - src/WhatIf.Workshop.Server/wwwroot/viewer/viewer.js
  - src/WhatIf.Workshop.Server/wwwroot/viewer/viewer.css
  - tests/WhatIf.Workshop.Server.Tests/ZonioObserverTests.cs
  - data/workshop/modules.reality1.v0.json
  - agent_pool/shared/reviews/WI-030.md
  - agent_pool/shared/reviews/WI-033.md
updated: 2026-12-01
status: provisional
aliases:
  - Dílna server
  - WhatIf.Workshop.Server
  - protokol v0
  - zonio-observer
  - viewer
---

# Dílna: localhost server (WI-014) a čtecí vrstva Zonio Reality 1

Součást [[workshop]] (rozcestník); rozdělení `WI-068`.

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

## Čtecí vrstva Zonio Reality 1 (`WI-028`..`WI-033`)
- **Čtecí kontrakt a server (`architecture/workshop/ZONIO-REALITY1-BASELINE.md`, `WI-028`, `WI-030`, `WI-033`):** `WhatIf.Workshop.Server` v Realitě 1 pouze čte (`HTTP GET` + read-only soubory stop), nikdy nepíše `POST /ai/v1/control`. Aktivní lokální zdroje pravdy v `D:/workspace/zonio_app`: Node backend `:3000` (proxy `/api/ai-bridge/v1/*` s autentizací), `fw_twin_cpp/viz/server.mjs` (`:4173`), `soak/read-only-bridge.mjs` (`:4174` jen `GET`). Pozor na past `event-bus.mjs`: `bufferMax = 20000`, neznámý kurzor v `eventsSince` tiše vrátí události od `0`; proto `ZonioReadObserver` parsuje `evt_(\d+)` a drží 5stavový automat (`CONTIGUOUS`, `CURSOR_EVICTED`, `NEW_RUN`, `FINISHED_ARCHIVE`, `UPSTREAM_OFFLINE`).
- **Implementace v `WhatIf.Workshop.Server` (`WI-030`, `WI-033`):** role `zonio-observer` (`IZonioObserver`, výchozí `"http-read-v1"`) je registrovaná v `WorkshopServerHost.cs` (`src/WhatIf.Workshop` zůstává beze změny); aktivuje se jen v profilu Reality 1 (`data/workshop/modules.reality1.v0.json`), zatímco výchozí `data/workshop/modules.v0.json` (Realita 2) observer nevytváří a `/v0/zonio/*` vrací `404 zonio-observer-disabled`. Od `WI-033` jsou upstream i autentizace konfigurovatelné přes CLI/env (`--zonio-upstream-url`/`ZONIO_UPSTREAM_URL`, `--zonio-upstream-prefix`/`ZONIO_UPSTREAM_PREFIX` včetně `/api/ai-bridge/v1`, `--zonio-upstream-token-env`/`ZONIO_UPSTREAM_TOKEN` bez logování hodnoty, `--zonio-dashboard-url`/`ZONIO_DASHBOARD_URL`, `--zonio-poll-ms`, `--zonio-runs-root`; výchozí zůstává `:4174` + `/ai/v1`). `dashboardUrl` je **HTTPS-only** (výchozí `https://localhost:3000/home.html`; `http://` vyhodí `ArgumentException` v serveru a v `/viewer/` zablokuje odkaz štítkem `HTTPS-only`). Statický interaktivní read-only `/viewer/` (`wwwroot/viewer/{index.html,viewer.js,viewer.css}`, 0 npm/CDN) podporuje přepínání křivek (`pwmPct`, `measuredLux`, `canopyTempC`), časové okno (`Last 60`/`200`/`All 600` + posuvník), výběr běhu z `/v0/zonio/runs` a detail bodu/`gap`. `ZonioPollIntervalMs` (`1000 ms`) a `maxPoints = 600` (`MaxSeriesCapacity = 20000`) jsou „návrh, nezměřeno“.
