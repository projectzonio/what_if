# Reality 1 — Živý E2E kouřový test (Unity Dílna ↔ `WhatIf.Workshop.Server` ↔ `viz/server.mjs`)

Protokol živého E2E běhu všech tří vrstev Reality 1 v lokálním sandboxu bez zásahu do `D:/workspace/zonio_app` (`WI-044`, opravy v `WI-046`).

## Sestava a prostředí

- **`what_if` worktree base commit:** `a9213ba` (`D:/workspace/what_if-worktrees/claude-WI-046`)
- **`zonio_app/simulace` commit:** `c68dee6` (`D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs`)
- **Unity player:** `artifacts/wi015/build/WhatIfWorkshop.exe` (sestaven přes `tools/whatif-workshop/build-client.ps1`, exit `0`)
- **Server profil:** `WhatIf.Workshop.Server` s `data/workshop/modules.reality1.v0.json` a `--zonio-upstream-prefix /ai/v1`
- **Porty a sandbox:**
  - `viz/server.mjs`: `http://127.0.0.1:4175` (`PORT=4175`, sandbox prefix `zonio/sim/fw_twin/...`, lokální MQTT `MQTT_BROKER_URL=127.0.0.1`, `MQTT_BROKER_PORT=1883`)
  - `WhatIf.Workshop.Server`: `http://127.0.0.1:5287`
- **Detekované rodiny (`GET /ai/v1/families`, celkem 19):** `ambient_light`, `blind`, `boiler_s2`, `configgate`, `contact_c3`, `greenhouse_vent_c6`, `grow_led`, `grow_led_v3`, `hatchery_c6`, `heatpump_aa`, `hrv_s3`, `hvac_s2`, `light`, `pwm_tester_s2`, `radar`, `simple_button`, `solax_bridge`, `weather`, `weather_c3` (`artifacts/wi044/live-e2e-summary.json`).
- **Reprodukovatelný příkaz:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File tools/zonio-lab/test-reality1-live.ps1
  ```

## Naměřené kroky (`artifacts/wi044/live-e2e-summary.json`, `overallOk: true`)

| Krok | Cesta / akce | HTTP / Exit | Čas | Výsledek / poznámka |
| --- | --- | --- | --- | --- |
| 1. Start `viz/server.mjs` | `GET /ai/v1/health`, `/ai/v1/families` | HTTP `200` | `343.7 ms` | `ok=true`, `19` rodin |
| 2. Start `WhatIf.Workshop.Server` | `GET /v0/zonio/units` | HTTP `200` | `856.8 ms` | `upstreamKind="viz-lab"`, `canAssemble=true`, `canLinkHttp=true`, `canLinkHome=true` |
| 3. Směr A (`sim -> Unity`): mount `weather` | `POST /ai/v1/control` (`fw.mount`, `provision=false`) | HTTP `200` | `915.5 ms` do `/v0/zonio/units` | Instance `i1` viditelná v registru serveru |
| 4. Směr A: Unity `--workshop-reality1-test` | `WhatIfWorkshop.exe --workshop-reality1-test` | Exit `0` | `6714.7 ms` | `enabled=true`, `unitsCount=1`, `unitVisualCount=1`, `seriesCount=61`, `lastDisplayLatencyMs=1.452 ms` |
| 5. Směr B (`Unity -> sim`): `--workshop-reality1-assembly` | `WhatIfWorkshop.exe --workshop-reality1-assembly` (`grow_led`, `provision=true`, `link_bridge`, `remove`) | Exit `0` (`ok=true`) | `15880.6 ms` | `initialUnits=1`, `afterCreateUnits=4`, `visualsAfterCreate=4`, `createStatus="confirmed"` (`u_b560567f00ab`), `linkStatus="confirmed"`, `removeStatus="confirmed"` |
| 6. API `create-unit` (`weather`, `provision=false`) | `POST /v0/zonio/units` (`building.skyscraper.v0`, floor `0`, `f0-s2`) | HTTP `202` -> `confirmed` | `135.8 ms` | Vytvořena jednotka `u_a343ed0fd162` (`simInstanceId="i4"`) |
| 7. API `idempotencyKey` replay | Opakovaný `POST /v0/zonio/units` se stejným klíčem a payloadem | HTTP `200` | — | `idempotencySameRequestId=true` |
| 8. Přímý `link.create` + `link.remove` na `viz` | `POST /ai/v1/control` (`link.create` `i1 -> i4`, pak `link.remove`) | HTTP `200` / `200` | — | Vytvořen `link2` (`zonio/sim/fw_twin/weather/1/presence` -> `.../weather/2/presence`) a čistě odstraněn |
| 9. Server `POST /v0/zonio/links` (`link_bridge`) | `POST /v0/zonio/links` (`kind="link_bridge"`, `sim:i1 -> u_a343ed0fd162`) | HTTP `202` -> `confirmed` | — | `serverLinkBridgeHttpStatus=202`, `serverLinkBridgeFinalStatus="confirmed"` |
| 10. API `remove-unit` + `fw.close` | `POST /v0/zonio/units/u_a343ed0fd162/remove` + `fw.close` (`i1`) | HTTP `202` (`confirmed`) / `200` | — | Čisté odpojení obou jednotek |

## Opravy z `WI-046` a poznámky k architektuře

1. **`configgate` + `gate.selfconfig` retry a MQTT připravenost (`ZonioControlClient.cs`, `ZonioUnitRegistry.cs`):**
   - `ZonioControlClient.PostGateSelfConfigWithRetryAsync` opakuje `gate.selfconfig` s odstupem `200 ms` do limitu `10 s` (v rámci `ProvisioningTimeoutMs = 45 s`), dokud `configgate` nezačne poslouchat na `/save` a nevrátí `2xx` (`401`/`403` bez opakování).
   - Následně `WaitForConfigGateMqttReadyAsync` čeká (při přítomnosti `fw.console` událostí `configgate` v `ZonioUnitRegistry`) na `[MQTT] connected` z `configgate` po jeho restartu, aby se `grow_led` (`provision=true`) nepřipojil dřív, než má `configgate` aktivní MQTT spojení pro odeslání schématu.
2. **`capabilities.canLinkHttp = true` a `link_bridge` (`ZonioUnitRegistry.cs`, `ZonioControlClient.cs`):**
   - `ZonioUnitRegistry.ProbeCapabilitiesAndFamiliesAsync` nastavuje `_capabilities.canLinkHttp = true` pro `viz-lab` (`readOnly`/offline zůstává `false`).
   - `ZonioControlClient.ExecuteLinkAsync` obsluhuje `kind == "link_bridge"` přes `POST /ai/v1/control` (`action = "link.create"`), čte `linkId` z `{ ok: true, link: { linkId } }` (nebo plochého `{ linkId }`) a ukládá `ZonioUnitLinkDef` (`state = "active"`) přes `ZonioUnitRegistry.RegisterLink`.
3. **`WorkshopAutomation.cs:226`:**
   - Volí `canLinkHttp ? "link_bridge" : "home_binding"` stejně jako `ZonioBuildPanel.cs:241`.
4. **Izolace MQTT brokeru:**
   - `viz/env.mjs:97-100` přebírá výchozí `MQTT_BROKER_URL` z `.env` (`vanilla_v1.11/.env`), pokud není přepsán v prostředí; pro izolovaný lokální běh na `127.0.0.1:1883` je nutné předat `MQTT_BROKER_URL=127.0.0.1` a `MQTT_BROKER_PORT=1883` (`tools/zonio-lab/test-reality1-live.ps1:155-156`).
