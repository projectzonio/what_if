# WI-057 — Dílna (research): per-unit telemetrie a ovládání ze Zonio a zařízení v místnosti

**Značení tvrzení (dle zadání):**
- **X** = ověřeno přímým čtením zdrojového kódu/logu nebo spuštěním příkazu v této relaci.
- **I** = odvození z ověřených faktů.
- **N** = návrh (všechny prahové hodnoty, periody, velikosti a rozměry označené `návrh, nezměřeno` nebyly měřeny).

---

## 1. Dnešní datová cesta Zonio → Workshop server → Unity, kde končí a proč (pouze X)

1. **Zonio upstream (`fw-lab` / soak bridge):**
   - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs:310-379` (**X**): `startMqttTap()` odebírá `zonio/sim/fw_twin/#`, dekóduje payload přes `decodeForDisplay(payload)` (`D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/mqtt-codec.mjs:76-85`, sdílený klíč `ZONIOSIMTWINKEY!`, `:15`) a emituje na `ctx.bus` události `kind: 'mqtt.publish'` s `source.instanceId`, `entity: topic` a `data: { topic, enc, plain, len, retain }` (kde `plain` je uložen do délky 300 znaků, `:377`).
   - `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/ai-routes.mjs:161-181` (**X**): `GET /ai/v1/snapshot` vrací `instances`, `world`, `gate`, `home`, `latestEvents` (posledních 50 událostí).
   - `D:/workspace/what_if/local_tools/workshop-lab/runs/20261128-221958/zonio-stack/logs/fw-lab.log:2-5` (**X**): v živé jízdě běžel `viz/server.mjs` na `http://127.0.0.1:4175` se všemi 19 rodinami (`ambient_light`, `blind`, `contact_c3`, `light`, `weather`, `weather_c3`, ...) a `mqtt tap on zonio/sim/fw_twin/#`.
   - `D:/workspace/what_if/local_tools/workshop-lab/runs/20261128-221958/zonio-stack/logs/home-sim.log:1` (**X**): Home Sim běžel na `http://127.0.0.1:5204/` v režimu `(dry by default; live publishes to sandbox only)`.

2. **Workshop Server (`WhatIf.Workshop.Server`) — první místo, kde per-unit telemetrie končí:**
   - **Globální stav (`ZonioReadObserver`):** `src/WhatIf.Workshop.Server/ZonioReadObserver.cs:264,304-363,684-726` (**X**) čte pouze `GET /ai/v1/health`, `/ai/v1/snapshot`, `/ai/v1/summary`, `/ai/v1/events` a ukládá jedinou globální sadu hodnot do `ZonioStateResponse` (`src/WhatIf.Workshop.Server/ProtocolModels.cs:170-204`: `pwmPct`, `measuredLux`, `canopyTempC`, `ambientTempC`, `safetyMode`) a `ZonioSeriesPoint` (`:207-216`: `pwmPct`, `measuredLux`, `canopyTempC`). Hodnoty jiných rodin (`weather`, `light`, `blind`, `contact_c3`, `ambient_light`) se neparsují.
   - **Registr jednotek (`ZonioUnitRegistry`):** `src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs:437-500` (**X**) sice dostává `obs.EventsJson`, ale u `kind == "mqtt.publish"` (`:452-459`) ukládá **pouze název topicu** do `HashSet<string> _mqttPublishedBases` (`:22,457`), aby odvodil `lifecycleState = "online"` (`:650-651`). Pole `data.plain` ani `data.enc` se nečte a neparsuje.
   - **DTO bez hodnot:** `ZonioUnitDescriptor` (`src/WhatIf.Workshop.Server/ProtocolModels.cs:270-289`) nemá žádná pole pro naměřené hodnoty (`values`) ani stav akčních členů (`actuators`).
   - **Žádný MQTT klient ani čtení Home Sim `:5204`:** Vyhledání `Select-String -Path src/WhatIf.Workshop.Server/*.cs -Pattern "5204|mqtt|Mqtt"` (**X**) vrací pouze práci s konfiguračním klíčem `base_topic` a událostí `mqtt.publish` z HTTP `/ai/v1/events`; přímé spojení na MQTT broker nebo HTTP `127.0.0.1:5204` v serveru neexistuje.

3. **Unity klient (`engine-unity/WhatIf`) — druhé místo, kde končí zobrazení a interakce:**
   - **DTO v Unity:** `ZonioModels.cs` (`engine-unity/WhatIf/Assets/Scripts/Workshop/ZonioModels.cs:112-131`, **X**) zrcadlí `ZonioUnitDescriptor` bez jakýchkoli `values`/`actuators`.
   - **3D jednotky:** `ZonioUnitAssembler.cs:133,148` (**X**) staví přes `ZonioBoardMeshBuilder.BuildUnit(...)` pouze holou desku/modul/protoboard + `TextMesh` se jménem, `lifecycleState` a `slotId`. V místnosti nejsou žádná zařízení (svítidlo, žaluzie, kontakt, meteostanice).
   - **Maják vs. meteostanice:** `ZonioLabBeacon.cs:57-83` (**X**) kreslí válec + kouli (`PrimitiveType.Sphere`) se štítkem stavu labu (`IDLE`/`MEASURING`/...) vedle stolu — není to jednotka `weather`.
   - **Stůl:** `ZonioDesk3D.cs:59-101,103-175` (**X**) pouze mění barvu a intenzitu `DeskSpotLight`/`LampBar`/`ZoneStrip` podle globálního `ZonioStateResponse`; nemá žádný `Collider`, raycast ani interakci.

---

## 2. Zdroje hodnot pro vybrané rodiny a autoritativní zdroj (pouze X)

Všechny níže uvedené rodiny mají nativní C++ firmware twin (`evidence: 'full_fw'` v `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/home-bridge.mjs:36-45`, **X**) kompilovaný do `fw_twin_*.exe` v `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/graph_*.json` (**X**). Každá instance dostává v `viz/server.mjs:280,404` (**X**) unikátní `instanceId` (`i<N>`) a sandboxový topic `base = <sessionPrefix>/<familyId>/<n>` (výchozí `zonio/sim/fw_twin/<family>/<n>`).

| Rodina (`graph_*.json`) | Kde vznikají hodnoty | MQTT topicy pod `<base>` | Veličiny, JSON klíče a jednotky | Ovládání (`fw.control` / MQTT příkazy) |
| --- | --- | --- | --- | --- |
| `weather` (`graph_weather.json:3-10`, **X**) | FW `veml_bme_zrt_v14` (`mqtt_logic.cpp:127-171`, `esp_config.h:113-116`, `app_weather_manifest.cpp:9-10`, **X**) | `<base>` (`data`), `<base>/status`, `<base>/sensors`, `<base>/network`, `<base>/device` | `temp` (°C, `%.1f`), `hum` (%RH, `%.1f`), `pres` (hPa, `%d`), `lux` (lx, `%.1f`); v `sensors`: `bme280` (bool), `veml7700` (bool) | `bme temp {v}`, `bme hum {v}`, `bme pres {v}`, `veml lux {v}` (`graph_weather.json:7-10`, **X**) |
| `weather_c3` (`graph_weather_c3.json:3-20`, **X**) | FW `esp32c3/weather/v1` (`mqtt_logic.cpp:88-161`, `esp_config.h:137-140`, `app_weather_manifest.cpp:19-20`, **X**) | `<base>` (`data`), `<base>/status`, `<base>/sensors`, `<base>/health`, `<base>/i2c`, `<base>/network`, `<base>/device` | `temp` (°C), `hum` (%RH), `pres` (hPa), `lux` (lx); v `sensors` navíc `oled` (bool); v `health`: `bme_ok`, `veml_ok`, `bme_fails`, `veml_fails`, `bme_age_s`, `veml_age_s` | `bme temp/hum/pres {v}`, `veml lux {v}`, `bme|veml|oled unplug|plug`, `wifi down|up` (`graph_weather_c3.json:7-19`, **X**) |
| `light` (`graph_light.json:3-8`, **X**) | FW `light_switch/v3` (`mqtt_logic.cpp:81-111`, `app_light_manifest.cpp:9,14`, **X**) | `<base>/state` (retained), `<base>/status` (retained), `<base>/system` | `state`: `"ON"` \| `"OFF"`; `status`: `relay` (`"ON"`\|`"OFF"`), `auto_mode` (bool), `manual_override` (bool), `rssi` (dBm) | `button press` (`graph_light.json:7`, **X**); MQTT `cmd`, `presence`, `lux`, `settings` (`mqtt_callback.cpp:171-174`, **X**) |
| `blind` (`graph_blind.json:3-6`, **X**) | FW `blind_controller/v1` (`mqtt_logic.cpp:43-76`, `app_blind_manifest.cpp:6-7,10`, **X**) | `<base>/state` (retained), `<base>/position` (retained), `<base>/status` (retained) | `state`: název pohybu (`blindMotionName`); `position`: `position` (0–100 %), `target` (0–100 %), `motion` (string); `status`: `travel_ms` (ms) | `button press` (`graph_blind.json:6`, **X**); MQTT `cmd`, `position_set` (`mqtt_logic.cpp:64-65`, **X**) |
| `contact_c3` (`graph_contact_c3.json:3-9`, **X**) | FW `contact_sensor/v1` (`mqtt_logic.cpp:60-91`, `app_contact_manifest.cpp:9-11`, **X**) | `<base>/state` (retained), `<base>/event`, `<base>/status` (retained) | `state`: `state` (`"open"`\|`"closed"`), `seq` (ulong), `wake` (uint), `pub` (ulong), `tamper` (bool); `event`: `edge`, `state`, `seq`, `age_ms` | MQTT `cmd` (`mqtt_logic.cpp:95`, **X**) |
| `ambient_light` (`graph_ambient_light.json:3-22`, **X**) | FW `ambient_light_controller/v1` (`mqtt_logic.cpp:20,81-112`, **X**) | `<base>/state`, `<base>/status`, `<base>/exposition`, `<base>/online` | `state`: `out` (PWM %, `%.1f`), `sp` (setpoint lx, `%u`), `in` (measuredLux, `%.1f`, `-1.0` při offline), `out_lux` (lx, `%.0f`), `mode` (string), `in_on` (bool), `out_on` (bool); `exposition`: `E`, `Eraw`, `pen` | `lux`, `fault 1`, `fault 0` (`graph_ambient_light.json:8-21`, **X**); MQTT `control`, `settings`, `setpoint`, `mode` (`mqtt_logic.cpp:129-132`, **X**) |

### Home Sim API (`simulace/home`) a jeho role
- **Port (rozpor v dokumentaci Zonia):** `D:/workspace/zonio_app/simulace/home/server.js:34` (**X**) používá `process.env.HOME_SIM_PORT || 5204` (shodně s `home-sim.log:1`: `http://127.0.0.1:5204/`). Naproti tomu `D:/workspace/zonio_app/simulace/home/README.md:11,54` (**X**) uvádí výchozí port `3004` (`http://localhost:3004/`), zatímco `:50` téhož souboru uvádí `http://localhost:5204/api/home-sim`.
- **Dry by default:** `D:/workspace/zonio_app/simulace/home/api/home-sim-service.js:12,243,258,288-292` (**X**) — Home Sim běží ve výchozím stavu nasucho (`live = false`, `_maybePublish` vrací `0` a nepoužívá `MqttSandboxPublisher`). Při `live = true` publikuje do sandboxu pod `topicPrefix`.
- **Co Home Sim dává do `fw-lab`:** `home-bridge.mjs:36-90,413-519` (**X**) a `ai-routes.mjs:157,178` (**X**) — Home Sim dodává plán místností/jednotek/vazeb (`/plan`, `/devices`) a `home.bind` / `home.links.sync`; není to náhrada za běžící C++ FW twin.

### Který zdroj je autoritativní a proč
- **Autoritativní zdroj pro hodnoty a stav běžících jednotek v Realitě 1 je `fw-lab` (`/ai/v1/*`, resp. jeho `mqtt.publish` tap nad reálnými C++ FW twiny)** (**X** podložené `ZONIO-UNIT-ASSEMBLY-CONTRACT.md:21-23`, `viz/server.mjs:310-379`, `home-bridge.mjs:31-35`):
  1. C++ FW twin spouští skutečný firmware (`zonio_runtime` + AES-128-CTR/HMAC) a publikuje reálnou telemetrii (`temp`, `hum`, `pres`, `lux`, `state`, `position`, `out`).
  2. Home Sim `:5204` je ve výchozím stavu `dry` (`home-sim-service.js:288-289`, **X**) a reprezentuje vysokoúrovňový plán domu a `home.bind` vazby, nikoli běh C++ firmwaru.
  3. `/ai/v1/snapshot` + `/ai/v1/events` (`viz/server.mjs:372-379`, **X**) už obsahují dešifrovaný `data.plain` pro všechny sandboxové twiny používající `SHARED_AES_KEY`.

---

## 3. Návrh kontraktu: per-unit `values` + `actuators`, endpointy a rozhodnutí MQTT vs. fw-lab HTTP

### 3.1 Rozhodnutí: `fw-lab` HTTP (`/ai/v1/*`) vs. přímý MQTT klient v `WhatIf.Workshop.Server`
**Rozhodnutí (N):** **`WhatIf.Workshop.Server` NEBUDE mít přímého MQTT klienta; per-unit telemetrii bude číst z `fw-lab` HTTP (`/ai/v1/events` + `/ai/v1/snapshot`), případně volitelně přes `viz/server.mjs` WS `/ws` v budoucnu.**

**Zdůvodnění (opřené o X):**
1. **Dešifrování už je hotové v `fw-lab`:** `viz/server.mjs:310-379` + `mqtt-codec.mjs:76-85` (**X**) už provozují `mqtt-tap` a dešifrují AES-128-CTR + HMAC-SHA256 do `data.plain` v události `mqtt.publish`. Přímý MQTT klient v C# by musel duplikovat `buildNonce`, `stripValidHmacTag`, `SHARED_AES_KEY` i správu `sessionPrefix`.
2. **Nulové NuGet závislosti:** `WhatIf.Workshop.Server` dnes nepoužívá žádné externí NuGet balíčky (`wiki/entity/workshop.md:205`, **X**). Přidání MQTT klienta by vyžadovalo novou závislost (např. `MQTTnet`) nebo vlastní TCP/MQTT parser.
3. **Architektonická hranice (`D-044`):** `ZONIO-UNIT-ASSEMBLY-CONTRACT.md:21-23` (**X**) určuje, že `WhatIf.Workshop.Server` komunikuje s `zonio_app` přes `:4173` (`/ai/v1/*`) a read-model potvrzuje ze `snapshot` + `events`.
4. **Riziko / omezení (I):** Pokud payload překročí 300 znaků nebo má jiný než sandboxový AES klíč, `data.plain` je `null` (`viz/server.mjs:377`, **X**). Pro všech 6 zkoumaných rodin jsou však payloady pod 200 B (**X**: `snprintf` buffery 96–256 B v `mqtt_logic.cpp`) a používají sandbox klíč. Pokud bude v budoucnu potřeba >300 B nebo vyšší frekvence bez 1 s poll latence, lze v `zonio_app` rozšířit limit `plain` nebo číst `viz` WS `/ws` (`{ type: 'mqtt', instanceId, topic, plain }`, `viz/server.mjs:348-352`, **X**).

### 3.2 Návrh DTO (`ProtocolModels.cs` & `ZonioModels.cs`, kompatibilní s `JsonUtility`) (N)
Protože Unity `JsonUtility` neumí `Dictionary<string, ...>` (`ZONIO-UNIT-ASSEMBLY-CONTRACT.md:71`, **X**), navrhuji typované pole `ZonioTelemetryMetric[]` a `ZonioActuatorState[]` přímo na `ZonioUnitDescriptor` (zpětně kompatibilní — výchozí prázdná pole):

```csharp
[Serializable]
public sealed class ZonioTelemetryMetric
{
    public string key = "";       // např. "temp", "hum", "pres", "lux", "position", "target", "out", "sp", "in", "state"
    public double numValue;       // číselná hodnota (0 pokud je textová)
    public string textValue = ""; // textová hodnota ("ON", "OFF", "open", "closed", "idle", ...)
    public bool hasNum;           // true pro číselné metriky
    public string unit = "";      // "°C", "%RH", "hPa", "lx", "%", ""
    public string sourceTopic = ""; // subtopic, např. "data", "state", "position"
    public string updatedUtc = "";
}

[Serializable]
public sealed class ZonioActuatorState
{
    public string id = "";        // např. "relay", "blind", "pwm"
    public string state = "";     // "ON"|"OFF", "open"|"closed"|"opening"|"closing"|"stopped", "auto"|"safe"
    public double level;          // 0..100 (% pro pwm / blind position)
    public bool controllable;     // true pokud existuje fw.control / MQTT příkaz
}
```
Na `ZonioUnitDescriptor` (`ProtocolModels.cs:270`, `ZonioModels.cs:112`) přibudou pole:
- `public ZonioTelemetryMetric[] values = Array.Empty<ZonioTelemetryMetric>();`
- `public ZonioActuatorState[] actuators = Array.Empty<ZonioActuatorState>();`
- `public string telemetryQuality = "stale";` (`"ok" | "stale" | "fault" | "unreadable"`)
- `public string lastTelemetryUtc = "";`

### 3.3 Endpointy, WS událost, frekvence, velikost a výpadek zdroje (N)
- **HTTP:**
  - `GET /v0/zonio/units` už vrací `ZonioUnitDescriptor[]` (`ProtocolModels.cs:329-337`, **X**) — po doplnění polí nese kompletní per-unit telemetrii bez nového endpointu.
  - `POST /v0/zonio/units/{unitId}/control` (nový endpoint, **N**): přijme `{ idempotencyKey, command }` (např. `"button press"`, `"bme temp 24.5"`, `"veml lux 50"`) a přepošle `POST /ai/v1/control` `{ action: "fw.control", instanceId, command }` (`ai-routes.mjs:21-45`, **X**). Pro `blind` pozici (kde `graph_blind.json:6` má jen `button press`) buď rozšířit `fw-lab` o `fw.control` příkaz, nebo použít existující `button press`.
- **WS `/v0/events`:**
  - Existující `zonio-units-delta` (`ProtocolModels.cs:416-428`, **X**) už nese `upsertedUnits: ZonioUnitDescriptor[]` — při změně hodnot jednotky pošle server aktualizovaný deskriptor v `upsertedUnits` (případně oddělená lehká událost `zonio-unit-telemetry`, pokud by `upsertedUnits` způsobovalo zbytečné rebuildy 3D desek v `ZonioUnitAssembler`). **Doporučení (N):** přidat lehkou WS zprávu `zonio-unit-telemetry` (`{ protocol, type, runId, unitId, telemetryQuality, lastTelemetryUtc, values, actuators }`), aby `ZonioUnitAssembler` nemusel přestavovat 3D PCB desky při každém vzorku teploty!
- **Frekvence a velikost (`návrh, nezměřeno`):**
  - Poll perioda `ZonioReadObserver`: `1000 ms` (`ZonioReadObserver.cs:26`, **X**).
  - Throttle WS `zonio-unit-telemetry`: max `4 Hz` (`250 ms`) na jednotku (shodně s `zonio-state` v `WorkshopServerHost.cs:205`, **X** — `návrh, nezměřeno`).
  - Odhad velikosti jednoho `ZonioUnitDescriptor` s 4 metrikami: cca `0.8–1.5 kB` JSON (`návrh, nezměřeno`).
- **Chování při výpadku zdroje (N):**
  - Pokud `connectionState == "offline"` nebo `sampleQuality == "gap"` nebo od `lastTelemetryUtc` uplynulo více než `telemetryStaleTimeoutMs` (návrh `15000 ms`, `návrh, nezměřeno`), nastaví server `telemetryQuality = "stale"`.
  - Pokud `data.enc == "binary"` (`data.plain == null`), nastaví `telemetryQuality = "unreadable"` (nikdy neukazuje `0` jako naměřenou hodnotu!).
  - Při `fw.exit` s `code != 0` nastaví `telemetryQuality = "fault"`.
  - V oracle/UI se `stale`/`unreadable`/`fault` jasně odliší od platného měření (`ok`), při dlouhodobém výpadku upstreamu oracle vrací `INVALID RUN` / `FAIL` podle typu testu.

---

## 4. Zařízení v místnosti: rodina → 3D objekt a reakce (N, s X oporou)

Dnes má každé patro v `FloorBuilder.cs:112-130` (**X**) obvodovou fasádu s okenním pásem (sill + lintel, mezi nimi otevřený pás s `PerimeterCollider`), výtahové dveře (`DoorPanels`/`DoorFrames`) a na patře 0 stojí `ZonioDesk3D` (`67.8, 0, 48.8`, `ZonioDesk3D.cs:26`, **X**) a `ZonioLabBeacon` (`69.3, 0, 48.8`, `ZonioLabBeacon.cs:21`, **X**).

| Rodina | 3D objekt v místnosti (N) | Reakce na data/stav (N) | Data vs. Geometrie (N) |
| --- | --- | --- | --- |
| `light` | Stropní/nástěnné svítidlo (`LampFixture` + `Light` typu `Point`/`Spot` s `LightShadows.None` pro výkon) + nástěnný vypínač | `actuators["relay"].state == "ON"` → rozsvítí emissive materiál + zapne `Light`; `"OFF"` → zhasne; při kliku/interakci pošle `fw.control` `"button press"` | **Data:** `unitId`, `family`, `placement` (strop/stěna), `actuators[relay]`, `telemetryQuality`. **Geometrie:** procedurální těleso svítidla (válec/deska + `Light` komponenta) v Unity. |
| `ambient_light` | Stmívatelné LED svítidlo + ukazatel `out` (%) / `sp` (lx) | `actuators["pwm"].level` (`out`, 0–100 %) řídí plynule intenzitu `Light` a jas emissive pásku | **Data:** `values` (`out`, `sp`, `in`, `out_lux`, `mode`), `telemetryQuality`. **Geometrie:** svítidlo + světelný zdroj v Unity. |
| `blind` | Venkovní/okenní žaluzie v okenním pásu (`FloorBuilder.cs:112-121`, **X**) tvořená lamelami/roletou | `values["position"]` (`0–100 %`) posouvá/otvírá výšku žaluzie v okenním pásu a mění průsvitnost/stínění okna | **Data:** `values` (`position`, `target`, `motion`), `placement` (okno/strana fasády). **Geometrie:** pohyblivý panel/lamely v okenním pásu (bez koliderů, sdílený mesh). |
| `weather` / `weather_c3` | Skutečná 3D meteostanice na stožáru/stěně u okna (skříňka se štítky, solární kryt senzoru BME280/VEML7700, u `weather_c3` malý OLED displej `temp/hum/pres/lux`) **místo** zaměňování za kouli `ZonioLabBeacon` (U7) | Zobrazuje živé `temp °C`, `hum %RH`, `pres hPa`, `lux lx` na štítku/OLED; při `bme_ok=false` nebo `stale` svítí oranžově/červeně | **Data:** `values` (`temp`, `hum`, `pres`, `lux`), `telemetryQuality`. **Geometrie:** procedurální model meteostanice + `TextMesh` v Unity. Pozn. k U7: `ZonioLabBeacon` navíc dostane jasný popisek `"LAB STATUS"` místo nejasné koule. |
| `contact_c3` | Magnetický jazýčkový kontakt na rámu dveří/okna (`DoorFrames` v `FloorBuilder.cs:128`, **X** nebo okenní rám) — dvě malé části (senzor + magnet) | `values["state"] == "open"` → vizuálně pootevřené křídlo / oddálený magnet + zelená/červená LED; `"closed"` → zavřeno | **Data:** `values` (`state`, `tamper`, `seq`). **Geometrie:** dvě krabičky kontaktu + volitelné křídlo okna/dveří. |

**Pravidlo oddělení data vs. geometrie (N):**
- Server (`WhatIf.Workshop.Server`) drží **pouze data**: `ZonioUnitDescriptor` (`placement`, `values`, `actuators`, `telemetryQuality`) a katalog zařízení (nebo rozšíření `zonio-boards.v0.json` o `roomDeviceKind`).
- Unity (`engine-unity/WhatIf`) drží **veškerou geometrii a animaci/světlo** v nové třídě `ZonioRoomDeviceRenderer` (po vzoru `ZonioBoardMeshBuilder` se sdílenými meshi/materiály a `ShadowCastingMode.Off` kvůli 1080p FPS rozpočtu).

---

## 5. Stůl (`ZonioDesk3D`) jako místo stavby (U6) — návrh testovatelný oracle (N)

Dnes je `ZonioDesk3D` (`ZonioDesk3D.cs:59-90`, **X**) jen pasivní dekorace na `(67.8, 0, 48.8)` s podložkou `AssemblyPad` (`1.12 × 0.62 m` ve výšce `DeskSurfaceY = 0.82f`). Hráč staví v `ZonioBuildPanel` (který WI-056 skryje za `//panel`).

### Návrh interakce cestou hráče (N)
1. **Kolider a raycast / blízkost:**
   - Na `ZonioDesk3D` (`Tabletop`/`AssemblyPad`) přidat `BoxCollider` (jen pro raycast interakce, vrstva např. `Default`, aby neblokoval chůzi hráče víc než stůl samotný).
   - Když je hráč v dosahu stolu (návrh `<= 3.0 m`, `návrh, nezměřeno`) a dívá se na `AssemblyPad` (středový raycast z kamery `WorkshopWalker`) nebo je v zóně stolu, zobrazí se v HUD lehká výzva: `"[E] Otevřít montážní stůl"` (a při pohledu na konkrétní desku na stole její název + naměřené hodnoty).
2. **Stavba na stole (dva režimy, kompatibilní s WI-056):**
   - Stisk `E` (nebo klik při odemčeném kurzoru) otevře kontextové okno/overlay montážního stolu (`ZonioDeskWorkstationUI`, uGUI) a automaticky odemkne kurzor (řeší past z U2).
   - Hráč vybere rodinu (např. `light`, `weather`, `blind`), klikne `Postavit na stůl` → odešle `POST /v0/zonio/units` s `placement` na volný slot stolu (`lab-desk-auto` / souřadnice na `AssemblyPad`) → `ZonioUnitAssembler` položí 3D desku na `AssemblyPad` stolu (`DeskSurfaceY`).
   - Kliknutím na dvě desky na stole (nebo tlačítko `Propojit` u vybrané desky) vytvoří propojení `POST /v0/zonio/links`.
   - Kliknutím na testovací tlačítko u jednotky na stole (např. `Stisknout tlačítko` u `light`) pošle `POST /v0/zonio/units/{id}/control` (`button press`) → rozsvítí se jak stavová LED na desce na stole, tak příslušné svítidlo v místnosti!
3. **Testovatelnost přes oracle (WI-055):**
   - Hráč (nebo oracle scénář) dojde ke stolu `(67.8, 0, 48.8)`, stiskne `E` (akce hráče), klikne přes `EventSystem.RaycastAll` na tlačítko `Postavit` pro `light`, pak klikne `Test tlačítka` → pozorovatelný výsledek: jednotka `light` v `GET /v0/zonio/units` má `lifecycleState="online"` a `actuators[relay]="ON"`, v logu UI je akce stolu, v logu serveru `POST /v0/zonio/units` + `POST /v0/zonio/units/.../control`, a screenshot zachytí desku na stole i rozsvícené svítidlo v místnosti.

---

## 6. Rozpad implementačních ticketů a pokrytí U6, U8, U9 (N)

### Mapování hlášených chyb (`research/claude/dilna-defects-intake-20261201.md:16-19`, **X**)
- **U6** („Crafting table (stůl) je textura bez funkce“) → **Ticket WI-057-D**
- **U7** („esp weather je koule“) → **Ticket WI-057-C** (meteostanice jako skutečný 3D model + jasný štítek `LAB STATUS` na `ZonioLabBeacon`)
- **U8** („Chybí světla, žaluzie“) → **Ticket WI-057-C**
- **U9** („Jednotka nic neměří, pravděpodobně svět nečte hodnoty ze zonio home sim“) → **Tickety WI-057-A + WI-057-B**

### Navržené implementační tickety (v pořadí závislostí)

1. **WI-057-A — Server: per-unit telemetrie z `fw-lab` (`/ai/v1/events`) + `POST /v0/zonio/units/{id}/control`**
   - **Velikost:** M | **Závislosti:** `WI-055` (request logy & oracle infrastruktura) | **Pokrývá:** U9 (serverová část)
   - **Rozsah:** Rozšířit `ProtocolModels.cs` (`ZonioTelemetryMetric`, `ZonioActuatorState`, `values`/`actuators`/`telemetryQuality` na `ZonioUnitDescriptor`, WS `zonio-unit-telemetry`), v `ZonioUnitRegistry` parsovat `mqtt.publish` `data.plain` pro rodiny `weather`, `weather_c3`, `light`, `blind`, `contact_c3`, `ambient_light`, přidat `POST /v0/zonio/units/{id}/control` v `ZonioControlClient`/`WorkshopServerHost`, stale/unreadable/fault detekce + unit testy.
   - **Acceptance (PD-009 oracle cestou hráče):**
     - *Scénář:* Spustit lab (`run-lab.ps1`), mít běžící `weather` a `light` (přes `fw.mount` / preset). Hráč/oracle odešle příkaz/interakci přes server (`POST /v0/zonio/units/{id}/control` `button press` na `light` a `bme temp 25.5` na `weather`).
     - *Pozorovatelný výsledek + screenshot:* `GET /v0/zonio/units` vrátí u `weather` `temp=25.5` (`telemetryQuality="ok"`) a u `light` `relay="ON"`/`"OFF"`; při zastavení `fw-lab` se po timeoutu změní `telemetryQuality` na `"stale"`. Server request log obsahuje `200`/`202` bez chyb.
     - *Verdikt:* `PASS` (hodnoty odpovídají živému FW twin, `telemetryQuality="ok"`), `FAIL` (hodnoty chybí nebo zůstávají `0`/prázdné), `INVALID RUN` (`fw-lab` nenastartoval nebo `404 zonio-observer-disabled`).

2. **WI-057-B — Unity klient: příjem per-unit telemetrie + `//values` v konzoli**
   - **Velikost:** S | **Závislosti:** `WI-057-A`, `WI-056` (konzole a `//values`) | **Pokrývá:** U9 (klientská část)
   - **Rozsah:** Zrcadlit DTO v `ZonioModels.cs`, zpracovat WS `zonio-unit-telemetry` v `WorkshopClient.cs` a `ZonioWorkshopClient.cs`, zobrazit živé hodnoty na štítku jednotky v `ZonioUnitAssembler.cs` a v příkazu `//values` (místo zástupného textu z WI-056).
   - **Acceptance (PD-009 oracle cestou hráče):**
     - *Scénář:* Hráč v běhu labu otevře konzoli (`Enter`), zadá `//values` a podívá se na jednotku `weather` na stole.
     - *Pozorovatelný výsledek + screenshot:* Konzole vypíše konkrétní naměřené jednotky a hodnoty (`temp`, `hum`, `pres`, `lux`) s kvalitou `ok` (ne placeholder text) a štítek nad jednotkou na stole se aktualizuje; screenshot zachytí otevřený výpis konzole i štítek jednotky.
     - *Verdikt:* `PASS` / `FAIL` / `INVALID RUN` podle přítomnosti živých hodnot v UI logu a na screenshotu.

3. **WI-057-C — Unity místnost: 3D zařízení (svítidlo, žaluzie, meteostanice, kontakt) a štítek majáku**
   - **Velikost:** L (GPU) | **Závislosti:** `WI-057-B` | **Pokrývá:** U7, U8
   - **Rozsah:** Nový `ZonioRoomDeviceRenderer.cs` (svítidlo pro `light`/`ambient_light`, pohyblivá žaluzie v okenním pásu pro `blind`, 3D meteostanice pro `weather`/`weather_c3`, dveřní/okenní kontakt pro `contact_c3`), štítek `"LAB STATUS"` na `ZonioLabBeacon.cs`, nulové per-frame alokace, kontrola 1080p P95 FPS.
   - **Acceptance (PD-009 oracle cestou hráče):**
     - *Scénář:* V místnosti na patře 0 jsou jednotky `light`, `blind`, `weather`, `contact_c3`. Hráč přepne `light` (změna `relay` OFF→ON), změní `blind` pozici (0→80 %) a nastaví `weather` teplotu.
     - *Pozorovatelný výsledek + screenshot:* Svítidlo v místnosti se viditelně rozsvítí (screenshot před/po se liší jasem), žaluzie se posune v okenním pásu, meteostanice ukazuje hodnotu teploty a maják nese štítek `LAB STATUS`.
     - *Verdikt:* `PASS` / `FAIL` / `INVALID RUN` (včetně kontroly, že nedošlo k propadu FPS pod limit).

4. **WI-057-D — Unity stůl: interaktivní `ZonioDesk3D` jako místo stavby a ovládání**
   - **Velikost:** M (GPU) | **Závislosti:** `WI-057-B`, `WI-056` | **Pokrývá:** U6
   - **Rozsah:** Přidat interakční zónu/collider a raycast výzvu `[E] Montážní stůl` na `ZonioDesk3D.cs`, kontextové UI stolu (`ZonioDeskWorkstationUI`) pro stavbu jednotky na `AssemblyPad`, propojení dvou jednotek a testovací ovládání (`POST /v0/zonio/units/{id}/control`), včetně automatického odemknutí kurzoru.
   - **Acceptance (PD-009 oracle cestou hráče):**
     - *Scénář:* Hráč dojde ke stolu `(67.8, 0, 48.8)`, stiskne `E`, v UI stolu klikne přes `EventSystem.RaycastAll` na `Postavit light` a po dokončení klikne na `Test tlačítka`.
     - *Pozorovatelný výsledek + screenshot:* Na `AssemblyPad` stolu se objeví 3D deska `light`, UI stolu hlásí `online`, klik na test přepne `relay` a screenshot zachytí desku na stole i otevřené UI stolu.
     - *Verdikt:* `PASS` (akce prošla UI → server → Zonio sim → viditelná změna na stole), `FAIL` (tlačítko nereaguje nebo kurzor zůstal zamčený), `INVALID RUN` (hra nenastartovala nebo `canAssemble == false`).

*(Pozn.: Implementační tickety vyžadující běh Unity klienta (`WI-057-B/C/D`) budou po `WI-055` a `WI-056`, aby se nepřetahovaly o GPU slot.)*

---

## 7. Otázky pro uživatele (k rozhodnutí před implementací)

1. **Které rodiny zařízení v místnosti chcete postavit jako první v `WI-057-C`?**
   - *Možnosti:* (A) `light` + `blind` + `weather` + `contact_c3` najednou, nebo (B) nejprve jen `light` + `weather` a `blind`/`contact_c3` v dalším kroku.
   - *Doporučení:* (A) — všechny 4 rodiny už mají funkční C++ FW twin a jejich 3D reprezentace (svítidlo, roleta v okně, meteostanice, kontakt) jsou malé procedurální objekty bez složitých modelů.
2. **Zda zapínat Home Sim (`:5204`) v režimu `live` při startu labu (`play.ps1` / `run-lab.ps1`), nebo zůstat u `dry` Home Sim + živých C++ FW twinů?**
   - *Doporučení:* Zůstat u `dry` Home Sim jako plánu a číst živé hodnoty ze skutečných C++ FW twinů přes `fw-lab` (`/ai/v1/*`), protože C++ FW twiny už v `fw-lab` běží a dávají autentickou telemetrii.
3. **Ovládání `blind` z Dílny:**
   - Dnes má `graph_blind.json:6` (**X**) přes `fw.control` jen `"button press"` (cyklus otevřít/stop/zavřít), zatímco přesné nastavení procent (`0–100 %`) jde přes MQTT topic `position_set` (`mqtt_logic.cpp:65`, **X**). Chcete pro první verzi v Dílně stačit s `"button press"`, nebo přidat do `fw-lab` i `fw.control` příkaz `blind position <0..100>`?
   - *Doporučení:* Pro první verzi stačí `"button press"` (bez zásahu do `zonio_app`), později doplnit `blind position <n>`.
