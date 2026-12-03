# Zonio Lab (Realita 1) — Kontrakt obousměrného sestavování jednotek (`D-044`)

Ticket: `WI-037` (`agent_pool/shared/briefs/WI-037.md`).  
Rozhodnutí: `D-019`, `D-029`, `D-038`, `D-043`, `D-044` bod 2 (`decisions/DECISION_LOG.md:49,59,68,73-74`; `decisions/USER_DECISIONS.md:290-295`).  
ADR: `decisions/ADR/ADR-017-workshop-bidirectional-units.md` (směr `D-044` je `Accepted`; technický zápisový a synchronizační kontrakt níže je od 2026-11-29 **`Accepted`** — `D-045`, po sérii WI-038..053; prahy a timeouty zůstávají návrh, nezměřeno. Dříve: `Proposed` do ověření implementačními tickety).  
Navazuje na čtecí baseline: `architecture/workshop/ZONIO-REALITY1-BASELINE.md` (`WI-028`, `WI-030`, `WI-032`, `WI-033`).

> **Pravidlo nezměřených hodnot (`AGENTS.md`):** Veškerá prahová čísla, timeouty, periody, velikosti front a limity navržené v tomto kontraktu jsou **`návrh, nezměřeno`**, dokud je neověří benchmark nebo integrační brána.

---

## 1. Architektonická hranice a rozdělení realit

| Vlastnost | Realita 1 — Zonio Lab (rozšířeno `D-044`) | Realita 2 — What If online / kampaň (`D-019`, `D-029`) |
| --- | --- | --- |
| **Modul v `ModuleSelection`** | Obsahuje `role: "zonio-observer"` (`data/workshop/modules.reality1.v0.json:16-18`) + budoucí zápisová role `zonio-unit-bridge` (**návrh**). | Bez `zonio-observer` (`data/workshop/modules.v0.json:1-16`); `/v0/zonio/*` vrací `404 zonio-observer-disabled` (`src/WhatIf.Workshop.Server/WorkshopServerHost.cs:514-521`). |
| **Autorita stavu a času** | Výhradně **Zonio sim** (`decisions/DECISION_LOG.md:73-74`; `D-043`, `D-044`). Simulace jednotek smějí používat zrychlení času (`D-029`). | Server **What If** 1:1 s reálným časem, bez manipulace času (`D-016`, `D-029`, `ADR-010:18`). |
| **Interakce z Unity Dílny** | Čtení telemetrie/běhů (`WI-032`) **+ obousměrné sestavování a propojování Zonio jednotek** (`D-044` bod 2). | Žádné napojení na Zonio sim; What If server se Reality 1 nedotýká (`D-043`, `WorkshopServerHost.cs:189-193`). |
| **Síťová hranice `WhatIf.Workshop.Server`** | Výhradně loopback `127.0.0.1` (`WorkshopServerHost.cs:233-234`), výchozí port `5280` (`WorkshopServerHost.cs:17`). | Stejné loopback omezení protokolu `v0` (`architecture/workshop/PROTOCOL-v0.md:9-10`). |

### Závazné principy autority (`D-044`, `D-043`)
1. **Zonio sim je jediný zdroj pravdy o existenci, konfiguraci a stavu FW jednotek.** Unity klient (`engine-unity/WhatIf`) nikdy nemluví přímo s `zonio_app` (`:4173`, `:5204`, `:3000`), MQTT brokerem ani `controllers.db`.
2. **Hra posílá idempotentní záměr a promítá potvrzený read-model.** Požadavek z Unity jde přes `WhatIf.Workshop.Server` (`POST /v0/zonio/...` s `idempotencyKey`), ten jej po validaci předá do `zonio_app` (`POST /ai/v1/control` na `:4173`) a výsledek vrací do Unity teprve po potvrzení v read-modelu (`GET /ai/v1/snapshot` + `GET /ai/v1/events`).
3. **Čtecí větev (`WI-030`, `WI-032`, `WI-033`) zůstává beze změny funkční.** Endpointy `GET /v0/zonio/state`, `/v0/zonio/series`, `/v0/zonio/runs`, `/viewer/` a WS zpráva `zonio-state` (`WorkshopServerHost.cs:512-566,214-220`) nesmějí být rozbity ani podmíněny zápisovým upstreamem. Pokud je upstream jen čtecí (`:4174` soak bridge nebo `:3000` `/api/ai-bridge/v1`), čtecí větev běží normálně a zápisová větev hlásí `capabilities.canAssemble = false`.

---

## 2. Ověřené povrchy `zonio_app` a identifikované mezery

### 2.1 Přehled existujících služeb a jejich schopností

| Služba / soubor v `D:/workspace/zonio_app` | Port / cesta | Co dnes umí pro sestavení / vazby / stav | Co vědomě odmítá / neumí |
| --- | --- | --- | --- |
| **FW Twin Lab** (`simulace/fw_twin_cpp/viz/server.mjs`, `ai-routes.mjs`) | `:4173` HTTP + WS `/ws` | `GET /ai/v1/{health,snapshot,events,summary,chain,runs}`, `GET /ai/v1/gate/pending`, `POST /ai/v1/control` (`fw.mount`, `fw.stop`, `fw.control`, `gate.selfconfig`, `gate.configcmd`, `gate.config`, `home.bind`, `home.links.sync`, `world.*`), `GET /api/families`, WS `/ws` (`mount`, `stop`, `close`, `link`, `unlink`) (`ai-routes.mjs:21-45,147-180,219-259,342-353`; `server.mjs:983,1136-1161`). | Neznámé akce `403` + `ai.control.rejected` (`ai-routes.mjs:198-200`). `link`/`unlink`/`fw.close` chybí v `ALLOWED_ACTIONS` HTTP `/ai/v1/control`. Chybí `idempotencyKey` deduplikace. |
| **Soak Read-Only Bridge** (`simulace/fw_twin_cpp/viz/soak/read-only-bridge.mjs`) | `:4174` HTTP | `GET /ai/v1/{health,snapshot,events,summary,chain,runs}` přes sdílený `bridge-read-api.mjs` (`read-only-bridge.mjs:30,39`). | Jakoukoli metodu mimo `GET` odmítá `405` (`read-only-bridge.mjs:35-38`). |
| **Hlavní Node.js app** (`vanilla_v1.11/src/server/blocks/09c-api-mounts.js`, `ai-bridge-routes.js`, `controllers-routes.js`) | `:3000` HTTPS | Autentizovaný read-only proxy `GET /api/ai-bridge/v1/{health,snapshot,events,summary,chain,runs}` (`09c-api-mounts.js:41-47`, `ai-bridge-routes.js:310-396`); autentizované `controllers.db` API `/api/controllers` (`controllers-routes.js:24-130`). | `/api/ai-bridge/v1/*` záměrně neexponuje `control`/`assert` (`09c-api-mounts.js:42-43`, `ai-bridge-routes.js:398-400`). |
| **Home Sim** (`simulace/home/server.js`, `api/home-sim-router.js`, `viz/home-bridge.mjs`) | `:5204` HTTP | CRUD plánu `/plan`, `/units` (`POST`/`PATCH`/`DELETE`), `/links` (`POST`/`PATCH`/`DELETE`), `/status`, `/catalog` (`home-sim-router.js:60-97`). `HomeBridge` v `:4173` mapuje 13 tříd FW na rodiny (`home-bridge.mjs:36-58`) a umí `home.bind` + `home.links.sync` (`home-bridge.mjs:413-519`). | `HomeBridge` proxy nemá operace pro `POST /units` / `DELETE /units/:id` (`home-bridge.mjs:161-168`). `smoke` a `flood` nemají nativní FW twin (`home-bridge.mjs:54-57`). |

### 2.2 Jak se dnes v Zonio sim jednotka zakládá a konfiguruje
1. **Katalog rodin (`server.mjs:87-138`):** Lab při startu načítá `viz/graph_*.json` (19 definic v `simulace/fw_twin_cpp/viz/`). Rodina `configgate` má `mode = "provisioning"` (`server.mjs:84,97`), ostatní `mode = "seeded"`. U `seeded` rodin detekuje `requiresAppConfigForNormalMode(graph.fwDir)` (`gate-provisioning.mjs:52-58`), zda firmware vyžaduje `hasAppConfig` (např. `grow_led` v4 bez app configu padá do Gate módu, `server.mjs:102-110`).
2. **Spuštění instance (`mountInstance`, `server.mjs:399-533`):**
   - Přidělí unikátní `globalNum`, `instanceId = "i" + globalNum` (`:403-404`), sandbox topic `base = "${ctx.prefix}/${familyId}/${n}"` (`:275-281`; délka max `63` bajtů UTF-8 kvůli `char[64]` v C++ harnessu, `:406-412`), `chipId = 0xB00000 + (globalNum % 0x0FFFFF)` (`:429,432`), port `gatePort = 8180 + (globalNum % 800)` (`:72,416`) a per-instance NVS soubor (`:413`).
   - **Tři větve mountu (`server.mjs:435-451`):**
     - `configgate` (`mode === 'provisioning'`): přidělí `apCtrlPort = 8380 + (globalNum % 800)` (`:77,437`) pro simulované AP `Zonio-Gate`. Následně vyžaduje `gate.selfconfig` (`server.mjs:746-783`), který do `POST /save` doplní `SIM_GATE_AES_KEY` (`gate-bridge.mjs:23`) a přihlašovací údaje brokeru ze serveru.
     - `provision === true` (jednotka vyžadující Gate provisioning, např. `grow_led` v4): spustí se s `--empty-nvs`, připojí se na `FWTWIN_WIFI_APS="Zonio-Gate:<apCtrlPort>"` posledního běžícího `configgate` (`:390-396,440-442`) a dostane syntetickou MAC `SIM_UNIT_MAC_PREFIX + hex(globalNum % 256)` (`SIM_UNIT_MAC_PREFIX = "AA:BB:CC:DD:EE:"`, `gate-bridge.mjs:24`, `server.mjs:443`).
     - `provision === false` (`seeded`): spustí se s `--seed` a předvyplněným `FWTWIN_SEED_BASE_TOPIC = base` + údaji brokeru (`:444-451`).
3. **Gate provisioning (`run-ai-gate-config-e2e.mjs:143-236`):**
   - `gateListener` (`gate-bridge.mjs:132-322`) poslouchá na `zonio/gate/discovery`, `zonio/gate/schema/+/+`, `zonio/gate/config/status`, filtruje zařízení přes `classifyGateDevice` (`:122-130`), rediguje tajné klíče ve schématu (`:67-104`) a plní `GET /ai/v1/gate/pending` (`ai-routes.mjs:350-353`).
   - Konfigurace probíhá buď nepřímo přes Gate MQTT příkazem `gate.configcmd` (`server.mjs:879-902`, vyžaduje `config.mqtt.base_topic` v sandboxu; u `grow_led` v4 také `sensor.temp_source_decrypt: "full"`, `run-ai-gate-config-e2e.mjs:210-220`), nebo přímým HTTP `gate.config` (`server.mjs:720-744`) proti `inst.gatePort`.
4. **Propojování jednotek a světa (`link-bridge.mjs`, `home-bridge.mjs`, `world-engine.mjs`):**
   - **Typ 1 — `link_bridge` (`link-bridge.mjs:104-246`, `home-bridge.mjs:64-66`):** Serverový MQTT relay šifrovaný `SHARED_AES_KEY` (`'ZONIOSIMTWINKEY!'`, `link-bridge.mjs:68`) a podepsaný peer HMAC-SHA256 (`encryptFwToFwHmac`, `:94-102`). Dnes podporuje pouze `trigger: 'presence'` -> `'presence' | 'position/set'` (`link-bridge.mjs:31-32`). Kontroluje `sim.assertSandboxPrefix` pro zdroj i cíl (`link-bridge.mjs:162-163`).
   - **Typ 2 — `source_topic` (`home-bridge.mjs:67-74,89-144`):** Cílový FW odebírá přímo sandboxový topic zdrojové jednotky podle svého konfiguračního klíče (`temp_source_topic`, `window_source_topic`, `air_source_topic`, `indoor_source_topic`, `room_source_topic`, `led_source_topic`, `feedin_source_topic`), zapsaného přes Gate (`gate.configcmd` / `gate.config`).
   - **Typ 3 — `home_binding` (`home-bridge.mjs:413-519`):** `home.bind(unitId, instanceId)` váže jednotku plánu `simulace/home` na běžící instanci twinu; `home.links.sync()` synchronizuje reléovatelné vazby přes `LinkBridge` a pro `source_topic` explicitně vrací `capability_<id>_requires_gate_provisioning_not_link_relay` (`home-bridge.mjs:234-236`).
   - **Typ 4 — `world_binding` (`world-config-loader.mjs:136-156`, `world-engine.mjs:188-250`):** Vazby `fw_output_to_world_device` a `world_zone_to_fw_sensor` jsou dnes definované staticky v JSON konfiguraci světa (`worlds/*.json`, např. `grow-tent-mvp.json:57-95`).
5. **Publikace stavu ven (`ai-routes.mjs:147-180`, `event-bus.mjs:40-92`, `server.mjs:661-681`):**
   - `GET /ai/v1/health` nese `mounted[]`, `world`, `home`, `broker`.
   - `GET /ai/v1/snapshot` nese `instances[]`, `world`, `worlds[]`, `gate: { connected, pending[] }`, `home`, `latestEvents[50]`.
   - `GET /ai/v1/events?since=<evt_NNNNNN>` vrací události z kruhového bufferu `bufferMax = 20000` (`event-bus.mjs:40`): `fw.mount`, `fw.exit`, `fw.gate.discovery`, `fw.gate.schema`, `fw.gate.configstatus`, `fw.gate`, `fw.control`, `mqtt.publish`, `bridge.link.activity`, `bridge.home.bind`, `bridge.home.links.synced`, `ai.control`, `ai.control.rejected`.

### 2.3 Identifikované mezery v `zonio_app` pro plnou obousměrnost
1. **HTTP ovládání `LinkBridge`:** `link` a `unlink` jsou dnes jen v WS handleru (`server.mjs:1150-1161`), nikoli v `ai-routes.mjs` `ALLOWED_ACTIONS` (`ai-routes.mjs:21-45`). Obdobně `fw.close` (`closeInstance`, `server.mjs:542-550`) je jen na `/ws`.
2. **Omezená množina triggerů `LinkBridge`:** `SUPPORTED_TRIGGERS` obsahuje jen `presence` a `SUPPORTED_TARGET_SUFFIXES` jen `presence`, `position/set` (`link-bridge.mjs:31-32`).
3. **Chybějící `/ai/v1/families`:** Seznam rodin s `mode` a `requiresGateProvisioning` je na `GET /api/families` (`server.mjs:983`), nikoli pod `/ai/v1/*`.
4. **Absence `idempotencyKey` v `zonio_app`:** `POST /ai/v1/control` neukládá klíče požadavků; idempotenci musí v 1. etapě garantovat `WhatIf.Workshop.Server`.
5. **Vazba na `defaultSession`:** `ai-routes.mjs` je napojen jen na `defaultSession` (`server.mjs:603-609`); přepínání pojmenovaných sessions (`session-registry.mjs:64-151`) je zatím jen v `/api/sessions`.

---

## 3. Kanonický datový model jednotky, slotu a vazby (návrh, nezměřeno)

Všechna DTO navazují na konvenci `ProtocolModels.cs:11-38` a `ZonioModels.cs:9-95`: `[Serializable] public sealed class`, veřejná camelCase pole, kořenový `"protocol": "v0"`, plná kompatibilita se `System.Text.Json` (`IncludeFields = true`) i Unity `JsonUtility` (žádné slovníky v JSON DTO, místo nich pole).

### 3.1 Umístění v Dílně (`WhatIf.Workshop`) vs. identita v Zonio sim
- Zonio sim nezná 3D geometrii budovy (`BuildingDef`, `FloorDef`, `SlotDef` v `src/WhatIf.Workshop/BuildingModel.cs:96-184`).
- Proto existuje oddělené **mapování umístění (`ZonioUnitPlacement`)**, které drží `WhatIf.Workshop.Server` perzistentně v `<state-dir>/zonio-units.v0.json` (atomický zápis `tmp + Flush(flushToDisk: true) + File.Move` po vzoru `WorkshopStateStore.cs:105-137`):
  - Jednotky vzniklé z Unity nesou zadané umístění `(buildingId, floorIndex, slotId, x, y, z, yawDeg)`.
  - Jednotky vzniklé přímo v Zonio sim bez předchozího záznamu z Unity (Směr A) dostanou deterministicky přidělené výchozí umístění v Reality 1 (např. volný slot na patře `0` u `ZonioDesk3D` / `DeskPosition = (67.8, 0, 48.8)` z `ZonioDesk3D.cs:22`, nebo určená Reality-1 zóna patra `0`), dokud je hráč v Dílně nepřesune.

### 3.2 DTO schémata (`ZonioUnitDescriptor`, `ZonioUnitLinkDef`, `ZonioUnitFamilyDef`)

- **`ZonioUnitPlacement`:**
  - `buildingId` (`string`), `floorIndex` (`int`), `slotId` (`string`, odkaz na `SlotDef.id` z `BuildingModel.cs:178` nebo `"lab-desk-auto"`), `x`, `y`, `z` (`double`, souřadnice budovy dle `BuildingModel.cs:28`), `yawDeg` (`double`).
- **`ZonioUnitDescriptor`:**
  - `unitId` (`string` — stabilní ID v Dílně; pro sim-first jednotky `"sim:" + simInstanceId`, pro Unity-first jednotky UUID/`"u_..."` navázané na `simInstanceId` po mountu)
  - `simInstanceId` (`string`, např. `"i1"` z `server.mjs:404`)
  - `sessionId` (`string`, výchozí `"default"` z `session-registry.mjs:23`)
  - `family` (`string`, např. `"grow_led"`, `"configgate"`, `"radar"`, `"light"`, `"weather"`)
  - `displayLabel` (`string`, např. `"grow_led:1"`)
  - `provisionMode` (`string`: `"seeded" | "provisioning" | "gate"`)
  - `lifecycleState` (`string`: `"provisioning" | "online" | "fault" | "removed"`)
  - `baseTopic` (`string`, vždy pod `zonio/sim/...`)
  - `mac` (`string`, prázdné nebo `AA:BB:CC:DD:EE:...` z `server.mjs:443`)
  - `gatePort` (`int`, z `server.mjs:416`), `apCtrlPort` (`int`, z `server.mjs:437`)
  - `homeUnitId` (`string`, prázdné nebo ID z `HomeBridge.bindings`)
  - `schemaError` (`string`, z `gate-bridge.mjs:179`, např. v7 `2048 B` truncation)
  - `origin` (`string`: `"sim" | "unity"`)
  - `idempotencyKey` (`string`, neprázdné u jednotek založených Směrem B)
  - `placement` (`ZonioUnitPlacement`)
  - `updatedUtc` (`string`, ISO-8601 UTC)
- **`ZonioUnitLinkDef`:**
  - `linkId` (`string`), `kind` (`string`: `"link_bridge" | "source_topic" | "home_binding" | "world_binding"`)
  - `sourceUnitId` (`string`), `targetUnitId` (`string`)
  - `trigger` (`string`), `targetSuffix` (`string`), `configKey` (`string`)
  - `state` (`string`: `"active" | "pending_provisioning" | "unsupported" | "stale" | "removed"`)
  - `reason` (`string`, např. důvod z `HomeBridge.coverageReason`, `home-bridge.mjs:203-243`)
- **`ZonioUnitFamilyDef`:**
  - `id`, `label`, `mode` (`"seeded" | "provisioning"`), `requiresGateProvisioning` (`bool`), `defaultSlotKinds` (`string[]`), `supportedTriggers` (`string[]`).
- **`ZonioCapabilities`:**
  - `canAssemble` (`bool` — `true` jen při spojení s `:4173` a v Realitě 1), `canLinkHttp` (`bool`), `canLinkHome` (`bool`), `upstreamKind` (`"viz-lab" | "soak-readonly" | "app-readonly" | "offline"`), `rejectReason` (`string`).

### 3.3 Životní cyklus jednotky (`lifecycleState`)

| Stav | Zdrojová podmínka v Zonio sim | Vizualizace v Unity Dílně |
| --- | --- | --- |
| `provisioning` | `inst.provision == true && !inst.exited`, `configStatus.status != "success"` a zatím bez `mqtt.publish` pod `inst.base`; nebo `configgate` před `gate.selfconfig` (`server.mjs:435-443,746-783`). | Průsvitná/montážní obálka + oranžový indikátor (čeká na Gate/konfiguraci). |
| `online` | `!inst.exited` a buď `provision == false` (`seeded`), nebo `configStatus.status == "success"` / pozorovaný `mqtt.publish` pod `inst.base` (`run-ai-gate-config-e2e.mjs:230-236`). | Plný model jednotky ve slotu + stavová LED / telemetrie (rozšíření `ZonioDesk3D.cs`). |
| `fault` | `fw.exit` s `code != 0`, `inst.exited && exitCode != 0`, `gate.pending[].schemaError` (`gate-bridge.mjs:179`), `ai.control.rejected`, nebo `sampleQuality == "fault"`. | Červený poruchový indikátor + text důvodu v detailu slotu / HUD. |
| `removed` | `fw.stop` / `fw.close` / `fw.exit` s `code == 0` nebo zmizení `instanceId` ze `snapshot.instances[]` při zachovaném `runId`. | Odstranění 3D modelu ze slotu a uvolnění slotu pro další stavbu. |

---

## 4. Směr A: `sim -> Unity` (synchronizace a obnova)

### 4.1 Zjišťování změn na straně `WhatIf.Workshop.Server`
`ZonioUnitRegistry` (napojený na stejný poll/event cyklus jako `ZonioReadObserver.cs:246-458`) při každém cyklu (výchozí perioda `1000 ms` dle `ZonioObserverOptions.DefaultPollIntervalMs` v `ZonioReadObserver.cs:26` — **`návrh, nezměřeno`**):
1. Čte `GET /ai/v1/snapshot` (pole `instances[]`, `gate.pending[]`, `home`, `world`), `GET /ai/v1/events?since=<lastEventId>` a při `NEW_RUN` / prvním připojení také `GET /api/families` (`server.mjs:983`).
2. Aplikuje události `fw.mount`, `fw.exit`, `fw.gate.discovery`, `fw.gate.schema`, `fw.gate.configstatus`, `fw.gate`, `mqtt.publish`, `bridge.home.bind`, `bridge.home.links.synced`, `ai.control`, `ai.control.rejected` na aktuální tabulku `units[]` a `links[]`.
3. Při jakékoli změně v `units[]` nebo `links[]` inkrementuje `catalogRevision` (monotónní `long` v rámci `runId`), přepočítá deltu a přes `WorkshopEventHub` odešle rámec na `WS /v0/events`.

### 4.2 WebSocket delta a plný re-sync přes HTTP
- **WS `zonio-units-delta` na `/v0/events` (rozšíření `WorkshopEventHub.cs:87-91`, throttle návrh max `4 Hz` / `250 ms` jako u `zonio-state` v `WorkshopServerHost.cs:205` — `návrh, nezměřeno`):**
  ```json
  {
    "protocol": "v0",
    "type": "zonio-units-delta",
    "runId": "run_20261127_130000_default",
    "catalogRevision": 42,
    "resetRequired": false,
    "upsertedUnits": [ ],
    "removedUnitIds": [ ],
    "upsertedLinks": [ ],
    "removedLinkIds": [ ]
  }
  ```
- **WS `zonio-request-status` na `/v0/events`:** Oznamuje přechody asynchronních zápisových požadavků Směru B (`accepted | pending | confirmed | rejected`).
- **HTTP `GET /v0/zonio/units` (`ZonioUnitsResponse`):** Vrací kompletní autoritativní stav `{ protocol: "v0", runId, catalogRevision, capabilities, families, units, links }` (v Realitě 2 vrací `404 zonio-observer-disabled`, shodně s `WorkshopServerHost.cs:514-521`).
- **Povinný plný re-sync (`CURSOR_EVICTED` / `NEW_RUN` / reconnect):**
  - Nastane-li v `ZonioReadObserver` stav `CURSOR_EVICTED` nebo `NEW_RUN` (`ZonioReadObserver.cs:280-411`), server nastaví `resetRequired = true`, vynuluje/přestaví `units[]` ze `snapshot` a pošle `zonio-units-delta` s `resetRequired: true`.
  - Jakmile Unity klient (`WorkshopClient.cs:115-140`, `ZonioWorkshopClient.cs:58-70`) obdrží `resetRequired: true`, zaznamená změnu `runId`, mezeru `catalogRevision != lastRevision + 1`, nebo se WebSocket znovu připojí po výpadku, zahodí lokální delta mezipaměť a stáhne čerstvý `GET /v0/zonio/units` (+ `GET /v0/zonio/state` a `GET /v0/zonio/series`).
- **Kreslení po patrech (`FloorBuilder.cs:77-80`):** Unity udržuje celý seznam `units[]` v paměti (`ZonioWorkshopClient`), ale 3D objekty a spoje vytváří **pouze pro jednotky patřící na aktuálně zobrazené patro** (`unit.placement.floorIndex == Boot.CurrentIndex`). Při přepnutí patra výtahem se staré patro zničí (`WorkshopBootstrap.cs:148-153`) a `ZonioUnitAssembler` postaví jednotky nového patra.

---

## 5. Směr B: `Unity -> sim` (stavba a zapojení ze hry do Zonio sim)

### 5.1 Proxy endpointy v `WhatIf.Workshop.Server` (`127.0.0.1:5280`)

| Endpoint | Účel | HTTP kódy |
| --- | --- | --- |
| `POST /v0/zonio/units` | Sestavit / mountnout (a volitelně provisionovat) novou jednotku v Zonio sim a přiřadit jí slot v Dílně. | `202` (nový/pending), `200` (idempotentní replay potvrzeného), `400`/`403`/`404`/`409`/`422`/`501` |
| `POST /v0/zonio/units/{unitId}/remove` | Zastavit (`fw.stop`) a odebrat jednotku ze slotu (odpojí související vazby). | `202` / `200` / `400` / `404` / `409` / `501` |
| `POST /v0/zonio/links` | Vytvořit nebo odebrat vazbu mezi dvěma jednotkami (`link_bridge` / `source_topic` / `home_binding`). | `202` / `200` / `400` / `403` / `409` / `422` / `501` |
| `GET /v0/zonio/requests/{requestId}` | Dotaz na aktuální stav požadavku (`accepted\|pending\|confirmed\|rejected`). | `200` / `404` |

*(Pozn.: Endpoint pro odebrání používá `POST .../remove` s JSON tělem kvůli jednotné podpoře `idempotencyKey` v `UnityWebRequest` + `JsonUtility`, stejně jako `POST /v0/elevator/request` v `WorkshopBootstrap.cs:183`.)*

### 5.2 Schéma požadavku a odpovědi (`návrh, nezměřeno`)

**Požadavek `ZonioCreateUnitRequest` (`POST /v0/zonio/units`):**
```json
{
  "idempotencyKey": "unity-f0-slot12-0001",
  "expectedRunId": "run_20261127_130000_default",
  "family": "grow_led",
  "provision": true,
  "autoGateConfig": true,
  "placement": {
    "buildingId": "building.skyscraper.v0",
    "floorIndex": 0,
    "slotId": "slot-12",
    "x": 74.0,
    "y": 0.0,
    "z": 48.8,
    "yawDeg": 0.0
  },
  "config": {
    "mqtt": {
      "base_topic": "zonio/sim/fw_twin/workshop/f0_slot12_1"
    },
    "sensor": {
      "temp_source_decrypt": "full"
    }
  }
}
```

**Odpověď `ZonioAssemblyRequestResponse`:**
```json
{
  "protocol": "v0",
  "requestId": "req_01J...",
  "idempotencyKey": "unity-f0-slot12-0001",
  "runId": "run_20261127_130000_default",
  "operation": "create-unit",
  "status": "accepted",
  "unitId": "u_01J...",
  "simInstanceId": "",
  "errorCode": "",
  "message": "",
  "createdUtc": "2026-11-27T13:15:00.0000000Z",
  "updatedUtc": "2026-11-27T13:15:00.0000000Z"
}
```

### 5.3 Mapování kroků na existující API `zonio_app` (`POST /ai/v1/control`)
1. **Validace v `WhatIf.Workshop.Server` (před jakýmkoli voláním `zonio_app`):**
   - Reality 1 povolena (`zonioObserver != null` a `capabilities.canAssemble == true`, tj. upstream není `:4174` soak bridge ani read-only `:3000`).
   - Validní `idempotencyKey` (`^[A-Za-z0-9_.:-]{1,128}$` — `návrh, nezměřeno`), shoda `expectedRunId` (je-li uveden) s `currentRunId`.
   - `placement`: existující `buildingId`, platný `floorIndex`, neprázdný `slotId`, bez kolize s obsazeným slotem v `zonio-units.v0.json`.
   - `family` existuje v katalogu `/api/families`; pokud `requiresGateProvisioning == true` (`gate-provisioning.mjs:52-58`), server automaticky vynutí `provision = true` (aby např. `grow_led` v4 neskončil v tiché restartovací smyčce Gate, `server.mjs:103-105`).
   - `config.mqtt.base_topic` (je-li uveden): délka <= `63` bajtů UTF-8 (`server.mjs:410-412`), musí projít lokální kontrolou prefixu `zonio/sim/` shodnou s `assertSandboxPrefix` (`virtual-house-mqtt-sim.js:84-91`).
   - Jakákoli zadaná MAC musí začínat `SIM_UNIT_MAC_PREFIX` (`"AA:BB:CC:DD:EE:"`, `gate-bridge.mjs:24`); jinak okamžité `403`.
2. **Stav `accepted` -> `pending` -> spuštění v Zonio sim:**
   - Server zapíše požadavek do `<state-dir>/zonio-assembly-requests.v0.json` se stavem `accepted` a vrátí klientovi `202 Accepted`.
   - Na pozadí (orchestrační smyčka v `ZonioControlClient`) přepne stav na `pending`:
     - Pokud `provision == true` a v `snapshot.instances[]` neběží žádný `configgate` (`!exited`), zavolá nejprve `POST /ai/v1/control` `{ action: "fw.mount", family: "configgate" }` a `gate.selfconfig` (`ai-routes.mjs:219,229-233`, `run-ai-gate-config-e2e.mjs:144-160`).
     - Zavolá `POST /ai/v1/control` `{ action: "fw.mount", family, provision }` (`ai-routes.mjs:219`). Získá `simInstanceId` (např. `"i3"`).
     - U `seeded` (`provision == false`): čeká na potvrzení `simInstanceId` v `GET /ai/v1/snapshot` (`instances[]`) -> `confirmed`.
     - U `provision == true` s `autoGateConfig == true`: čeká přes `GET /ai/v1/gate/pending` na objevení jednotky se syntetickou MAC `AA:BB:CC:DD:EE:...` a schématem (`run-ai-gate-config-e2e.mjs:176-193`), poté odešle `POST /ai/v1/control` `{ action: "gate.configcmd", mac, config }` (`ai-routes.mjs:234-235`, `server.mjs:879-902`) s generovaným nebo validovaným sandboxovým `base_topic` a čeká na `configStatus.status === "success"` nebo `mqtt.publish` na cílovém topicu (`run-ai-gate-config-e2e.mjs:225-236`, timeout např. `45 s` — **`návrh, nezměřeno`**).
3. **Potvrzení (`confirmed`) nebo zamítnutí (`rejected`):**
   - Při úspěchu uloží mapování `(unitId <-> simInstanceId, placement)` do `zonio-units.v0.json`, aktualizuje `zonio-assembly-requests.v0.json` na `confirmed` a rozešle `zonio-request-status` + `zonio-units-delta` přes `WS /v0/events`.
   - Při odmítnutí (`403` / `ai.control.rejected`, timeout, `fw.exit` během startu) nastaví `rejected` s konkrétním `errorCode` a `message`, uvolní rezervovaný slot a rozešle `zonio-request-status`.

### 5.4 Idempotence, rekonexe a ochrana při kill/restartu (`návrh, nezměřeno`)
1. **Deduplikace podle `idempotencyKey` + SHA-256 kanonického těla požadavku:**
   - Opakované doručení stejného `idempotencyKey` se shodným hashem vrací uložený `ZonioAssemblyRequestResponse` bez nového volání `POST /ai/v1/control` (žádná druhá instance twinu).
   - Stejný `idempotencyKey` s odlišným hashem těla vrací `409 Conflict` (`idempotency-key-mismatch`).
2. **Rekonexe Unity klienta:** Unity si před odesláním vygeneruje stabilní `idempotencyKey` pro daný uživatelský záměr; při výpadku HTTP/WS spojení smí opakovat stejný `POST` nebo se doptat přes `GET /v0/zonio/requests/{requestId}` + `GET /v0/zonio/units`. Po `NEW_RUN` musí Unity nejprve provést re-sync (`GET /v0/zonio/units`) a staré nedokončené požadavky s původním `runId` neopakovat.
3. **Kill/restart `WhatIf.Workshop.Server`:**
   - Při startu server načte `zonio-assembly-requests.v0.json` a `zonio-units.v0.json`.
   - Záznamy ve stavu `accepted` nebo `pending` se porovnají s prvním `GET /ai/v1/snapshot`:
     - Pokud `simInstanceId` v aktuálním `runId` běží (a je v očekávaném stavu), přejde záznam na `confirmed`.
     - Pokud `runId` se změnil nebo `simInstanceId` v `zonio_app` neexistuje, záznam přejde na `rejected` (`errorCode: "server-restarted-before-confirm"`). Server **nikdy** po restartu potichu nevysílá opožděný `fw.mount`.

---

## 6. Bezpečnostní pojistky a explicitní seznam odmítaných operací

Všechny stráže z `D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:19-25` a `simulace/fw_twin_cpp/viz/server.mjs:785-902` zůstávají nedotčené; `WhatIf.Workshop.Server` je navíc vynucuje ještě před odesláním do `zonio_app`:

| Odmítaná operace | Kde je zablokována | Výsledná reakce / kód |
| --- | --- | --- |
| **Produkční hardware (`gate.configcmd.real`, reálná MAC mimo `AA:BB:CC:DD:EE:`, hlavička `x-fwtwin-hw-token`)** | `WhatIf.Workshop.Server` (požadavek odmítnut a nikdy nepředán) + `server.mjs:645,827-877` + `gate-bridge.mjs:122-130` | `403 real-hardware-forbidden` (`agent-capabilities.v1.json:22`: reálný HW vyžaduje 5 explicitních bran mimo Workshop). |
| **Obchvat sandbox prefixu (`base_topic` mimo `zonio/sim/...`)** | `WhatIf.Workshop.Server` předvalidace + `server.mjs:725,887` (`sim.assertSandboxPrefix`, `virtual-house-mqtt-sim.js:84-91`) + `link-bridge.mjs:162-163` | `403 sandbox-prefix-required` (a na straně labu `403` + `ai.control.rejected`, `ai-routes.mjs:271`). |
| **Přepis labových přihlašovacích údajů / AES klíčů** | `server.mjs:890-894` (`gateConfigCmdCall` vždy vynutí labové `wifi`/`mqtt`/`SHARED_AES_KEY`) + `gate-bridge.mjs:67-104` (redakce tajemství) | Tajné údaje se z Unity ani z `/v0/zonio/*` nikdy neodesílají ani nelogují. |
| **Zápis do `controllers.db` (`POST /api/controllers`)** | `agent-capabilities.v1.json:12,22` (`gate.configcmd` do `controllers.db` nezapisuje); `controllers-routes.js:71` vyžaduje autentizaci na `:3000` | Workshop Server `controllers.db` vůbec neotevírá ani nevolá. |
| **Zápis nebo stavba jednotek v Realitě 2** | `WorkshopServerHost.cs:189-193,514-521` (`modules.v0.json` bez `zonio-observer`) | `404 zonio-observer-disabled` (žádné spojení do `zonio_app`). |
| **Zápis proti read-only upstreamu (`:4174` soak / `:3000` proxy)** | `WhatIf.Workshop.Server` detekce režimu + `read-only-bridge.mjs:35-38` (`405`) + `09c-api-mounts.js:41-44` (`404`) | `501 write-upstream-readonly` (`capabilities.canAssemble = false`). |
| **Ne-allowlistované akce nebo zásah do interního stavu FW** | `ai-routes.mjs:9-12,21-45,198-200` (`ALLOWED_ACTIONS`) | `403` + `ai.control.rejected`. |
| **Síťový poslech mimo loopback `127.0.0.1`** | `WorkshopServerHost.cs:233-234` (`IPAddress.Loopback`), `PROTOCOL-v0.md:9` | Server neposlouchá na `0.0.0.0` ani externím rozhraní. |

---

## 7. Rozpad navazujících implementačních ticketů (doporučené pořadí)

### Krok 1 — Malé rozšíření labu `zonio_app` (repo `D:/workspace/zonio_app`, volitelné před/souběžně s krokem 2)
- **Cíl:** Doplnit do `POST /ai/v1/control` (`ALLOWED_ACTIONS` v `ai-routes.mjs:21-45`) akce `link.create`, `link.remove` a `fw.close` (se zachováním `assertSandboxPrefix`), vystavit `/ai/v1/families` (alias na `familiesList()` včetně `requiresGateProvisioning`) a volitelně logovat `idempotencyKey` do `ai.control` události.
- **Poznámka:** Základní Směr B (`fw.mount` + `gate.selfconfig` + `gate.configcmd` + `fw.stop` + `home.bind` + `home.links.sync`) lze proti dnešnímu `viz/server.mjs` implementovat již nyní; rozšíření `zonio_app` odemkne přímé HTTP `LinkBridge` vazby mimo `HomeBridge` a další triggery v `link-bridge.mjs:31-32`.
- **Navrhovaný write scope (`zonio_app`):** `simulace/fw_twin_cpp/viz/ai-routes.mjs`, `simulace/fw_twin_cpp/viz/server.mjs`, `simulace/fw_twin_cpp/viz/link-bridge.mjs`, `simulace/fw_twin_cpp/viz/test/*`.

### Krok 2 — `WhatIf.Workshop.Server` zápisový a synchronizační klient + testy (repo `what_if`)
- **Cíl:**
  1. Rozšířit `IZonioObserver` / přidat modulovou roli `zonio-unit-bridge` (aktivní jen v `data/workshop/modules.reality1.v0.json`, v Realitě 2 deaktivováno -> `404`).
  2. Implementovat `ZonioUnitRegistry` (rekonstrukce `units[]` + `links[]` ze `snapshot` + `events`, `catalogRevision`, `WS /v0/events` `zonio-units-delta` + `zonio-request-status`, `GET /v0/zonio/units`).
  3. Implementovat `ZonioControlClient` + `ZonioRequestStore` (`POST /v0/zonio/units`, `POST /v0/zonio/units/{id}/remove`, `POST /v0/zonio/links`, `GET /v0/zonio/requests/{id}`, atomická perzistence `zonio-assembly-requests.v0.json` a `zonio-units.v0.json`, `idempotencyKey`, kill/restart recovery, všechny sim-only pojistky).
  4. Rozšířit `tests/WhatIf.Workshop.Server.Tests` o mock `zonio_app` testy (oba směry, `CURSOR_EVICTED`, `NEW_RUN`, idempotentní replay, `409` mismatch, `403` real-hardware/non-sandbox odmítnutí, `404` v Realitě 2, `501` na read-only `:4174`).
- **Navrhovaný write scope (`what_if`):** `src/WhatIf.Workshop.Server/ProtocolModels.cs`, `src/WhatIf.Workshop.Server/ZonioReadObserver.cs`, `src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs`, `src/WhatIf.Workshop.Server/ZonioControlClient.cs`, `src/WhatIf.Workshop.Server/ZonioRequestStore.cs`, `src/WhatIf.Workshop.Server/WorkshopServerHost.cs`, `src/WhatIf.Workshop.Server/WorkshopEventHub.cs`, `data/workshop/modules.reality1.v0.json`, `architecture/workshop/PROTOCOL-v0.md`, `tests/WhatIf.Workshop.Server.Tests/*`.
- *(Pozn.: `src/WhatIf.Workshop/**` lze nechat beze změny, pokud zůstanou DTO zrcadlené v `ProtocolModels.cs` + `ZonioModels.cs` jako u `WI-030`/`WI-032`, což neporuší kompatibilitu `WhatIf.Workshop.dll` v `race_game`.)*

### Krok 3 — Unity Dílna (`engine-unity/WhatIf`) obousměrné sestavování jednotek + vizuální/výkonové testy (repo `what_if`)
- **Cíl:**
  1. Rozšířit `ZonioModels.cs` a `WorkshopClient.cs` (`zonio-units-delta`, `zonio-request-status`, `POST /v0/zonio/*`).
  2. Přidat `ZonioUnitAssembler.cs` (vykreslování jednotek a spojů na aktuálním patře podle `SlotDef` / `ZonioUnitPlacement`, vizualizace `provisioning|online|fault|removed`, re-sync při `NEW_RUN` / `resetRequired`).
  3. Přidat interaktivní stavbu/zapojování jednotek z Unity (`ZonioBuildPanel.cs` — výběr rodiny z `/v0/zonio/units`, výběr slotu na patře, volání `POST /v0/zonio/units` s `idempotencyKey`, propojení dvou jednotek, odebrání jednotky) bez blokování hlavního vlákna.
  4. Ověřit přes `tools/whatif-workshop/mock-zonio-upstream.mjs` + rozšířenou automatizaci (`WorkshopAutomation.cs` / `measure-reality1*.ps1`): `sim -> Unity`, `Unity -> sim`, reconnect/restart idempotence a 1080p P95 frame-time regrese vůči `WI-032`.
- **Navrhovaný write scope (`what_if`):** `engine-unity/WhatIf/Assets/Scripts/Workshop/*`, `tools/whatif-workshop/mock-zonio-upstream.mjs`, `tools/whatif-workshop/measure-reality1*.ps1`.

---

## 8. Ověřené citace zdrojů

- **Rozhodnutí a baseline v `what_if`:**
  - `decisions/DECISION_LOG.md:49,59,68,73-74` (`D-019`, `D-029`, `D-038`, `D-043`, `D-044`)
  - `decisions/USER_DECISIONS.md:7,11-13,220-225,282-295`
  - `architecture/workshop/ZONIO-REALITY1-BASELINE.md:1-95`
  - `architecture/workshop/PROTOCOL-v0.md:9-281`
- **Kód `what_if` (Dílna a Realita 1):**
  - `src/WhatIf.Workshop/BuildingModel.cs:19-24,96-184`
  - `src/WhatIf.Workshop/Modules.cs:9-14,34-98,166-306`
  - `src/WhatIf.Workshop.Server/ProtocolModels.cs:6-38,144-255`
  - `src/WhatIf.Workshop.Server/WorkshopServerHost.cs:17,37-46,130-154,189-258,512-566`
  - `src/WhatIf.Workshop.Server/WorkshopEventHub.cs:81-91`
  - `src/WhatIf.Workshop.Server/WorkshopStateStore.cs:105-137`
  - `src/WhatIf.Workshop.Server/ZonioReadObserver.cs:20-47,246-458`
  - `data/workshop/building.skyscraper.v0.json:124-189`, `data/workshop/modules.v0.json:1-16`, `data/workshop/modules.reality1.v0.json:1-20`
  - `engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopClient.cs:17-63,108-192`
  - `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioWorkshopClient.cs:14-144`
  - `engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioDesk3D.cs:22,36-129`
  - `engine-unity/WhatIf/Assets/Scripts/Workshop/FloorBuilder.cs:77-88`
  - `engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopBootstrap.cs:117,148-153,183`
- **Kód a schopnosti v `D:/workspace/zonio_app`:**
  - `D:/workspace/zonio_app/tools/knowledge/agent-capabilities.v1.json:9-25`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs:70-84,87-138,196-201,275-281,372-550,603-646,661-681,720-902,936-983,1035-1165,1200-1206`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/ai-routes.mjs:21-45,146-281,328-382`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/gate-bridge.mjs:23-24,67-130,132-322`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/gate-provisioning.mjs:52-58`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/session-registry.mjs:23-33,64-168`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/link-bridge.mjs:31-32,68,94-102,104-246`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/home-bridge.mjs:36-168,203-243,260-574`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/event-bus.mjs:40-92`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/bridge-read-api.mjs:79-100,144-202`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server-real-hw-policy.mjs:29-58`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/world/world-config-loader.mjs:13-20,45-169`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/world/world-engine.mjs:174-250,479-511`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/run-ai-gate-config-e2e.mjs:143-236`
  - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/soak/read-only-bridge.mjs:16-56`
  - `D:/workspace/zonio_app/tools/sim/virtual-house-mqtt-sim.js:16,80-91`
  - `D:/workspace/zonio_app/vanilla_v1.11/src/server/blocks/09c-api-mounts.js:41-47,69`
  - `D:/workspace/zonio_app/vanilla_v1.11/src/server/ai-bridge-routes.js:155-231,297-403`
  - `D:/workspace/zonio_app/vanilla_v1.11/src/server/controllers-routes.js:17-130`
  - `D:/workspace/zonio_app/simulace/home/server.js:21-40`, `D:/workspace/zonio_app/simulace/home/api/home-sim-router.js:60-97`
