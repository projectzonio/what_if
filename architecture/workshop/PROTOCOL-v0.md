# Workshop Protocol v0 (`WhatIf.Workshop.Server`)

Ticket: `WI-014` (`agent_pool/shared/briefs/WI-014.md`).  
Doménový model: `src/WhatIf.Workshop` (`WI-013`, `agent_pool/shared/reviews/WI-013.md`).  
Architektonický kontext: `D-029` / `D-043` / `D-044` (`decisions/DECISION_LOG.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md` — Realita 1 = Zonio Lab s časem a autoritou stavu v Zonio sim bez zásahu serveru What If; Realita 2 = What If online / kampaň s časem serveru 1:1 bez časové bubliny), `research/claude/zonio-whatif-integration-20261123.md` §3.3 (klient vlastní rozhodnutí, server vlastní fyziku; single-player = localhost server + klient), §3.7 (offline localhost vs. online server) a `research/claude/wi016-megatower-sizing.md` §1.7, §5 (rozměry věže a venkovní parcely; všechna rozměrová čísla v konfiguracích jsou **návrh, nezměřeno**).

## 1. Transport a bezpečnostní hranice v0

- **Vazba výhradně na loopback:** Kestrel poslouchá pouze na `127.0.0.1:<port>` (`IPAddress.Loopback`). Protokol v0 neobsahuje autentizaci, a server proto nikdy neposlouchá na `0.0.0.0`, `::` ani externích rozhraních (`agent_pool/shared/briefs/WI-014.md:16`, `.planning/what-if/tasks/WI-014.md:38`).
- **Výchozí port:** `5280` (návrh, nezměřeno); `--port 0` vybere volný port přidělený OS (pro automatické testy).
- **Kódování a serializace:** UTF-8 JSON (`application/json; charset=utf-8`), veřejná camelCase pole DTO (`JsonSerializerOptions { IncludeFields = true }`), přímo kompatibilní se `System.Text.Json` i Unity `JsonUtility` (`agent_pool/shared/briefs/WI-014.md:12`).
- **Verze protokolu v každé odpovědi:** každý HTTP JSON objekt (včetně chyb 400/404) i každá WebSocket zpráva nese na nejvyšší úrovni pole `"protocol": "v0"` (`agent_pool/shared/briefs/WI-014.md:25`). U endpointů vracejících existující DTO (`SiteDef`, `FloorDef`, `ElevatorResult`) jsou pole DTO umístěna přímo na kořenové úrovni vedle `"protocol": "v0"`, takže klient sdílející `WhatIf.Workshop.dll` může odpověď deserializovat přímo do `SiteDef` / `FloorDef` / `ElevatorResult` bez mezivrstvy.

## 2. Konfigurace, moduly a perzistence stavu

- **Datová složka (`--data-dir`, výchozí `data/workshop/`):**
  - `site.v0.json` (`SiteDef`): lokální rovina místa v metrech (`x` = východ, `z` = sever, `y` = nahoru; `src/WhatIf.Workshop/SiteModel.cs:18-44`). Obsahuje parcelu `building` (`160 × 120 m`, `buildingId = "building.skyscraper.v0"`), `substation` (`40 × 60 m`), `generator-yard` (`45 × 60 m = 2 700 m²`), venkovní střelnici `range-300` (`320 × 30 m`, `≥ 300 × 20 m`) a obslužné ulice `12 m` bez vzájemného překryvu (`research/claude/wi016-megatower-sizing.md` §1.7, §1.14, §1.15, §4.2 — návrh, nezměřeno).
  - `building.*.json` (`BuildingSpec`, v0: `building.skyscraper.v0.json`): `160 × 120 m`, `108` pater, vrchol `totalHeight = 414,8 m`, jádro `36 × 20 m` na `(62, 50)` s 8 výtahy `4 × 4 m` (`e1`–`e8`, jih/sever) a 2 schodišti (`s1`, `s2`, západ/východ) a pásy `tech-base`, `datacenter`, `karting`, `shooting`, `tech-mid`, `tech-top` (`research/claude/wi016-megatower-sizing.md` §5 — návrh, nezměřeno).
  - `modules.v0.json` (`ModuleSelection`): pole `bindings[{ role, implementation }]` (`clock` → `pc`, `elevator` → `teleport`, `building-generator` → `grid-v0`).
- **Modulární rozlišení rolí (`ModuleRegistry`):** server při startu vytvoří registr přes `WorkshopDefaults.CreateRegistry(ModuleContext)`, zavolá volitelný startovací hook `WorkshopServerOptions.ConfigureRegistry` a všechny role (`building-generator`, `clock`, `elevator`) resolvuje výhradně přes `ModuleRegistry` (`src/WhatIf.Workshop/Modules.cs:259-300`). Priorita načtení výběru modulů:
  1. explicitní `--modules-file <cesta>`,
  2. `<state-dir>/modules.v0.json` (pokud existuje — umožňuje lokální nebo testovací přepnutí modulu bez zásahu do verzovaného `data/workshop/modules.v0.json`, `agent_pool/shared/briefs/WI-014.md:43`),
  3. `<data-dir>/modules.v0.json`.
- **Stav (`--state-dir`, výchozí git-ignorované `artifacts/workshop/`):**
  - Soubor `state.v0.json` uchovává polohy osazenstva (`occupants[]`).
  - Načítá se při startu serveru; při každé úspěšné jízdě výtahem se zapíše do dočasného souboru `state.v0.json.<guid>.tmp` ve stejné složce (`Flush(flushToDisk: true)`) a atomicky přejmenuje na `state.v0.json` (`File.Move(..., overwrite: true)`).

## 3. HTTP endpointy

### `GET /v0/health`

Kontrola běhu serveru (`200 OK`):

```json
{
  "protocol": "v0",
  "ok": true,
  "service": "WhatIf.Workshop.Server",
  "utc": "2026-11-24T07:00:00.0000000Z"
}
```

### `GET /v0/site`

Definice místa a parcel (`200 OK`, tvar `SiteDef` + `"protocol"`):

```json
{
  "protocol": "v0",
  "id": "site.workshop.v0",
  "name": "Workshop Megatower Site (v0)",
  "plots": [
    {
      "id": "building",
      "kind": "building",
      "x": 12.0,
      "z": 12.0,
      "width": 160.0,
      "depth": 120.0,
      "rotationDeg": 0.0,
      "buildingId": "building.skyscraper.v0"
    }
  ]
}
```

### `GET /v0/modules`

Registrované manifesty z `registry.GetManifests()` a aktivní `ModuleSelection` (`200 OK`):

```json
{
  "protocol": "v0",
  "manifests": [
    {
      "id": "workshop.clock.pc",
      "role": "clock",
      "implementation": "pc",
      "version": "0.1.0",
      "provides": ["clock"],
      "requires": []
    }
  ],
  "selection": {
    "bindings": [
      { "role": "clock", "implementation": "pc" },
      { "role": "elevator", "implementation": "teleport" },
      { "role": "building-generator", "implementation": "grid-v0" }
    ]
  }
}
```

### `GET /v0/clock`

Aktuální čas autoritativních hodin dílny z `IClock` (`200 OK`):

```json
{
  "protocol": "v0",
  "utc": "2026-11-24T07:00:00.0000000Z",
  "source": "pc"
}
```

### `GET /v0/buildings/{id}`

Hlavička budovy **bez `columns` a `slots`** (`200 OK`, důvod dle `agent_pool/shared/reviews/WI-013.md:27` — celá věž má desítky tisíc slotů a sloupů, zatímco klient při teleportovém výtahu kreslí aktuální patro):

```json
{
  "protocol": "v0",
  "id": "building.skyscraper.v0",
  "width": 160.0,
  "depth": 120.0,
  "slabThickness": 0.3,
  "floorCount": 108,
  "totalHeight": 414.8,
  "core": {
    "x": 62.0,
    "z": 50.0,
    "width": 36.0,
    "depth": 20.0,
    "fromFloor": 0,
    "floorCount": 108,
    "shafts": [
      {
        "id": "e1",
        "kind": "elevator",
        "x": 64.0,
        "z": 50.0,
        "width": 4.0,
        "depth": 4.0,
        "doorSide": "south",
        "doorX": 66.0,
        "doorZ": 50.0,
        "landingX": 66.0,
        "landingZ": 49.5,
        "fromFloor": 0,
        "floorCount": 108
      }
    ]
  },
  "floors": [
    {
      "index": 0,
      "elevation": 0.0,
      "height": 8.0,
      "slabThickness": 0.3,
      "bandId": ""
    }
  ]
}
```

Neznámé `{id}` vrací `404 Not Found` s chybovou obálkou níže.

### `GET /v0/buildings/{id}/floors/{index}`

Jedno celé patro (`200 OK`, tvar `FloorDef` + `"protocol"`):

```json
{
  "protocol": "v0",
  "index": 5,
  "elevation": 28.0,
  "height": 12.0,
  "slabThickness": 0.3,
  "bandId": "karting",
  "columns": [],
  "slots": []
}
```

Neznámé `{id}` nebo `{index}` mimo `0..floorCount-1` (včetně nečíselné hodnoty) vrací `404 Not Found`.

### `GET /v0/state`

Aktuální uložené polohy osazenstva (`200 OK`, shodný tvar se souborem `state.v0.json`):

```json
{
  "protocol": "v0",
  "updatedUtc": "2026-11-24T07:00:01.2345678Z",
  "occupants": [
    {
      "occupantId": "player-1",
      "buildingId": "building.skyscraper.v0",
      "floorIndex": 5,
      "x": 66.0,
      "y": 28.0,
      "z": 49.5,
      "updatedUtc": "2026-11-24T07:00:01.2345678Z"
    }
  ]
}
```

### `POST /v0/elevator/request`

Žádost o jízdu výtahem (`ElevatorRequest` → `ElevatorResult` + `"protocol"`, `200 OK`):

Požadavek:

```json
{
  "buildingId": "building.skyscraper.v0",
  "shaftId": "e1",
  "fromFloor": 0,
  "toFloor": 5,
  "occupantId": "player-1",
  "x": 66.0,
  "y": 0.0,
  "z": 49.5
}
```

Odpověď:

```json
{
  "protocol": "v0",
  "ok": true,
  "reason": "",
  "floorIndex": 5,
  "x": 66.0,
  "y": 28.0,
  "z": 49.5,
  "durationSeconds": 0.0
}
```

Při `ok == true` server:
1. aktualizuje polohu `occupantId` (pokud není prázdné) a atomicky přepíše `state.v0.json`,
2. rozešle WebSocket událost `occupant-moved` všem připojeným klientům na `/v0/events`.

Při odmítnutí doménovým pravidlem (`out-of-door-reach`, `shaft-not-elevator:...`, `unknown-building:...`, `to-floor-out-of-range:...`) vrací `200 OK` s `"ok": false` a vyplněným `"reason"` bez zápisu do stavu. Neplatný JSON v těle požadavku vrací `400 Bad Request`.

### Chybová odpověď (`404 Not Found` / `400 Bad Request`)

```json
{
  "protocol": "v0",
  "error": "floor-not-found",
  "message": "Unknown floor index '999' for building 'building.skyscraper.v0' (valid range 0..107)."
}
```

## 4. WebSocket `/v0/events`

Klient otevře WebSocket spojení na `ws://127.0.0.1:<port>/v0/events`. Server odesílá textové UTF-8 JSON rámce:

1. **`clock` (perioda 1 Hz, návrh dle `agent_pool/shared/briefs/WI-014.md:31`):**

```json
{
  "protocol": "v0",
  "type": "clock",
  "utc": "2026-11-24T07:00:01.0000000Z",
  "source": "pc"
}
```

2. **`occupant-moved` (po každé úspěšné jízdě výtahem):**

```json
{
  "protocol": "v0",
  "type": "occupant-moved",
  "occupantId": "player-1",
  "buildingId": "building.skyscraper.v0",
  "shaftId": "e1",
  "fromFloor": 0,
  "toFloor": 5,
  "floorIndex": 5,
  "x": 66.0,
  "y": 28.0,
  "z": 49.5,
  "utc": "2026-11-24T07:00:01.2345678Z"
}
```

3. **`zonio-state` (Realita 1, throttle návrh `250 ms` / `4 Hz` — `návrh, nezměřeno`):**

   - Vysílá se při změně stavu `ZonioReadObserver` (`connectionState`, `syncMode`, `runId`, telemetrie, `labActivityState`).

4. **`zonio-units-delta` (Realita 1, throttle návrh `250 ms` / `4 Hz` — `návrh, nezměřeno`):**

```json
{
  "protocol": "v0",
  "type": "zonio-units-delta",
  "runId": "run_20261127_130000_default",
  "catalogRevision": 42,
  "resetRequired": false,
  "upsertedUnits": [],
  "removedUnitIds": [],
  "upsertedLinks": [],
  "removedLinkIds": []
}
```

   - Při `NEW_RUN` nebo `CURSOR_EVICTED` má `resetRequired = true` a klient provede plný re-sync přes `GET /v0/zonio/units`.

5. **`zonio-request-status` (Realita 1):**

```json
{
  "protocol": "v0",
  "type": "zonio-request-status",
  "request": {
    "protocol": "v0",
    "requestId": "req_01J...",
    "idempotencyKey": "unity-f0-slot12-0001",
    "runId": "run_20261127_130000_default",
    "operation": "create-unit",
    "status": "confirmed",
    "unitId": "u_01J...",
    "simInstanceId": "i3",
    "errorCode": "",
    "message": "",
    "createdUtc": "2026-11-27T13:15:00.0000000Z",
    "updatedUtc": "2026-11-27T13:15:01.0000000Z"
  }
}
```

6. **`zonio-unit-telemetry` (Realita 1, WI-064):** `{protocol, type, runId, unitId, telemetryQuality, lastTelemetryUtc, values[], actuators[]}` (pole jako v deskriptoru, § 5). Posílá se jen při změně otisku hodnot/kvality jednotky, nejvýš 1× za `250 ms` na jednotku (`ZonioUnitRegistry.DeltaThrottleMs`) a nejvýš 1× za poll observeru. Změřeno v review WI-064 (30 s, light přepínaný po 400 ms): max 1 zpráva/s na jednotku, min. mezera 1991 ms; bez změny hodnot žádná zpráva. Samotný vzorek neposílá `zonio-units-delta` (0× v měření); `upsertedUnits` v deltě nese aktuální telemetrii jednotky.

## 5. Zonio Lab endpointy (pouze Realita 1, `data/workshop/modules.reality1.v0.json`)

V Realitě 2 (`data/workshop/modules.v0.json` bez role `zonio-observer`) vrací všechny `/v0/zonio/*` endpointy `404 zonio-observer-disabled`. Pokud je aktivní `zonio-observer`, ale chybí role `zonio-unit-bridge`, zůstává čtecí větev funkční a zápisové endpointy vrací `404 zonio-unit-bridge-disabled`.

- **Čtecí větev (`zonio-observer`, poll perioda `1000 ms` — `návrh, nezměřeno`):**
  - `GET /v0/zonio/state` (`ZonioStateResponse`)
  - `GET /v0/zonio/series?sinceSeq=&maxPoints=600` (`ZonioSeriesResponse`)
  - `GET /v0/zonio/runs` (`ZonioRunsResponse`)
  - `GET /viewer/` (statické read-only HTML/JS/CSS bez externích CDN)
- **Obousměrná větev sestavování jednotek (`zonio-unit-bridge`, `ADR-017` / `ZONIO-UNIT-ASSEMBLY-CONTRACT.md`):**
  - `GET /v0/zonio/units` (`ZonioUnitsResponse`): aktuální `runId`, `catalogRevision`, `capabilities`, `families[]`, `units[]`, `links[]`.
  - `POST /v0/zonio/units` (`ZonioCreateUnitRequest` → `ZonioAssemblyRequestResponse`): `202 Accepted` (nový požadavek), `200 OK` (idempotentní replay), `400`/`403`/`404`/`409`/`422`/`501`.
  - `POST /v0/zonio/units/{unitId}/remove` (`ZonioRemoveUnitRequest` → `ZonioAssemblyRequestResponse`): `fw.stop` + přechod jednotky do `removed`.
  - `POST /v0/zonio/links` (`ZonioLinkRequest` → `ZonioAssemblyRequestResponse`): `home_binding` (`home.bind` + `home.links.sync`) nebo `link_bridge` (jen při `capabilities.canLinkHttp == true`, jinak `501 link-http-unsupported`).
  - `GET /v0/zonio/requests/{requestId}` (`ZonioAssemblyRequestResponse`, `200` / `404`).
  - `POST /v0/zonio/units/{unitId}/control` (WI-064, `ZonioUnitControlRequest` → `ZonioUnitControlResponse`): tělo `{"idempotencyKey":"…","command":"button press","expectedRunId":""}` (`expectedRunId` volitelné) → `200 {protocol, runId, unitId, simInstanceId, command, idempotencyKey, status:"sent", replayed, sentUtc}`; přeposílá `/ai/v1/control {action:"fw.control", instanceId, command, idempotencyKey}`. Chyby: `400 invalid-json|invalid-idempotency-key|invalid-command`, `403 real-hardware-forbidden`, `404 unit-not-found|zonio-observer-disabled|zonio-unit-bridge-disabled`, `409 idempotency-key-mismatch|run-mismatch|unit-not-bound`, `501 write-upstream-readonly`, `502 fw-control-failed|upstream-unreachable`. Request log zapisuje i tyto requesty.
- **Per-unit telemetrie (WI-064, zdroj fw-lab `/ai/v1/events` `mqtt.publish` `data.plain`):** `ZonioUnitDescriptor` má aditivní pole s výchozí hodnotou (starší klient je ignoruje): `values: ZonioTelemetryMetric[]` (`{key, numValue, textValue, hasNum, unit, sourceTopic, updatedUtc}`; `numValue` platí jen při `hasNum == true`), `actuators: ZonioActuatorState[]` (`{id, state, level, hasLevel, controllable}`), `telemetryQuality: "ok"|"stale"|"fault"|"unreadable"` (výchozí `"stale"`), `lastTelemetryUtc` (`tsWall` posledního vzorku, `""` bez vzorku). Nečitelný payload (`plain == null`) je `unreadable`, nikdy `0`. `stale` po `15 s` bez vzorku (`ZonioTelemetry.StaleTimeoutMs`, návrh; review WI-064 změřil přechod za 11,7 s a 13,3 s po zastavení fw-lab). Crypto v2 rodiny (`light`, `blind`, `contact_c3`, `ambient_light`, weather v28) jsou čitelné od opravy fw-lab tapu v `zonio_app` (ZONIO-REQ-001, simulace `8aadd31`).
- **Idempotence, perzistence a pojistky (`návrh, nezměřeno`):**
  - Povinný `idempotencyKey` (`^[A-Za-z0-9_.:-]{1,128}$`, `návrh, nezměřeno`) + SHA-256 kontrola kanonického těla (`409 idempotency-key-mismatch`).
  - Atomický zápis `<state-dir>/zonio-units.v0.json` a `<state-dir>/zonio-assembly-requests.v0.json` (retence max `1000` záznamů, provisioning timeout `45 s` — obojí `návrh, nezměřeno`). Po restartu se `accepted`/`pending` záznamy vyhodnotí proti prvnímu `snapshot` bez tichého opakování `fw.mount`.
  - Sim-only pojistky: `403 real-hardware-forbidden` (`gate.configcmd.real`, `x-fwtwin-hw-token`, MAC mimo `AA:BB:CC:DD:EE:`), `403 sandbox-prefix-required` (`base_topic` mimo `zonio/sim/...` nebo `> 63` B UTF-8), `501 write-upstream-readonly` při read-only upstreamu.
