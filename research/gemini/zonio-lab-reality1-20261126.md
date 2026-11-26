> **Původ:** Gemini 4 Carbon (High) v agy (Antigravity CLI), konverzace f3997e3-b724-47b2-a941-11509b5a96a4, 2026-11-26. Read-only research (podřízené tickety ZR-001..ZR-003), po korekci uživatele přepracováno podle 	mp/zonio_integrace.md, D-019 a D-043 (simulace běží přes npm, backend what_if je jen čte, zobrazení v Unity a .js zobrazovači, WebView zavrženo). Zkopírováno beze změny obsahu z artefaktu agy.
> **Status:** podklad k rozhodnutí, ne zdroj pravdy (platné zdroje viz AGENTS.md). Čísla bez měření = návrh, nezměřeno.

# Zonio × What If (Realita 1: Zonio Lab) — Výzkum možností a plán integrace

**Datum:** 2026-11-26 (revize po korekci dle `tmp/zonio_integrace.md`, `D-019`, `D-043`)  
**Konvence důkazů:** `[IMPLEMENTED & VERIFIED]` = doloženo kódem a testy/během · `[PROVISIONAL]` = nekalibrováno proti reálnému měření · `[KNOWN GAP]` = doložená mezera nebo past · neměřené rozpočty a prahy nesou označení *návrh, nezměřeno*.

> [!IMPORTANT]
> **Závazný rámec integrace ([zonio_integrace.md](file:///D:/workspace/what_if/tmp/zonio_integrace.md#L1-L55), [DECISION_LOG.md](file:///D:/workspace/what_if/decisions/DECISION_LOG.md#L49-L73) `D-019`, `D-029`, `D-038`, `D-040`, `D-043`, [workshop.md](file:///D:/workspace/what_if/wiki/entity/workshop.md#L100-L107)):**
> - **Bench řídí experiment. Backend `what_if` jej pouze čte. Unity Dílna a lehký `.js` zobrazovač vykreslují jeho stav. Pool řídí práci a review.**
> - **Realita 1 (Zonio Lab):** Simulace Zonia běží samostatně přes `npm`/Node jako dnes, zcela nezávisle na Unity. Autorita stavu, fyziky i času leží výhradně v Zonio simulaci; Unity ani backend `what_if` do simulace **nic nezapisují a nic nerozhodují** (`D-019`, `D-043`). Embedovaný WebView byl zavržen — panel v Dílně tvoří nativní Unity UI s přímým odkazem na původní Zonio dashboard.
> - **Realita 2 (What If online i kampaň):** Hráčská základna řízená časem Rust serveru `1:1` bez manipulace času (`D-029`, `D-040`); s Realitou 1 sdílí jen verzovaná data modelu budovy (`WhatIf.Workshop`).

---

## Část I — Co dnes Zonio skutečně umí (ověřený inventář, AI pasti a mezery twinu)

### 1.1 Šest simulačních subsystémů a katalog AI pastí

Pojem „Home Sim“ nebo „Twin“ v `zonio_app` označuje několik historicky různých vrstev. Záměna dvou z nich opakovaně svádí agenty na slepou kolej:

| Subsystém | Umístění a port | Co skutečně simuluje | Stav a kritická AI past |
| --- | --- | --- | --- |
| **1. Native C++ FW Twin Lab & Soak Runner** *(hlavní pravda pro FW)* | [server.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/server.mjs#L72-L77) (`:4173`), soak read-only bridge [read-only-bridge.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/soak/read-only-bridge.mjs#L16-L56) (`:4174`), Gate `8180+`, AP `8380+` | Kompiluje **skutečný C++ firmware + `zonio_runtime`** proti `arduino_shim` (MSVC `.exe`, 28 harness vstupů v `harness/main_*.cpp`), reálný Winsock TCP proti Mosquitto (`:1883`), `viz/world/` 2uzlovou RC fyziku a [link-bridge.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/link-bridge.mjs#L34-L103) (AES-128-CTR + 16B HMAC peer relay). | `[IMPLEMENTED & VERIFIED]`. Podporuje subjektivní škálování hodin `FWTWIN_TIME_SCALE` (`1..100000×`) a loop throttle `FWTWIN_LOOP_HZ=250` ([Arduino.cpp](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/arduino_shim/src/Arduino.cpp#L65-L125)), ale má 5 zdokumentovaných mezer níže. |
| **2. Home Sim v1 / v2** *(virtuální dům pro twiny)* | [server.js](file:///D:/workspace/zonio_app/simulace/home/server.js#L6-L34) (`:5204`) + [smart-home-v2.js](file:///D:/workspace/zonio_app/simulace/home/plans/smart-home-v2.js#L1-L25) | Celodomovní model (11 místností 4+1 + garáž + skleník, 43 jednotek, 23 automatizačních linků; **39 jednotek svázaných s živými C++ twiny**), obsazenost, sezónní počasí, TČ vzduch-vzduch, HRV, žaluzie, světla, radary a **fyzika bojleru** ([boiler-physics.js](file:///D:/workspace/zonio_app/simulace/home/runtime/boiler-physics.js#L1-L64), přesunuta ze Solaxu 2026-07-25). | `[IMPLEMENTED & VERIFIED]` engine (360 simulovaných dní za 118 s), tepelné konstanty domu zůstávají `[PROVISIONAL]`. **Doc-past:** `simulace/home/README.md` uvádí port `3004` (koliduje se `server-camera.js`), skutečný port v kódu je **`5204`**. |
| **3. Solax „House Sim“** *(AI PAST #1)* | [server.js](file:///D:/workspace/zonio_app/vanilla_v1.11/solax_project/server.js#L1-L35) (`:3002`, spouští `startSubServices()`) | Fyzikální model FVE elektrárny (`SolaxSimulatorV5`: SunCalc POA, default 6 kWp), baterie (10 kWh, +nabíjení / −vybíjení) a agregované zátěže domu + pasivní `ev_charger`. | **AI PAST #1:** V [12-startup-lifecycle.js](file:///D:/workspace/zonio_app/vanilla_v1.11/src/server/blocks/12-startup-lifecycle.js#L16-L95) se hlásí jako `House Simulator`, ale nemá žádné pokoje, ESP jednotky ani bojler (ten byl 2026-07-25 přesunut do `simulace/home` — [solax-project-simulations.md](file:///D:/workspace/zonio_app/wiki/entity/solax-project-simulations.md#L28-L68)). |
| **4. Solax Cloud V2 Mock (v7)** *(AI PAST #2)* | [cloud_server.js](file:///D:/workspace/zonio_app/vanilla_v1.11/solax_project/versions/v7/cloud_server.js#L15-L20) (`:3003`) | Reverse-engineered mock Solax Cloud V2 REST API krmený z `:3002` přes `/internal/datalog` s převodem znaménka baterie (`battery-convention.js`). | **AI PAST #2:** **Čtení je 1:1** (`/realtimeInfo/get` a `/meter/getRealtime` s věrnou 5min cache), ale **všech 5 SET příkazů (`setWorkMode`, `setExportLimit`, `setChargeMode`, `setTOU`, `setManualMode`) je nefunkčních** — zapisují jen do JSONu, aplikační `setInterval` je zakomentován (`[DISABLED]`, ř. `208–221`) a AI Bridge vrací `simulatedEffect: false` ([ai-bridge-solax-routes.js](file:///D:/workspace/zonio_app/vanilla_v1.11/src/server/ai-bridge-solax-routes.js#L64-L88)). |
| **5. Plan Maker** *(2D→3D půdorys)* | [server.js](file:///D:/workspace/zonio_app/simulace/plan_maker/server.js#L7-L101) (`:5177`) | 2D editor elektroinstalace a půdorysů z PDF, výkaz materiálu a 3D projekce `/api/plan-maker/export/default-home/home-3d` (`bounds {x,y,w,h}`, `planX/planY/planRot`). | `[KNOWN GAP]`: Řádek `9` má po konsolidaci natvrdo `../../v1.11` místo `../../vanilla_v1.11`, takže bez opravy cesty vrací `default-home` a `home-3d` chybu 404/500. |
| **6. Legacy JS FW Twin** *(AI PAST #3)* | [README.md](file:///D:/workspace/zonio_app/simulace/fw_twin/README.md#L1-L80) (CLI, bez portu) | Starší Node.js in-memory emulátor s 5 ručně přepsanými JS adaptéry (`FakeClock`). | **AI PAST #3:** Nespouští C++ kód, obchází AES-CTR, HMAC, NVS/RTC i HTTPS OTA. Nepoužívat jako důkaz pro současné `zrfw` rodiny. |

#### Technické mezery v `fw_twin_cpp` a `simulace/home`
1. **Tiché přetočení neznámého kurzoru v `eventsSince` (`[KNOWN GAP]`):** V [event-bus.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/event-bus.mjs#L77-L81) hledá `eventsSince(sinceEventId)` ID v kruhovém bufferu (`bufferMax = 20000`). Pokud kurzor propadl (dlouhý výpadek klienta) nebo patří minulému běhu, `findIndex` vrátí `-1`, funkce tiše čte od `startIdx = 0` a neohlásí mezeru (detekci `cursor_gap` má dnes jen proxy v [ai-bridge-routes.js](file:///D:/workspace/zonio_app/vanilla_v1.11/src/server/ai-bridge-routes.js#L192-L216)).
2. **Kolize identity ve standalone soak skriptech (`[KNOWN GAP]`):** Zatímco `server.mjs:429-433` přiděluje per-mount `FWTWIN_CHIP_ID` (`0xB00000 + globalNum`), pomocník `soak/run-identity.mjs` (`deriveRunIdentity(runId, family)`) počítá identitu per-run a per-family ([fw-twin-mount-and-provisioning-setup.md](file:///D:/workspace/zonio_app/wiki/concept/fw-twin-mount-and-provisioning-setup.md#L89-L124)) — při souběžných A/B bězích je nutné vždy oddělit `runId`, MQTT sandbox prefix, NVS cesty i porty `:4174+`.
3. **Seeded mount neumí produkční AES klíč aplikace (`[KNOWN GAP]`):** V seeded režimu předává `server.mjs:445-451` jen `FWTWIN_SEED_BASE_TOPIC` a twin natvrdo použije `SHARED_AES_KEY = "ZONIOSIMTWINKEY!"` ([twin_nvs_seed.h](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/harness/twin_nvs_seed.h#L67)); produkční klíč dostane twin jen přes Gate provisioning (`gate.selfconfig` s `useAppKey`).
4. **Twin nemodeluje čistý reboot (`[KNOWN GAP]`):** `ESP.restart()` hodí `EspRestartSignal` v témž procesu — RTC paměť přežije, ale `millis()` ani C++ `static` proměnné se nevynulují ([BRIEF.md](file:///D:/workspace/zonio_app/vanilla_v1.11/v1.11_workplan/agent_pool/shared/twin-reboot-model-20260816/BRIEF.md#L11-L45)).
5. **RF vrstva vs. chybějící CSI data-plane a model-only jednotky:** `wifi_sim_link.h` simuluje AP/STA, DHCP i ghost stations a [esp_now.cpp](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/arduino_shim/src/esp_now.cpp#L38-L160) kanály `1..13` s latencí/ztrátami; chybí však ~100 Hz UDP/CSI subnosné rameno ([csi-sensing-fw-simulation-gap.md](file:///D:/workspace/zonio_app/wiki/concept/csi-sensing-fw-simulation-gap.md#L32-L90)), `smoke`/`flood` a vodní podlahové vytápění ([smart-home-v2-full-house.md](file:///D:/workspace/zonio_app/wiki/entity/smart-home-v2-full-house.md#L43-L57)).

---

### 1.2 Hardware, `zonio_runtime 0.24.9` a 24 aktivních rodin `FW/zrfw/`

> [!NOTE]
> Statický report [latest-project-metrics.md](file:///D:/workspace/zonio_app/tools/reports/latest-project-metrics.md#L46-L48) z července uvádí `zonio_runtime 0.9.0` a 16 rodin. Živý kód k dnešku obsahuje **`zonio_runtime 0.24.9`** ([library.properties](file:///D:/workspace/zonio_app/FW/zrfw/zonio_runtime/library.properties#L1-L11)) a **24 aktivních `zrfw` rodin** napříč 6 SoC.

- **Jádro `zonio_runtime 0.24.9`:** AES-128-CTR + 16B HMAC-SHA256 s per-unit noncí v2 (`deviceId = chipId`), Dual-RX migrací a peer kanálem `<topic>@<chipId>` ([zrt_security.h](file:///D:/workspace/zonio_app/FW/zrfw/zonio_runtime/src/zonio_runtime/zrt_security.h#L9-L95), [zrt_peer_link.h](file:///D:/workspace/zonio_app/FW/zrfw/zonio_runtime/src/zonio_runtime/zrt_peer_link.h#L6-L131)); adaptivní TX counter v EEPROM `1400..1415`; podepsaný RSA-2048 Minimal-OTA Boot `ZONIO-OTA-SIG-v1` ([zrt_ota.h](file:///D:/workspace/zonio_app/FW/zrfw/zonio_runtime/src/zonio_runtime/zrt_ota.h#L6-L62), ověřen na HW ESP8266, S2, C6); `zrt_radio_guard` + L2 síť `zrt_espnow_fallback` v3 (`AUTHORITY`/`EDGE`, 400ms sweep — na HW zatím `UNTESTED`, v C++ twinu 24/24); binární `zrt_faststream` (`zn/fast/<chipId>/<stream>`).

| SoC (`FW/zrfw/`) | Aktivní rodiny (nejnovější verze) | Fyzická čidla, sběrnice a aktuátory | HW stav |
| --- | --- | --- | --- |
| **`esp8266`** (D1 Mini) | `weather/veml_bme` (`v28`), `weather/bme280_only` (`v5`), `d1_relay/light_switch` (`v3`), `d1_relay/simple_button` (`v4`), `base_validation` (`v6`) | I2C (`BME280` + `VEML7700`), relé `D1`, dotykové tlačítko `D2` | Ověřeno na HW (`DP1`, relé) |
| **`ESP32`** (WROOM / D1) | `grow_led_controller` (`v4`), `ambient_light_controller` (`v1`), `heatpump_air_air` (`v1`) | 0–10 V PWM (`GPIO16/17/25`), 3× relé, RS-485 Modbus (`UART`), dry-contact vstupy, ESP-NOW lux | `grow_led` ověřen; `heatpump`/`ambient` piny `[PROVISIONAL]` |
| **`exp32s2`** (Lolin S2 Mini) | `gate_probe` (`v8`), `radar` (`v5`), `oscilloscope` (`v2`), `pwm_tester` (`v2`), `boiler_controller` (`v1`), `hvac_controller` (`v1`) | USB-CDC konzole + HTTP kurýr, UART `LD2402/2404` 24 GHz radar, 12b ADC + `faststream`, 6× PWM měřicí vstup, blokovaná relé | `gate_probe`, `radar`, `oscilloscope`, `pwm_tester` HW; `boiler`/`hvac` `[PROVISIONAL]` |
| **`esp32s3`** (S3 Zero / N16R8) | `blind_controller` (`v1`), `csi_node` (`v1`), `hrv_controller` (`v1`) | Blokovaná relé žaluzií (`GPIO3/4`), 802.11 CSI sensing + RGB `GPIO48`, 2× EC fan 25 kHz PWM + tacho | `blind` a `csi_node` HW; `hrv` `[PROVISIONAL]` |
| **`esp32c3`** (C3 SuperMini) | `weather` (`v4`), `solax_cloud_bridge` (`v1`), `gt_probe` (`v4`), `contact_sensor` (`v1`) | Time-muxed dual I2C (`BME280`+`VEML7700` na `8/9` + `SSD1306` OLED na `4/5`), HTTPS Solax/OTE klient, SPI `ST7735` 1.8" TFT, reed kontakt | `weather` a `gt_probe` HW; `contact` `[PROVISIONAL]` |
| **`esp32c6`** (C6 DevKitC-1 16M) | `config_gate` (`v4`), `hatchery` (`v5`), `greenhouse_vent` (`v1`) | AP+STA provisioning hub + ESP-NOW `AUTHORITY`; 6× LEDC PWM + 1× relé + `SSD1306` + `SSD1309` + `DS3231` + `TinyOW` `DS18B20`; EC fan + tacho | `config_gate` a `hatchery` HW; `greenhouse_vent` `[PROVISIONAL]` |

### 1.3 HIL Bench, IoT Backend, Supervisoři a Znalostní vrstva
- **HIL Bench:** USB kurýr `gate_probe v8` na S2 Mini CDC (`serial-send.ps1 -Cdc` → `STATUS` / `AP GET /form.json` / `AP POST /save` se zavírací sekvencí `RTS↑ → DTR↓ → RTS↓` — [probe_console_policy.h](file:///D:/workspace/zonio_app/FW/zrfw/exp32s2/gate_probe/v8/probe_console_policy.h#L11-L66)) a trvale otevřený `serial-logger.js` (`:3006`) bránící DTR resetům CH340/CH343 ([bench-environment-recovery](file:///D:/workspace/zonio_app/.agents/skills/bench-environment-recovery/SKILL.md#L14-L28)).
- **IoT Backend:** Node.js [server.js](file:///D:/workspace/zonio_app/vanilla_v1.11/src/server/server.js#L1-L46) (`:3000` HTTPS, 17 bloků, SQLite WAL `mqtt_data.db` / `controllers.db` / `users.db`, Socket.IO + `/fast`, `/api/runtime/metrics`, GET-only loopback proxy `/api/ai-bridge/v1/*`) a paralelní Rust port ([IMPLEMENTATION_STATE.md](file:///D:/workspace/zonio_app/rust/doc/IMPLEMENTATION_STATE.md#L3-L61), `:8081` HTTP / `:8444` TLS, 11 crates, 9/9 parita hlavního API, zatím bez `/api/ai-bridge/v1*`).
- **Dva supervisoři a 100+ nástrojů:** [zonio-stack.js](file:///D:/workspace/zonio_app/tools/stack/zonio-stack.js#L79-L145) řídí životní cyklus procesů (`dev`, `sim`, `bench`), zatímco [pool-supervisor.js](file:///D:/workspace/zonio_app/tools/agents/pool-supervisor.js#L1-L87) (s [pool-monitor.js](file:///D:/workspace/zonio_app/tools/agents/pool-monitor.js#L59-L120)) řídí agentní okna (`claude` / `agy`, strop `maxWorkers=2`, kvóty 5h/týden, `gpu.lock` a `alarms.jsonl` nad `pool.py`). Znalostní vrstvu tvoří `wiki/` + `tools/rag/rag-query.js` + C/C++ `code-graph.js` ([tools/INDEX.md](file:///D:/workspace/zonio_app/tools/INDEX.md#L187-L196)).

---

## Část II — Architektura čtecí integrace (Realita 1: Zonio Lab)

### 2.1 Jednosměrný tok dat a oddělení životního cyklu (`zonio_integrace.md` + `D-019` + `D-043`)

1. **Simulace běží normálně v `npm` / Node bez Unity:** Experiment (pro první milník [run-grow-led-soak.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/run-grow-led-soak.mjs#L1-L40) s read-only mostem `:4174`, případně lab `server.mjs` na `:4173` spouštěný přes `npm` / `zonio-stack.js`) běží samostatně na pozadí. Otevření, zavření nebo pád Unity či `.js` zobrazovače nijak nemění běh, hodiny ani výstup simulace.
2. **Nulový zápis z `what_if` a Unity (`D-019`, `D-043`):** Backend `what_if` ([WorkshopServerHost.cs](file:///D:/workspace/what_if/src/WhatIf.Workshop.Server/WorkshopServerHost.cs#L197-L260), `127.0.0.1:5280`) používá vůči Zoniu **výhradně HTTP `GET` a read-only čtení dokončených stop na disku**. Žádné `POST /ai/v1/control`, žádné přepočítávání hraničních koeficientů z 3D scény do simulace, žádné přepínání času z klienta. Fyziku experimentu (2uzlová RC tepelná zóna + model světla PPF→PPFD→lux v `viz/world/`) i čas řídí Zonio; kolize a gravitace v Unity běží pouze lokálně při `1×` pro pohyb pozorovatele dílnou (`D-043`).
3. **Jeden čtecí kontrakt, dva lehké zobrazovače (žádné WebView):** Tentýž read-only povrch backendu `what_if` krmí jak **nativní Unity UI panel + 3D pracovní stůl v Dílně** (s tlačítkem otevírajícím původní Zonio dashboard v systémovém prohlížeči), tak **lehký samostatný `.js` zobrazovač**.

```mermaid
flowchart LR
    subgraph Zonio["Zonio Sim v npm (Autorita běhu, času a fyziky)"]
        Runner["run-grow-led-soak.mjs / server.mjs (:4174 / :4173)"]
        Twins["C++ fw_twin_grow_led.exe + fw_twin_weather.exe + RC World"]
        Traces["Uložené stopy & souhrny běhů (JSONL / manifesty)"]
        OrigDash["Původní Zonio Dashboard (:3000 / :4173 v prohlížeči)"]
        Runner <--> Twins
        Runner -->|"zápis stopy"| Traces
    end

    subgraph Pool["Ticket Pool & Dohled (Autorita práce a review)"]
        TaskPool["task_pool.json + events.jsonl + alarms.jsonl"]
    end

    subgraph WIBackend["Backend what_if — WhatIf.Workshop.Server (:5280, jen ČTENÍ)"]
        Poller["ZonioReadObserver (GET snapshot/events/summary + detekce kurzoru)"]
        Archive["Čtečka dokončených běhů a stavu poolu (read-only)"]
        Proj["Projekce /v0/zonio/* + WS /v0/events"]
        Poller --> Proj
        Archive --> Proj
    end

    subgraph Viewers["Zobrazovače (žádný zápis do simulace)"]
        Unity["Unity Dílna (nativní uGUI panel + 3D stůl + NPC automat)"]
        JsView["Lehký .js zobrazovač (HTML + Canvas + WS, bez bundlu)"]
    end

    Runner -->|"HTTP GET /ai/v1/{health,snapshot,events,summary,runs}"| Poller
    Traces -->|"read-only po skončení běhu"| Archive
    TaskPool -->|"read-only stav ticketu / WAIT_USER"| Archive
    Proj -->|"HTTP JSON + WS"| Unity
    Proj -->|"HTTP JSON + WS"| JsView
    Unity -.->|"Application.OpenURL (jen odkaz)"| OrigDash
    JsView -.->|" <a href> (jen odkaz)"| OrigDash
```

---

### 2.2 Čtecí kontrakt `backend what_if <- Zonio sim` a obnova po znovupřipojení

#### A. Co backend `what_if` čte ze Zonia (upstream)
Modul registrovaný v `ModuleRegistry` (`role: "zonio-observer"`, aktivní pouze v profilu Reality 1; v Realitě 2 se nenačítá) periodicky čte ze sdíleného povrchu [bridge-read-api.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/bridge-read-api.mjs#L156-L202):

1. `GET /ai/v1/health` (`1 Hz`): ověření živosti procesu, aktivní `run.runId`, seznam `mounted` instancí, stav `world` (`worldId`, `state`, `simTimeSec`) a rychlý součet `problems.total`.
2. `GET /ai/v1/snapshot?fields=run,instances,world,home&etag=<lastEtag>` (při startu/resyncu bez `etag`, dále s `etag`): pokud se projektovaná stabilní pole nezměnila, Zonio vrátí jen `{ "changed": false, "etag": "..." }` ([bridge-read-api.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/bridge-read-api.mjs#L144-L151)).
3. `GET /ai/v1/events?since=<lastEventId>&limit=500` (`2–4 Hz` během aktivního měření): inkrementální proud událostí pro časové řady (`PWM %`, `lux`, `teplota °C`) a kauzální přechody.
4. `GET /ai/v1/summary?since=<runStartCursor>`: serverový souhrn četností (`counts.bySeverity`, `counts.byKind`, posledních 10 `warn+` problémů) bez nutnosti stránkovat celou historii.
5. `GET /ai/v1/runs` + read-only čtení výsledkového JSONu a stop na disku (`temp/grow-led-v4-soak/` / `runs/`): umožní Dílně po ranním zapnutí zobrazit i experimenty, které proběhly a skončily v noci bez běžícího procesu ([zonio_integrace.md](file:///D:/workspace/what_if/tmp/zonio_integrace.md#L22)).
6. Read-only čtení stavu ticketu (`task_pool.json`, `agent_pool/events.jsonl`, `alarms.jsonl`): mapuje stav práce (`in_progress`, `review`, `blocked`, `WAIT_USER`) vedle stavu samotného `runId`.

#### B. Stavový automat obnovy po znovupřipojení (řešení pasti `eventsSince`)
Protože `bus.eventsSince(since)` v [event-bus.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/event-bus.mjs#L77-L81) při neznámém `eventId` tiše vrátí začátek kruhového bufferu (`startIdx = 0`), `ZonioReadObserver` v `WhatIf.Workshop.Server` parsuje pořadové číslo `evt_(\d+)` (stejný princip jako v [ai-bridge-routes.js](file:///D:/workspace/zonio_app/vanilla_v1.11/src/server/ai-bridge-routes.js#L155-L216)) a vynucuje 5 explicitních přechodů `syncMode`:

| Zjištěný stav při pollování | Podmínka detekce | Akce backendu `what_if` a signál pro klienty |
| --- | --- | --- |
| **`CONTIGUOUS`** | `payload.runId == knownRunId` a `firstSeq == lastSeq + 1` (nebo `events` prázdné) | Připojí nové body do vyrovnávací paměti křivek, posune `lastEventId`, vyšle inkrementální delta rámec. |
| **`CURSOR_EVICTED`** *(propadlý kurzor)* | `payload.runId == knownRunId`, ale `firstSeq > lastSeq + 1` nebo `firstSeq <= lastSeq` | **Zákaz slepého navázání křivky.** Zvýší `gapCount`, zahodí neúplný mezikus, okamžitě zavolá plný `GET /ai/v1/snapshot` + `/ai/v1/summary`, vloží do série explicitní značku mezery (`quality: "gap"`) a klientům pošle `resyncRequired: true`. |
| **`NEW_RUN`** *(nový běh)* | `payload.runId != knownRunId` | Archivuje předchozí `runId` do seznamu posledních běhů, vyčistí živé pole vzorků, stáhne plný `snapshot` nového běhu a na WS vyšle událost `zonio-run-changed`. |
| **`FINISHED_ARCHIVE`** *(běh skončil)* | Živý port neodpovídá / hlásí konec, ale na disku je uzavřený souhrn a stopa `runId` | Načte finální metriky, verdikt a downsample časové osy ze souboru běhu (`connectionState = "archived"`). |
| **`UPSTREAM_OFFLINE`** *(výpadek)* | Timeout / `ECONNREFUSED` na `:4174`/`:4173` a žádný nový uzavřený běh | Ponechá poslední známé `runId` se stavem `connectionState = "offline"` a `staleSinceUtc`; **nikdy** nevydává odpojení za klidový zdravý stav. |

#### C. Kontrakt běhu a projekce `/v0/zonio/*` z `WhatIf.Workshop.Server`
Bez úprav FW payloadů a bez migrace produkční SQLite DB ([zonio_integrace.md](file:///D:/workspace/what_if/tmp/zonio_integrace.md#L25)) jsou identita a provenance neseny na úrovni běhu; DTO dodržují konvenci protokolu v0 ([ProtocolModels.cs](file:///D:/workspace/what_if/src/WhatIf.Workshop.Server/ProtocolModels.cs#L11-L38) — `[Serializable]`, veřejná camelCase pole přímo čitelná přes Unity `JsonUtility` i prohlížečové `JSON.parse`):

- **`GET /v0/zonio/state`** (kompletní lehký snímek `< 4 kB` pro panel i NPC automat):
  - **Spojení a synchronizace:** `protocol: "v0"`, `connectionState` (`live | archived | offline`), `syncMode` (`contiguous | cursor_evicted | new_run | archive | offline`), `resyncRequired` (`bool`), `lastEventId`, `updatedUtc`, `dashboardUrl` (např. `https://localhost:3000/home.html` nebo `http://127.0.0.1:4173`).
  - **Metadata a provenance běhu:** `runId`, `mode` (`SIM | REPLAY | SHADOW | HIL`), `runtimeVersion` (`0.24.9`), `fwBuildSha` (SHA-256 `.exe` twinu z `fileProvenance` v [run-grow-led-soak.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/run-grow-led-soak.mjs#L54-L62)), `scenarioId`, `scenarioHash`, `seed`, `configHash`, `inputDatasetHash`, `simTimeSec` (`-1` pokud běh nemá virtuální čas), `simTick` (jen u krokovaného modelu).
  - **Stav prvního scénáře (Grow LED + weather + RC zóna):** `pwmPct`, `measuredLux`, `canopyTempC`, `ambientTempC`, `safetyMode`, `sampleQuality` (`ok | stale | fault | gap`), `warnCount`, `errorCount`, `verdict` (`RUNNING | PASS | FAIL | INCONCLUSIVE`).
  - **Stav poolu a herního automatu (`labActivityState`):** `idle | ticket_claimed | process_alive | measuring | waiting_user | offline`, `activeTicketId`, `pendingDecisionSummary`.
- **`GET /v0/zonio/series?sinceSeq=<n>&maxPoints=600`:** pole bodů `{ seq, tsWall, simTimeSec, pwmPct, measuredLux, canopyTempC, quality }` + `resetSeries: bool` (při `NEW_RUN` nebo `CURSOR_EVICTED`).
- **`GET /v0/zonio/runs`:** přehled posledních živých i dokončených běhů na disku včetně A/B porovnávacích dvojic (`baselineRunId`, `candidateRunId`, `verdict`, `evidencePath`).
- **`WS /v0/events`:** rozšiřuje stávající WebSocket ([WorkshopServerHost.cs](file:///D:/workspace/what_if/src/WhatIf.Workshop.Server/WorkshopServerHost.cs#L382-L396)) o zprávu `type: "zonio-state"` (throttlovanou na max `4 Hz` a posílanou jen při změně stavu/vzorku).

---

### 2.3 Dva zobrazovače nad stejným čtecím kontraktem

1. **Unity Dílna (`WhatIf.Workshop.Client` — nativní UI, žádné WebView):**
   - **Prostor dílny:** lokální dev scéna dílny (pracovní stůl experimentu v patře mrakodrapu nebo samostatná zkušební místnost nad `WhatIf.Workshop.dll`): vizuální kužel světla nad stolem plynule odráží čtené `pwmPct` / `measuredLux`, barevný indikátor zóny odráží `canopyTempC` a `safetyMode`.
   - **Nativní Unity UI panel (`uGUI` + `TextMeshPro`):** zobrazuje hlavičku `runId` + `fwBuildSha`, lehký čárový graf `PWM % / lux / °C` (jeden dynamický `Mesh` s předalokovaným polem vrcholů v `URP/Unlit` → 0 B GC alokací za snímek), počítadlo problémů, poslední verdikt (`PASS | FAIL | INCONCLUSIVE`), čekající rozhodnutí z poolu a tlačítko **`Otevřít Zonio Dashboard`** (`Application.OpenURL(state.dashboardUrl)`).
   - **Stavový automat postavy (NPC) a majáku u stolu ([zonio_integrace.md](file:///D:/workspace/what_if/tmp/zonio_integrace.md#L24)):** pět vizuálně nezaměnitelných stavů řízených výhradně z `labActivityState`:
     - `ticket_claimed` (příprava u stolu) ≠ `process_alive` (twiny namountované, čekání na vzorky) ≠ `measuring` (aktivní odběr dat) ≠ `waiting_user` (výrazná signalizace čekání na člověka v poolu) ≠ `offline` (výpadek spojení s benchem).
2. **Lehký `.js` zobrazovač (`WhatIf.Workshop.Server` statický endpoint `/viewer/`):**
   - Jeden čistý HTML soubor + jeden ES modul (`zonio-viewer.js`, `0` npm závislostí, `0` build kroků) servírovaný přímo z `http://127.0.0.1:5280/viewer/`.
   - Odebírá totožné `/v0/zonio/state`, `/v0/zonio/series`, `/v0/zonio/runs` a `WS /v0/events` jako Unity: kreslí `<canvas>` graf s vyznačením `gap` úseků při `CURSOR_EVICTED`, tabulku A/B srovnání dvou FW buildů, stav `labActivityState`, čekající review v poolu a klikací odkaz na původní Zonio dashboard.
   - Umožňuje okamžitý náhled na běžící či noční experiment bez spouštění Unity a slouží jako nezávislá referenční kontrola čtecího kontraktu.

---

## Část III — Realizační plán prvního milníku a brány na `i3-1215U / Intel UHD`

Cíl prvního milníku dle [zonio_integrace.md](file:///D:/workspace/what_if/tmp/zonio_integrace.md#L41-L55): **stejný experiment (Grow LED + weather twin) spustit v `npm` bez Unity, pozorovat jej v `.js` zobrazovači i v Unity Dílně, a z jeho uložené evidence rozhodnout v poolu** (cílový rozpočet přijatého worker ticketu **`3 USD`**, v pilotu vykazovat i rework a režii orchestrátora).

| Pořadí (dle `zonio_integrace.md`) | Rozsah práce | Akceptační a výkonové brány (`PASS / FAIL / INVALID RUN`, měřeno na `i3-1215U / Intel UHD`) |
| --- | --- | --- |
| **1. Lokální baseline** | Read-only sjednocení tabulky zdrojů pravdy (aktivní větve a SHA v `zonio_app`, `what_if`, `race_game`; aktivní lokální backend; přesné limity a zámky v `zonio-stack.js` vs. `pool-supervisor.js`; ověření cesty `run-grow-led-soak.mjs` → JSONL stopa → čtecí port `:4174` → pool review). | Tabulka cest, verzí a vlastníků stavů doložená reálnými logy; přesně určené soubory, odkud číst `claim`, heartbeat, výsledek běhu a `WAIT_USER`. |
| **2. Jeden opakovatelný experiment (bez Unity)** | Použití existujícího [run-grow-led-soak.mjs](file:///D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/run-grow-led-soak.mjs#L1-L40) (`grow_led_controller v4` + `weather` twin + světelný/tepelný model) s deterministickým exportem vstupů, manifestem (`runId`, SHA binárky, hash scénáře/konfigurace) a A/B diff vyhodnocením dvou FW buildů v `npm`. | • **A/A brána:** dva běhy téže binárky projdou v předem stanovené toleranci.<br>• **Diskriminace (`test-the-test`):** uměle vnesená chyba regulace nebo ztracený senzorový vstup skončí `FAIL` / `INCONCLUSIVE`, nikdy `PASS`.<br>• **Izolace souběhu:** dva souběžné běhy mají oddělené `runId`, MQTT prefixy, `FWTWIN_CHIP_ID`, NVS soubory, porty `:4174+` a výstupní složky; výstupem je kompaktní JSON souhrn s lokátorem plné JSONL evidence. |
| **3. Čtecí adaptér, `.js` zobrazovač a Unity Dílna** | Read-only `ZonioReadObserver` + `/v0/zonio/*` ve `WhatIf.Workshop.Server`, lehký `.js` zobrazovač `/viewer/` a nativní `uGUI` panel + 3D pracovní stůl + 5stavový automat v Unity Dílně (s odkazem na původní Zonio dashboard). | • **Nezávislost životního cyklu:** start, zavření i `kill` Unity nebo `.js` zobrazovače uprostřed běhu neovlivní PID twinů, `runId` ani stopu experimentu.<br>• **Obnova po znovupřipojení:** 4 automatické testy (`CONTIGUOUS`, přetečený ring buffer `CURSOR_EVICTED` s vynuceným `snapshot` resyncem, přechod na `NEW_RUN`, načtení `FINISHED_ARCHIVE` po skončení běhu).<br>• **Výkon na `i3-1215U / Intel UHD` (`1080p`):** změřit P95 frametime (cíl `≤ 16.7 ms` — *návrh, nezměřeno*; baseline holého patra WI-015 je `4.3–4.5 ms`), peak RAM, `0` neomezeně rostoucích GC alokací grafu, CPU/síťovou režii streamu a latenci `tsWall (událost v Zonio) -> zobrazení v .js i v Unity`. |
| **4. Evidence pro pool a review** | Napojení výsledkového JSONu (`runId`, build SHA obou verzí FW, metriky, pokrytí) do `outbox`, `review` a ruční fronty `pool.py`; promítnutí čekajícího rozhodnutí z poolu do `.js` zobrazovače i panelu v Unity Dílně. | • Odlišný dopad `PASS`, `FAIL` a `INCONCLUSIVE` na review v poolu.<br>• Idempotence: opakované načtení téhož `runId` nezaloží duplicitní práci.<br>• Neblokování: čekající fyzický test nezastaví nezávislé virtuální tickety.<br>• Dohledatelnost: reviewer z ticketu otevře přesné vstupy, binárky, metriky i stopu běhu; vykázána skutečná cena ticketu vůči cíli `3 USD`. |

---

## Část IV — Později, samostatné briefy (mimo první milník)

Tyto oblasti jsou z prvního milníku záměrně vyčleněny, aby nerozšiřovaly první řez před ověřením čtecí smyčky:

1. **SHADOW → fyzický bench HIL → Real-to-Sim kalibrace (`ESP32 + VEML7700`):** pasivní záznam odezvy na reálném kusu s opakovatelným světelným podnětem, kalibrace malého počtu parametrů (např. offset a zpoždění) s oddělenou validační sadou, reportování latence a chybějících vzorků vedle chyby v luxech, a exkluzivní zámek stanice vázaný na zařízení, binárku, konfiguraci a `runId` s povinným lokálním safe-stavem aktuátorů ([zonio_integrace.md](file:///D:/workspace/what_if/tmp/zonio_integrace.md#L49-L53)). Teprve poté motor s enkodérem, USB `gate_probe` kurýr a fyzické OTA.
2. **Srovnání Git trunků Zonia a migrace Zonia na `pool.py`:** vyřešení 4 rozjetých větví v `zonio_app` ([git-trunk-drift-20260902/BRIEF.md](file:///D:/workspace/zonio_app/vanilla_v1.11/v1.11_workplan/agent_pool/shared/git-trunk-drift-20260902/BRIEF.md#L16-L38)) a případný přechod ze starého `agent-pool.js` / `OPEN_TASKS.md` na multi-repo `task_pool.json` + `pool.py` pod `pool-supervisor.js`.
3. **Blender MCP šasi (`bpy` → GLB) a 3D skládání jednotek:** statický `hardware_bom.v1.json`, procedurální krabičky se `SOCKET_*` uzly (`origin: "original"` dle `D-005`) a runtime načítání přes `GLTFast` + `ModMaterialGenerator` bez rebuildu klienta (`D-006`).
4. **Planetární počasí, syntetické senzory, Linux/ARM terminál a kamera/LiDAR:** jednosměrný export kalibrovaného ozáření (`UTC`, souřadnice, `W/m²` vs. `lux`) na vstup Solax/Home Simu, srovnání WSL2 vs. Linux server s měřením RAM/startu na `i3-1215U`, a případný syntetický senzor ze scény až pro scénář s explicitně určeným vlastníkem času ([zonio_integrace.md](file:///D:/workspace/what_if/tmp/zonio_integrace.md#L22-L27)).

---

## Část V — Otevřené otázky k rozhodnutí (po lokální baseline)

1. **Vlastnictví a umístění dev buildu Dílny (Realita 1):** Má dev scéna a čtecí UI Zonio Labu žít v samostatném `.asmdef` uvnitř `D:\workspace\race_game` vedle stávající Dílny WI-015, nebo v odděleném lokálním Unity projektu na `D:` (s ohledem na privátní politiku NightRaceru v [project-policy.json](file:///D:/workspace/race_game/.planning/race-game/project-policy.json))?
2. **První autorita `runId` a čtecí cesta:** Potvrdit `simulace/fw_twin_cpp/viz/run-grow-led-soak.mjs` (s read-only mostem `:4174` a JSONL stopou na disku) jako první autoritu `runId`, a zda má `WhatIf.Workshop.Server` číst přímo loopback `:4174`/`:4173`, nebo jít přes autentizovaný read-only proxy `/api/ai-bridge/v1/*` na hlavním Zonio backendu (`vanilla_v1.11` `:3000`, případně doportovat read proxy do `rust/` `:8081`)?
3. **Minimální záznam pro opakování scénáře a tolerance A/A brány:** Stačí pro Krok 2 kombinace fixního scénáře (`grow-led-v4-feasible.json` + seed + počáteční NVS/stav RC zóny + SHA-256 FW binárky), a jaké numerické tolerance (`lux`, `°C`, odezva `PWM %` vůči wall-clock MQTT jitteru) mají tvořit práh `PASS` vs. `INCONCLUSIVE`?
4. **Brána pro přechod na fyzický test (`ESP32 + VEML7700` v Kroku 5):** Jaký verdikt v poolu opravňuje k odemknutí fyzické měřicí stanice — postačí zelené A/B porovnání v simulaci schválené reviewerem ticketu, nebo vždy explicitní ruční schválení `WAIT_USER`?
