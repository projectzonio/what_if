# Workshop Protocol v0 (`WhatIf.Workshop.Server`)

Ticket: `WI-014` (`agent_pool/shared/briefs/WI-014.md`).  
Doménový model: `src/WhatIf.Workshop` (`WI-013`, `agent_pool/shared/reviews/WI-013.md`).  
Architektonický kontext: `research/claude/zonio-whatif-integration-20261123.md` §3.1 (dílna jako 1× real-time bublina), §3.3 (klient vlastní rozhodnutí, server vlastní fyziku; single-player = localhost server + klient), §3.7 (offline localhost vs. online server) a `research/claude/wi016-megatower-sizing.md` §1.7, §5 (rozměry věže a venkovní parcely; všechna rozměrová čísla v konfiguracích jsou **návrh, nezměřeno**).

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
