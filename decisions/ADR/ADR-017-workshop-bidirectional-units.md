# ADR-017: Obousměrné sestavování jednotek v Dílně Reality 1 (Zonio Lab)

- **Stav:** **Směr (obousměrné sestavování jednotek v Realitě 1 při zachování autority v Zonio sim): Accepted — `D-044` bod 2** (`decisions/USER_DECISIONS.md:292-295`) · **Technický zápisový a synchronizační kontrakt (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`): Accepted — `D-045`** (uživatel 2026-11-29; prahová čísla zůstávají návrh, nezměřeno) · `DECISION_LOG` (`decisions/DECISION_LOG.md`): D-019 (omezení „pouze zobrazovač“ nahrazeno pro Realitu 1), D-029, D-043, D-044, D-045
- **Datum:** 2026-11-27 (`WI-037`)
- **PE:** — (Dílna W1/W2 Realita 1; od What If herní simulace oddělena dle `D-019`, `D-029`, `D-043`)
- **Rozpory:** — (`D-044` bod 2 explicitně rozšiřuje `D-019` a `D-043` bez sporu ve zdrojích)
- **Validace:** Navazující implementační brány Reality 1 (unit testy zápisového klienta, idempotence a pojistek + Unity scéna Reality 1 a frame-time regrese; veškerá prahová čísla v kontraktu jsou návrh, nezměřeno)
- **Podklad:** `decisions/USER_DECISIONS.md:290-295`, `decisions/DECISION_LOG.md:49,59,68,73-74`, `architecture/workshop/ZONIO-REALITY1-BASELINE.md`, `architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:19-25`

## Kontext

- Původní rozhodnutí `D-019` (2026-11-24) a `D-043` (2026-11-25) definovala Zonio Lab (Realita 1) jako odtrženou od serveru What If (Realita 2) a omezila Unity Dílnu na čtecí zobrazovač Zonio simulací (`decisions/DECISION_LOG.md:49,73`). Na tomto základě vznikla čtecí větev `ZonioReadObserver` + `/v0/zonio/*` + `/viewer/` + Unity HUD/stůl (`WI-028`, `WI-030`, `WI-032`, `WI-033`; `src/WhatIf.Workshop.Server/ZonioReadObserver.cs`, `WorkshopServerHost.cs:512-566`).
- Dne 2026-11-27 (~13:10, `D-044` bod 2, `decisions/USER_DECISIONS.md:292`) uživatel rozhodl o rozšíření Reality 1:
  > *„Chci v dílně sestavovat jednotky, takže potřebujeme obousměrnou interakci. Z backendu sim sestavovat jednotky ve hře, ze hry stavět jednotky do sim.“*
- Zároveň `zonio_app` již má zavedené bezpečnostní stráže mezi sandboxem simulovaných jednotek (`AA:BB:CC:DD:EE:*`, `zonio/sim/*`, `gate.configcmd`) a produkčním hardwarem (`gate.configcmd.real` s 5 branami a oddělenou registrací `controllers.db`), které se nesmějí oslabit (`D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:12,19-25`, `simulace/fw_twin_cpp/viz/server.mjs:785-902`).

## Rozhodnutí

1. **Obousměrnost v Realitě 1 se zachovanou autoritou v Zonio sim (`Accepted — D-044 bod 2`, `D-043`):**
   - **Směr A (`sim -> Unity`):** Jednotky a vazby vzniklé nebo změněné v Zonio sim se promítají do Unity Dílny v Realitě 1 (stav `provisioning | online | fault | removed`).
   - **Směr B (`Unity -> sim`):** Jednotky a vazby postavené hráčem v Unity Dílně (Realita 1) se zakládají v Zonio sim jako simulované jednotky přes existující povrch `zonio_app`.
   - **Autorita a čtecí větev:** Autorita stavu jednotek, firmwarové logiky a simulované fyziky zůstává výhradně v Zonio sim (`D-043`, `D-044`). Unity komunikuje výhradně s `WhatIf.Workshop.Server` (`127.0.0.1`, protokol `v0`) a čte potvrzený výsledek z read-modelu; dosavadní čtecí větev (`GET /v0/zonio/{state,series,runs}`, `/viewer/`, `WS zonio-state`) zůstává nedotčená.
2. **Oddělení od Reality 2 (`Accepted — D-019`, `D-029`, `D-043`):**
   - Zápisový ani čtecí Zonio kontrakt se v Realitě 2 (`data/workshop/modules.v0.json` bez Zonio modulů) neaktivuje a `ADR-010` bod 0 se nemění (`decisions/ADR/ADR-010-distributed-time.md:18`).
3. **Technický zápisový a synchronizační kontrakt (`Accepted — D-045` — `architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`):**
   - `WhatIf.Workshop.Server` vystaví loopback proxy zápisové endpointy (`POST /v0/zonio/units`, `POST /v0/zonio/units/{unitId}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{requestId}`) s povinným `idempotencyKey`, perzistovaným stavem požadavků (`accepted | pending | confirmed | rejected`) odolným vůči rekonexi i restartu, a s rozlišením `WS /v0/events` (`zonio-units-delta`, `zonio-request-status`) + plného re-syncu (`GET /v0/zonio/units`) při `CURSOR_EVICTED` / `NEW_RUN`.
   - Zápisové požadavky směrují na existující kontrolní a Gate rozhraní `zonio_app` (`:4173` `POST /ai/v1/control`: `fw.mount`, `fw.stop`, `gate.selfconfig`, `gate.configcmd`, `home.bind`, `home.links.sync`), přičemž přímé HTTP ovládání `LinkBridge` (`link.create` / `link.remove`) a `/ai/v1/families` v `zonio_app` je navrženo jako samostatný malý krok před nebo vedle plného zapojení vazeb.
   - **Bezpečnostní hranice (`agent-capabilities.v1.json:19-25`):** Z Dílny jsou striktně odmítány operace mimo sandbox (`base_topic` mimo `zonio/sim/...`), ne-syntetické MAC adresy (mimo `SIM_UNIT_MAC_PREFIX` `AA:BB:CC:DD:EE:`), akce `gate.configcmd.real`, zápisy do `controllers.db` a zápisy při read-only upstreamu (`:4174` soak bridge / `:3000` `/api/ai-bridge/v1`).

## Důsledky

- Realita 1 přestává být čistě pasivní zobrazovač, aniž by Unity nebo What If server převzaly autoritu nad Zonio simulací nebo obcházely bezpečnostní vrstvy `zonio_app`.
- Časové prahy, velikosti front a timeouty v kontraktu (`1000 ms` poll, `4 Hz` / `250 ms` WS throttle, `45 s` provisioning timeout, `1000` záznamů v žurnálu požadavků) zůstávají **`návrh, nezměřeno`** až do ověření implementačními tickety.
- Implementace se rozpadá do tří navazujících kroků (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md` §7): (1) volitelné/malé rozšíření `zonio_app` (`ai-routes.mjs` o `link.create`/`link.remove`/`fw.close` a `/ai/v1/families`), (2) `WhatIf.Workshop.Server` zápisový klient + unit testy, (3) Unity Dílna (`ZonioUnitAssembler` + UI stavby + výkonové/scénové testy).

## Stav

- **Směr (`D-044` bod 2, bod 1 a 2 výše):** **Accepted** (rozhodnutí uživatele 2026-11-27, `decisions/USER_DECISIONS.md:292-295`).
- **Technický kontrakt (bod 3 a §3–§7 `ZONIO-UNIT-ASSEMBLY-CONTRACT.md`):** **Accepted** (uživatel 2026-11-29, `D-045`, po sérii WI-038..053 a živém E2E WI-044/046). Prahy a timeouty zůstávají návrh, nezměřeno; funkční ověření cestou hráče doplňují WI-055/WI-056 (PD-009).

## Zdroje

- `decisions/USER_DECISIONS.md:7,11-13,220-225,282-295` · `decisions/DECISION_LOG.md:49,59,68,73-74`
- `decisions/ADR/ADR-010-distributed-time.md:18` · `decisions/ADR/README.md:5-13`
- `architecture/workshop/ZONIO-REALITY1-BASELINE.md:1-95` · `architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`
- `src/WhatIf.Workshop/BuildingModel.cs:19-24,96-184` · `src/WhatIf.Workshop.Server/WorkshopServerHost.cs:17,130-154,189-258,512-566` · `src/WhatIf.Workshop.Server/ZonioReadObserver.cs:20-47,246-458`
- `D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:9-25` · `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs:399-550,603-646,720-902,983,1150-1161` · `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/ai-routes.mjs:21-45,146-281,342-353` · `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/gate-bridge.mjs:23-24,67-130,132-322`
