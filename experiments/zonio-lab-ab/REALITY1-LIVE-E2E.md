# Reality 1 — Živý E2E kouřový test (Unity Dílna ↔ `WhatIf.Workshop.Server` ↔ `viz/server.mjs`)

Protokol živého E2E běhu všech tří vrstev Reality 1 v lokálním sandboxu bez zásahu do `D:/workspace/zonio_app` (`WI-044`).

## Sestava a prostředí

- **`what_if` worktree commit:** `deb55e4` (`D:/workspace/what_if-worktrees/claude-WI-044`)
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

## Naměřené kroky (`artifacts/wi044/live-e2e-summary.json`)

| Krok | Cesta / akce | HTTP / Exit | Čas | Výsledek / poznámka |
| --- | --- | --- | --- | --- |
| 1. Start `viz/server.mjs` | `GET /ai/v1/health`, `/ai/v1/families` | HTTP `200` | `340.8 ms` | `ok=true`, `19` rodin |
| 2. Start `WhatIf.Workshop.Server` | `GET /v0/zonio/units` | HTTP `200` | `881.9 ms` | `upstreamKind="viz-lab"`, `canAssemble=true`, `canLinkHttp=false`, `canLinkHome=true` |
| 3. Směr A (`sim -> Unity`): mount `weather` | `POST /ai/v1/control` (`fw.mount`, `provision=false`) | HTTP `200` | `946.3 ms` do `/v0/zonio/units` | Instance `i1` viditelná v registru serveru |
| 4. Směr A: Unity `--workshop-reality1-test` | `WhatIfWorkshop.exe --workshop-reality1-test` | Exit `0` | `6831.6 ms` | `enabled=true`, `unitsCount=1`, `unitVisualCount=1`, `seriesCount=60`, `lastDisplayLatencyMs=0.792 ms` |
| 5. Směr B (`Unity -> sim`): `--workshop-reality1-assembly` | `WhatIfWorkshop.exe --workshop-reality1-assembly` (`grow_led`, `provision=true`) | Exit `0` (JSON `ok=false`) | `2300.2 ms` | Zamítnuto serverem (`status="rejected"`, `reason="create-not-confirmed"`): `configgate-selfconfig-failed` (`gate.selfconfig failed (HTTP 400).` v `artifacts/wi044/server-state/zonio-assembly-requests.v0.json`) |
| 6. API `create-unit` (`weather`, `provision=false`) | `POST /v0/zonio/units` (`building.skyscraper.v0`, floor `0`, `f0-s2`) | HTTP `202` -> `confirmed` | `51.2 ms` | Vytvořena jednotka `u_4c71a506d1a1` (`simInstanceId="i3"`) |
| 7. API `idempotencyKey` replay | Opakovaný `POST /v0/zonio/units` se stejným klíčem a payloadem | HTTP `200` | — | `idempotencySameRequestId=true` |
| 8. Přímý `link.create` + `link.remove` na `viz` | `POST /ai/v1/control` (`link.create` `i1 -> i3`, pak `link.remove`) | HTTP `200` / `200` | — | Vytvořen `link1` (`zonio/sim/fw_twin/weather/1/presence` -> `.../weather/2/presence`) a čistě odstraněn |
| 9. Server `POST /v0/zonio/links` (`link_bridge`) | `POST /v0/zonio/links` (`kind="link_bridge"`) | HTTP `501` | — | `error="link-http-unsupported"` (`capabilities.canLinkHttp == false`) |
| 10. API `remove-unit` + `fw.close` | `POST /v0/zonio/units/u_4c71a506d1a1/remove` + `fw.close` (`i1`) | HTTP `202` (`confirmed`) / `200` | — | Čisté odpojení obou jednotek |

## Odchylky od `mock-zonio-upstream.mjs` a nálezy pro další úpravy

1. **`configgate` + `gate.selfconfig` race condition (`provision=true`):**
   - `ZonioControlClient.ExecuteCreateUnitAsync` (`src/WhatIf.Workshop.Server/ZonioControlClient.cs:436-452`) zavolá `fw.mount` (`family="configgate"`) a ihned poté bez čekání pošle `gate.selfconfig`.
   - `mock-zonio-upstream.mjs` na to odpoví okamžitě v paměti, ale proti reálnému `viz/server.mjs` ještě proces `configgate` neposlouchá na HTTP `/save` portu, takže `viz/server.mjs` vrátí HTTP `400` a celý `create-unit` pro `grow_led` (`provision=true` z `WorkshopAutomation.cs:188`) spadne na `configgate-selfconfig-failed` (`artifacts/wi044/server-state/zonio-assembly-requests.v0.json:30-31`).
2. **`capabilities.canLinkHttp` zůstává `false` i pro `viz-lab`:**
   - `ZonioUnitRegistry` (`src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs:209,335,418-422`) nastavuje `canAssemble=true`, `upstreamKind="viz-lab"` a `canLinkHome=hasHome`, ale `canLinkHttp` nikde nenastavuje na `true`.
   - Proto `POST /v0/zonio/links` s `kind="link_bridge"` vrací `501 link-http-unsupported` (`ZonioControlClient.cs:368-371`), ačkoli živý `viz/server.mjs` (`viz/ai-routes.mjs:227-233`) `link.create` i `link.remove` podporuje a vrací HTTP `200` (`link1`).
   - Navíc `WorkshopAutomation.cs:226` volá `CreateLink(..., "home_binding", ...)`, což míří na `home.bind` (vyžaduje běžící Home Sim).
3. **Izolace MQTT brokeru a tvar odpovědi `link.create`:**
   - `viz/env.mjs:97-100` přebírá výchozí `MQTT_BROKER_URL` z `.env` (`vanilla_v1.11/.env`), pokud není přepsán v prostředí; pro izolovaný lokální běh na `127.0.0.1:1883` je nutné předat `MQTT_BROKER_URL=127.0.0.1` a `MQTT_BROKER_PORT=1883` (`tools/zonio-lab/test-reality1-live.ps1:156-157`).
   - `viz/ai-routes.mjs:229` vrací odkaz zanořený jako `{ ok: true, link: { linkId, ... } }`.
