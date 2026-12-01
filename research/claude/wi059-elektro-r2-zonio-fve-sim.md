# WI-059 — Elektro R2: Plán upgradu FVE v Zonio sim (více měničů, master/slave, stringy/MPPT, baterie, kompatibilita Cloud mocku a Home Sim)

- **Datum:** 2026-12-01
- **Ticket:** `WI-059` (Elektro R2, navazuje na `WI-058` / R1 a `decisions/USER_DECISIONS.md:297-318`)
- **Rozsah:** Research bez zásahu do kódu (`D:/workspace/zonio_app` pouze čteno; implementace patří do **zonio lane** až po tomto researchi).
- **Závazné označení hodnot:** Každé číslo bez vlastního měření v tomto repu nebo bez výrobního/normového zdroje je označeno **`návrh, nezměřeno`**. Rozpory mezi zdroji jsou uvedeny s oběma citacemi.

---

## 1. Audit současného stavu v `zonio_app` (read-only)

### 1.1 `solax_project` — fyzika a server (`D:/workspace/zonio_app/vanilla_v1.11/solax_project/`)

1. **Jediný měnič a skalární PV model (`simulator.js:5-31,163-169`):**
   - `SolaxSimulatorV5` drží jediný objekt `this.config` s jedním polem (`pv_p_peak_kw: 6.0`, `pv_efficiency: 0.95`, `pv_azimuth: 180`, `pv_tilt: 35`) a jedinou baterií (`battery_capacity_kwh: 10.0`, `battery_max_power_kw: 5.0`, `battery_min_soc: 10.0`, `battery_max_soc: 98.0`, `battery_efficiency: 0.95`, `simulator.js:7-22`).
   - `calculatePOA()` (`simulator.js:59-108`) počítá ozáření roviny panelů pro jedinou orientaci (`pv_azimuth`, `pv_tilt`), `step()` (`simulator.js:164-170`) násobí `pv_p_peak_kw` jediným `shadeFactor` z `shading_rules` (`simulator.js:124-140`) a vrací jediný agregát `pv_power_w`, `load_power_w`, `battery_power_w`, `battery_soc`, `grid_power_w` (`simulator.js:212-221`).
   - Chybí rozklad na MPPT/stringy (`vdc`, `idc`, `powerdc`), třífázové veličiny (`L1–L3`), EPS/backup větev, paralelní měniče (Leader/Follower) i přepočet podle `workMode` / `exportLimit` / HDO.
2. **Smyčka a neaktivní ovládání v `server.js` (`server.js:53-87,315-452`):**
   - `CONFIG` (`server.js:53-63`) má plochou konfiguraci jediného měniče.
   - `mqtt.subscribeToControl()` (`server.js:73-87`) při příjmu `workMode` pouze zapíše do konzole s komentářem `not fully implemented in Sim V5 Physics yet` (`server.js:77`).
   - `CloudClient.fetchConfig()` (`server.js:338-347`) existuje, ale v `startSimulationLoop()` (`server.js:378-452`) se **nevolá**, takže `setWorkMode`, `setExportLimit`, `setChargeMode`, `setTOU` ani `setManualMode` z Cloud mocku (`3003`) fyziku simulátoru vůbec neovlivňují.
   - `startSimulationLoop()` (`server.js:402-406`) přičítá spotřebu `appliances.getConsumption()` až **po** `sim.step()` prostým odečtením od `state.grid_power_w` (`state.grid_power_w -= applianceLoad`), čímž obchází bateriovou bilanci (baterie na přidanou zátěž spotřebičů nereaguje).
3. **MQTT bridge (`mqtt-bridge.js:22-68`):**
   - Publikuje plochá témata pod `zonio/solax/simulator/` (`state`, `power/pv`, `power/grid`, `power/battery`, `power/load`, `battery/soc`, `acpower`, `feedinpower`, `soc`, `mqtt-bridge.js:27-46`) a odebírá `zonio/solax/simulator/control` a `/settings` (`mqtt-bridge.js:53-55`).
4. **Mock SolaX Cloud API (`versions/v7/cloud_server.js` na portu `3003`):**
   - Drží jediný `SYSTEM_STATE` (`cloud_server.js:72-143`), jediný `VALID_TOKEN` a jediný `VALID_SN` (`cloud_server.js:144-145,154-169`).
   - `POST /internal/datalog` (`cloud_server.js:418-466`) přijímá pouze 7 skalárů (`pv_power`, `load_power`, `grid_power`, `battery_power`, `soc`, `gen_total`, `load_total`), znaménko baterie převádí přes `physicsToCloudBattery()` (`versions/v7/battery-convention.js:17-21`: physics `+charge/-discharge` → cloud `-charge/+discharge`).
   - Pole stringů jsou jen umělé půlení (`d.powerdc1 = Math.floor(pv / 2); d.powerdc2 = pv - d.powerdc1`, `cloud_server.js:441-442`), `powerdc3..4` jsou vždy `0` (`:104`), `vdc1..2`/`idc1..2` jsou statické výchozí hodnoty (`:102-103`), stejně tak `veps1..3`, `ieps1..3`, `peps1..3` (`:132-135`) a `POST /api/v2/meter/getRealtime` vrací statické `[200, 210, 190]` (`cloud_server.js:319-330`).

### 1.2 Home Sim a bojler (`D:/workspace/zonio_app/simulace/home/`)

- **Dvojí energetická cesta v `zonio_app` (důležitý nález):**
  - Bojler byl `2026-07-25` přesunut ze `solax_project/simulator.js` do `simulace/home/runtime/boiler-physics.js` (`simulator.js:289-291`, `boiler-physics.js:5-9`).
  - `simulace/home/runtime/home-sim-engine.js:1262-1362` má dnes vlastní čistou energetickou smyčku (`energy-model.js:5-160`), která si sama počítá `pvW` z počasí, `energyModel.dispatch()` a `deferrableAllowanceW` pro bojler (`home-sim-engine.js:1300-1327`) a publikuje telemetrii jednotky `pvBridge` pod sandbox prefix `zonio/sim/virtual_house` (`home-sim-engine.js:56,1330-1360`, `mqtt-sandbox-publisher.js:17-18`).
  - Naproti tomu `solax_project/appliances.js:7-13` už bojler nemá (zůstal jen `ev_charger` na `zonio/ev_charger/set`) a o stavu bojleru v `simulace/home` neví.

---

## 2. Cílové požadavky podle R1 (`WI-058`) a manuálů SolaX

Zdroje: `research/claude/wi058-elektro-r1-fve-backup.md:53-131` a stažené manuály v `artifacts/tmp/solax-manuals/`.

1. **Vlastnictví (`USER_DECISIONS.md:303`, D1–D3; `wi058-elektro-r1-fve-backup.md:55-60`):**
   - Fyzika PV polí/stringů, baterie, SOC, bilance fází `L1–L3`, EPS, vazební stykač, ATS a HDO `N 0%` přechází do **Elektro služby What If** (C# vedle `WhatIf.Workshop.Server`).
   - `solax_project/versions/v7/cloud_server.js` zůstává **Cloud API fasádou** kompatibilní s klienty Zonio a reálným FW (`solax_cloud_bridge`).
   - Bojler zůstává v **Home Sim** (`simulace/home/`) jako spotřebič připojený přes MQTT/HTTP.
2. **SolaX X3-Hybrid G4 master/slave bez paralel boxu (`solax-kb-parallel-solution.txt:181-218,233-248,260-273,307-345`):**
   - **Max. 3 měniče** (`Internal ATS`, `External ATS = Disable`, `solax-kb-parallel-solution.txt:181-188,235`; modelové řady `5–15 kW`, max. `45 kW` při 3× 15 kW). *(Rozpor se staršími zdroji uvádějícími až 5 měničů je zaznamenán v `wi058-elektro-r1-fve-backup.md:89`.)*
   - **Povinná shoda:** stejný výkonový model všech měničů (`:207-211`), stejný typ a počet baterií připojených ke každému měniči (`:212-216`), stejná verze FW (`ARM ≥ V1.18`, `DSP ≥ V1.19`, `:202-206`).
   - **Role a měření:** 1× `Leader` (Master) připojený přímo na jediný `Meter/CT` (`:293-295,307-310`), 1–2× `Follower` (Slave) připojený přes CAN (`Leader CAN2 → Follower 1 CAN1 → Follower 2 CAN1`, `:284-292`). Odpojení CAN bez přepnutí do `Free` vyvolá `Parallel Fault` (`:327-330`).
   - **Přepínání EPS:** `< 10 ms` pro Internal ATS (`x3-hybrid-g4-product.txt:398,427-428,455-456`), přetížitelnost EPS `200 % / 10 s` (`:397`).
3. **MPPT a stringy X3-Hybrid G4 (`x3-hybrid-g4-product.txt:410-557`):**
   - Každý měnič má **2 MPPT trackery** (`180–950 V`):
     - Modely `10–12 kW`: `2 (1/1)` stringy na MPPT, max. proud `16 A / 16 A` (`x3-hybrid-g4-product.txt:412-417,440-445`).
     - Modely `15–30 kW`: `2 (2/1)` stringy na MPPT, max. proud `28 A / 16 A` (`x3-hybrid-g4-product.txt:468-473,496-501`).

---

## 3. Plán změn pro zonio lane (`solax_project` + `simulace/home`)

Níže je strukturovaný plán změn pro **zonio lane** (bez zápisu z `what_if`), rozdělený do 5 oblastí. Každý bod nese vazbu na stávající kód v `zonio_app` a na kontrakt R1 (`WI-058`).

### 3.1 Konfigurace více měničů a paralelního režimu (`simulator.js`, `server.js`)

| Oblast / soubor v `zonio_app` | Současný stav | Plánovaná změna v zonio lane | Závislost na R1 (`WI-058`) |
| --- | --- | --- | --- |
| `solax_project/server.js:53-63` (`CONFIG`) | Plochá konfigurace 1 měniče (`pv_p_peak_kw: 6.0`, `battery_capacity_kwh: 10.0`). | Přidat pole `inverters[]` (1–3 ks bez paralel boxu dle `solax-kb-parallel-solution.txt:235`): `{ id, sn, modelKw, role: "leader" \| "follower" \| "free", parallelGroup: { enabled, mode: "internal_ats", canConnected: true }, strings: [...] , battery: { ... } }`. Zachovat zpětnou kompatibilitu při absenci `inverters[]` (automaticky vytvoří 1 `leader`). | `wi058 §2` (limit 3 měničů, shoda modelu a baterií). |
| `solax_project/simulator.js:5-52,142-222` (`SolaxSimulatorV5`) | Počítá jeden skalární krok pro 1 měnič. | **Varianta A (lokální Zonio fallback / Realita 1 bez What If):** Rozšířit `SolaxSimulatorV5` o iteraci přes `inverters[]` a agregaci `leader + followers` (sdílený limit `Meter/CT` na Leaderu, rozdělení požadavku na výkon mezi stejné měniče, simulace `Parallel Fault` při `canConnected === false && role === 'follower'`). **Varianta B (přepojeno na R1 `E-SOLAX`):** `server.js` v `startSimulationLoop()` deleguje krok přes `POST /v0/electro/fve/step` (`wi058 §1.3 bod 4`) na `WhatIf.Workshop.Server` a pouze distribuuje výsledek do MQTT/WS/Cloud mocku. | `wi058 §1.3` (`POST /v0/electro/fve/step`, `E-FVE`, `E-SOLAX`). |
| `solax_project/server.js:73-87,338-347,378-452` | `CloudClient.fetchConfig()` se nevolá; MQTT `/control` jen loguje; spotřebiče se odečítají až po `sim.step()`. | 1. V každém kroku (nebo periodicky) číst `GET /internal/config` a předávat `settings` (`workMode`, `exportLimit`, `minSOC`, `targetSOC`, `gridCharge`, `manualMode`) do fyziky / `POST /v0/electro/fve/step`.<br>2. Spotřebu `appliances.getConsumption()` (+ externí zátěž z Home Sim) předávat **před** výpočtem kroku (`load_w`), aby na ni správně reagovala baterie i export limit. | `wi058 §1.3 bod 2` (`GET /internal/config`, priorita HDO `N 0%` nad Cloud API). |

### 3.2 Stringy a MPPT (`simulator.js`, `cloud_server.js`)

1. **Datový model stringů per měnič (`návrh, nezměřeno` pro konfigurační schéma):**
   - Nahradit globální `pv_p_peak_kw`, `pv_azimuth`, `pv_tilt`, `shading_rules` (`simulator.js:8-11,124`) polem `mppts[]` (2 MPPT na měnič dle `x3-hybrid-g4-product.txt:414,470`) s vnořenými `strings[]`: `{ id, mpptIndex: 1|2, kWp, azimuthDeg, tiltDeg, vmpNominalV, vocNominalV, shadingRules[] }`.
2. **Výpočet DC vstupů (`simulator.js:59-108,164-170`):**
   - `calculatePOA()` volat pro každý string zvlášť podle jeho `azimuthDeg`, `tiltDeg` a `shadingRules[]`.
   - Pro každý MPPT tracker sečíst DC výkon připojených stringů, omezit proudem `maxCurrentA` (`16 A` nebo `28 A` dle modelu `x3-hybrid-g4-product.txt:417,473`) a napěťovým oknem `180–950 V` (`:413`), čímž vzniknou reálné hodnoty `vdc1/2`, `idc1/2`, `powerdc1/2` (místo umělého dělení `pv / 2` v `cloud_server.js:441-442`).
   - Pokud má měnič připojené 2 MPPT, `powerdc3/4` zůstávají `0` (X3-Hybrid G4 má 2 MPPT); při agregovaném pohledu za více měničů lze v Cloud API buď vracet telemetrii per `sn`, nebo mapovat součet podle výběru v §3.4.

### 3.3 Baterie: sdílená vs. per měnič

| Aspekt | Reálný SolaX X3-Hybrid G4 (`solax-kb-parallel-solution.txt`) | Návrh pro Zonio sim (`zonio lane`) |
| --- | --- | --- |
| **Fyzické zapojení** | Každý paralelní měnič má vlastní bateriový vstup; výrobce striktně vyžaduje **stejný typ a počet baterií na všech měničích** (`solax-kb-parallel-solution.txt:212-216`). | **Výchozí režim (`per_inverter`, doporučeno):** každý měnič v `inverters[]` má vlastní stav baterie (`soc`, `battery_energy_kwh`, `maxPowerKw`, `efficiency`), konfigurace vynucuje shodu kapacity/typu při `parallelGroup.enabled === true`. |
| **Sdílená logická baterie** | X3-Hybrid G4 bez externího paralelního BMS boxu nepodporuje sdílení jednoho bateriového stacku mezi více měniči (`solax-kb-parallel-solution.txt:212-216`). | **Volitelný režim (`shared_virtual`, `návrh, nezměřeno`):** pouze jako zjednodušený konfigurační přepínač (`batteryTopology: "per_inverter" \| "shared_virtual"`) pro abstraktní scénáře, výchozí musí být `per_inverter`. |
| **Vyrovnávání a reportování** | Leader koordinuje nabíjení/vybíjení přes CAN, aby se SOC větví udržovalo vyrovnané. | Při nabíjení/vybíjení rozdělit požadavek rovnoměrně (nebo proporcionálně k dostupné kapacitě/headroomu) mezi měniče; do agregovaného Cloud/MQTT reportu vracet celkový `batPower` (součet) a průměrný `soc` + per-měnič detaily. |

### 3.4 Kompatibilita Solax Cloud mocku (`versions/v7/cloud_server.js`)

Zásada z `USER_DECISIONS.md:303` (D1) a `wi058 §1.2`: veřejné SolaX Cloud v2 endpointy (`cloud_server.js:285-399`) a znaménková konvence `physicsToCloudBattery()` (`battery-convention.js:17-21`) musí zůstat **plně zpětně kompatibilní** pro `ai-bridge-solax-routes.js` a reálný FW `solax_cloud_bridge`.

1. **Rozšíření `POST /internal/datalog` (`cloud_server.js:418-466`):**
   - Zachovat všechna stávající povinná pole (`pv_power`, `load_power`, `grid_power`, `battery_power`, `soc`, `gen_total`, `load_total`).
   - Přidat volitelná pole (`návrh, nezměřeno`):
     - `strings`: `{ vdc1, idc1, powerdc1, vdc2, idc2, powerdc2, ... }` — pokud přijde, přepíše umělé půlení `pv / 2` (`cloud_server.js:441-442`).
     - `phases`: `{ vac1..3, iac1..3, pac1..3, fac1..3 }` — propíše se do `SYSTEM_STATE.data` (`:107-112`) i do `POST /api/v2/meter/getRealtime` (`phasePower`, `:325` místo statických `[200, 210, 190]`).
     - `eps`: `{ active, veps1..3, ieps1..3, peps1..3, epsfreq }` — propíše se do `SYSTEM_STATE.data` (`:132-135`).
     - `ats`: `{ couplingContactorClosed, atsSource, hdoLimitPct }` — pro dohled a Admin UI (`GET /`, `GET /api/internal/state`).
     - `inverters[]`: pole per-měnič stavů (`sn`, `role`, `acpower`, `batPower`, `soc`, `powerdc1`, `powerdc2`, `faultCode`), uložené v `SYSTEM_STATE.inverters` (indexováno dle `sn`).
2. **Podpora více `sn` na Cloud API (`cloud_server.js:231,285-330`):**
   - `POST /api/v2/dataAccess/realtimeInfo/get`: pokud klient pošle `wifiSn` / `sn` odpovídající konkrétnímu měniči z `SYSTEM_STATE.inverters`, vrátit data toho měniče (s převodem baterie přes `physicsToCloudBattery`); bez `sn` nebo s `VALID_SN` (Leader) vrátit agregovaný pohled celé elektrárny (zachová chování stávajících klientů bez změny).
   - `POST /api/v2/deviceManage/*` (`:337-399`): příkazy na paralelní soustavě se aplikují na `Leader` nastavení (`SYSTEM_STATE.settings`) a rozdistribuují se do `GET /internal/config` (`:469-471`).
3. **Zachování MQTT témat (`mqtt-bridge.js:27-46`):**
   - Zachovat stávající témata `zonio/solax/simulator/state`, `/power/pv`, `/power/grid`, `/power/battery`, `/power/load`, `/battery/soc`, `/acpower`, `/feedinpower`, `/soc` jako agregát soustavy.
   - Přidat nová témata (`návrh, nezměřeno`): `zonio/solax/simulator/inverters/<sn>/state` a `zonio/solax/simulator/eps/state`.

### 3.5 Kompatibilita s Home Sim a bojlerem (`simulace/home/`)

V `simulace/home/` existuje vlastní energetický model (`energy-model.js:122-160`, `home-sim-engine.js:1262-1362`) oddělený od `solax_project` (`appliances.js`). Při upgradu FVE a napojení na R1 elektro službu je nutné obě strany sladit tak, aby bojler viděl reálný přetok soustavy a FVE viděla reálný odběr bojleru:

1. **Režim Realita 1 (Home Sim jako zdroj zátěže domu + bojleru):**
   - `home-sim-engine.js:1330-1345` publikuje spotřebu bojleru a domu (nebo ji vystaví přes HTTP stav) a `solax_project/appliances.js` (příp. adaptér `E-SOLAX`) ji odebere přes MQTT jako regulérní spotřebič zahrnutý **před** výpočtem kroku FVE (oprava `server.js:402-406`).
   - Zpětně `solax_project` / What If elektro služba publikuje přetok (`feedinpower` s konvencí `+export / -import`, jak očekává firmware bojleru dle `energy-model.js:229-230` a `home-sim-engine.js:1337-1339`), případně `home-sim-engine.js` dostane volitelný režim `externalPvSource` místo interního `energyModel.pvOutputW()`, aby v jednom scénáři neběžely dva odlišné PV modely současně.
2. **HDO / OR vazba na bojler (`USER_DECISIONS.md:304-306`, `wi058 §1.3`):**
   - V R1 (`WI-058`) spíná bojler kontakt `OR` / `BS` z elektroměru/HDO. V `zonio lane` musí MQTT/HTTP kontrakt umožnit blokování bojleru (signál `hdoBlocked` / `orAllowed`), který má v `boilerDecision()` (`simulace/home/runtime/device-models.js:321`) vyšší prioritu než přebytky z PV (kromě bezpečnostního termostatu).

---

## 4. Navrhovaný rozpad změn pro zonio lane (návaznost na R1 `E-FVE` / `E-SOLAX`)

1. **Z1 — Rozšíření `solax_project` konfigurace a `SolaxSimulatorV5` (`simulator.js`, `server.js`):** podpora `inverters[]` (1–3 ks master/slave), 2 MPPT + stringy na měnič, `per_inverter` baterie, zapojení `fetchConfig()` + `appliances` před krokem bilance.
2. **Z2 — Rozšíření `cloud_server.js` a `mqtt-bridge.js`:** rozšíření `POST /internal/datalog` o `strings`, `phases`, `eps`, `ats`, `inverters[]`, dynamický `meter/getRealtime`, volitelný výběr podle `sn` v `realtimeInfo/get`, nová MQTT témata per měnič a EPS při 100% zachování stávajících témat a `physicsToCloudBattery()`.
3. **Z3 — Přemostění Home Sim (bojler) ↔ `solax_project` / What If elektro služba:** napojení spotřeby bojleru z `simulace/home` do zátěže FVE a předání reálného `feedInW` + HDO/OR blokování zpět do `home-sim-engine.js`.
4. **Z4 — Přepojení na What If elektro službu (`E-SOLAX` z `WI-058`):** jakmile bude hotový `E-FVE` v `WhatIf.Workshop.Server`, `solax_project/server.js` v režimu What If deleguje fyzikální krok na `POST /v0/electro/fve/step` a plní `cloud_server.js` + MQTT.

---

## 5. Otevřené otázky a rozhodnutí pro uživatele (PD-001)

Žádné architektonické rozhodnutí patřící uživateli nebylo učiněno automaticky; níže jsou návrhy s doporučením:

1. **Topologie baterie v Zonio sim (`per_inverter` vs. `shared_virtual`, §3.3):**
   - *Fakt:* Oficiální SolaX KB (`solax-kb-parallel-solution.txt:212-216`) vyžaduje stejný typ a počet baterií připojených ke každému měniči zvlášť.
   - *Možnosti:* (A) Modelovat baterie striktně **per měnič** se shodnou konfigurací (v souladu s HW SolaX G4) — **doporučeno**; (B) Přidat i zjednodušený režim jedné sdílené logické baterie pro rychlé scénáře.
2. **Zdroj PV fyziky při současném běhu `solax_project` a `simulace/home` (§3.5):**
   - *Fakt:* `simulace/home/runtime/energy-model.js:5-160` dnes počítá vlastní PV/baterii nezávisle na `solax_project` (`port 3002`), přestože bojler už v `solax_project` není (`simulator.js:289-291`).
   - *Možnosti:* (A) Při společném běhu má autoritu PV/baterie `WhatIf.Workshop.Server` (resp. `solax_project`) a `home-sim-engine.js` přejde do režimu externího zdroje `feedInW` + publikuje spotřebu bojleru — **doporučeno**; (B) Nechat `home-sim-engine.js` používat vlastní `energy-model.js` jen pro izolované testy Home Sim bez `solax_project`.
3. **Zůstává lokální `SolaxSimulatorV5` po přepojení na What If elektro službu? (`USER_DECISIONS.md:303` D1, `wi058 §1.2`):**
   - *Možnosti:* (A) Po dokončení `E-FVE` a `E-SOLAX` nechat `SolaxSimulatorV5` pouze jako offline/standalone fallback v `zonio_app` a v propojeném běhu volat `WhatIf.Workshop.Server` — **doporučeno**; (B) Udržovat plnou paritu paralelní fyziky v obou (vyšší náklady na údržbu).
