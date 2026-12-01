# WI-058 — Elektro R1: FVE, backup/EPS SolaX master/slave bez paralel boxu, nn generátory a kontrakt elektro služby ↔ `solax_project`

- **Datum:** 2026-12-01
- **Ticket:** `WI-058` (navazuje na `WI-041`, `WI-042` a verdikty uživatele z `2026-11-28` a `2026-11-29` v `decisions/USER_DECISIONS.md`)
- **Rozsah:** Research (bez zásahu do kódu a bez úprav v `zonio_app`).
- **Závazné označení hodnot:** Každé číslo bez vlastního měření v tomto repu nebo bez normového/výrobního zdroje je označeno **`návrh, nezměřeno`**. Rozpory mezi zdroji jsou uvedeny s oběma citacemi.

---

## 0. Stažené oficiální zdroje SolaX (souhlas D-045, 2026-11-29)

Všechny soubory byly staženy `2026-12-01` do git-ignored adresáře `artifacts/tmp/solax-manuals/` na disku D: (`AGENTS.md`, PD-007):

1. **SolaX KB — X3 Hybrid G4 Parallel Solution:**
   - URL: `https://kb.solaxpower.com/solution/detail/2c9fa4148ceddee5018e6c58a9861da3`
   - Staženo: `2026-12-01` (`artifacts/tmp/solax-manuals/solax-kb-parallel-solution.html`, extrahováno do `solax-kb-parallel-solution.txt`)
2. **SolaX X3-Hybrid G4 Product Page & Technical Spec:**
   - URL: `https://www.solaxpower.com/our-products/x3-hybrid-g4.html`
   - Staženo: `2026-12-01` (`artifacts/tmp/solax-manuals/x3-hybrid-g4-product.html`, extrahováno do `x3-hybrid-g4-product.txt`)
3. **SolaX X3-Hybrid G4 Series User Manual V7 (EN):**
   - URL: `https://www.solaxpower.com/uploads/file/x3-hybrid-g4-series-user-manual-v7-en.pdf`
   - Staženo: `2026-12-01` (`artifacts/tmp/solax-manuals/x3-hybrid-g4-series-user-manual-v7-en.pdf`)

Lokální důkaz ČEZ Distribuce PPnn (platnost od `1. 9. 2025`, VP_B od `1. 8. 2026`, citováno dle `decisions/USER_DECISIONS.md:306`):
- `D:/workspace/what_if/artifacts/tmp/cez-ppnn/pripojovaci_podminky_nn.txt`
- `D:/workspace/what_if/artifacts/tmp/cez-ppnn/schema_5.txt`
- `D:/workspace/what_if/artifacts/tmp/cez-ppnn/vp_b_pripojovaci_podminky.txt`

---

## 1. Bod (a): Kontrakt elektro služba What If ↔ `solax_project`

### 1.1 Současný stav v `zonio_app` (read-only audit)

V `D:/workspace/zonio_app/vanilla_v1.11/solax_project/` dnes běží dvě oddělené Node.js služby a příbuzný Home Sim:

1. **Fyzikální simulátor + lokální REST/WS/MQTT (`server.js` na portu `3002`, `simulator.js` `SolaxSimulatorV5`):**
   - `simulator.js:5-22`: jediný měnič (`pv_p_peak_kw: 6.0`, `battery_capacity_kwh: 10.0`, `battery_max_power_kw: 5.0`, `battery_min_soc: 10.0`, `battery_max_soc: 98.0`, `battery_efficiency: 0.95`), `SunCalc` pro polohu Slunce (`simulator.js:64`), sezónní zátěž a stínění.
   - `server.js:91-194`: REST endpointy `/health`, `GET /api/status`, `GET|POST /api/config`, `POST /api/control` (`start|stop|update_speed`), `GET|POST /api/appliances`, `DELETE /api/appliances/:id`.
   - `server.js:224-308`: vestavěné Mock Cloud route `/api/cloud/register`, `/api/cloud/command`, `/api/cloud/local-creds`, `/portal/software/upload_data`.
   - `server.js:444-448`: Socket.IO událost `sim:update`, publikace do MQTT přes `mqtt-bridge.js` (`zonio/solax/simulator/state`, `/power/pv`, `/power/grid`, `/power/battery`, `/power/load`, `/battery/soc`, `/acpower`, `/feedinpower`, `/soc` — `mqtt-bridge.js:27-46`; odběr `/control` a `/settings` — `mqtt-bridge.js:51-56`) a upload na `CLOUD_URL = http://localhost:3003` (`server.js:315,319-336`).
2. **Mock SolaX Cloud API (`versions/v7/cloud_server.js` na portu `3003`):**
   - `versions/v7/cloud_server.js:263-278`: `GET /health`, `GET /api/internal/state`, `GET /api/internal/credentials`.
   - `versions/v7/cloud_server.js:285-330`: veřejné SolaX Cloud v2 čtecí endpointy (s `authCheck` a 5min cache `CACHE_DURATION_MS` na `realtimeInfo/get`): `POST /api/v2/dataAccess/realtimeInfo/get`, `POST /api/v2/meter/getRealtime`, plus legacy `GET /proxyApp/proxy/api/getRealtimeInfo.do` (`:403`).
   - `versions/v7/cloud_server.js:337-399`: ovládací endpointy: `POST /api/v2/deviceManage/setWorkMode`, `setExportLimit`, `setChargeMode`, `setTOU`, `setManualMode`.
   - `versions/v7/cloud_server.js:418-471`: interní device API mezi fyzikou a Cloud mockem: `POST /internal/datalog` (příjem `pv_power`, `load_power`, `grid_power`, `battery_power`, `soc`, `gen_total`, `load_total`), `GET /internal/config` (stažení `SYSTEM_STATE.settings`).
3. **Znaménková konvence (kritická hranice v `versions/v7/battery-convention.js:3-21`):**
   - Fyzikální engine (`simulator.js:194,206`): `battery_power_w > 0` = nabíjení, `< 0` = vybíjení; `grid_power_w > 0` = přetok (export), `< 0` = odběr (import) (`simulator.js:195,207`, `cloud_server.js:447-450`).
   - SolaX Cloud API (`cloud_server.js:123,434,454`): `batPower < 0` = nabíjení, `> 0` = vybíjení (převádí funkce `physicsToCloudBattery`).
4. **Home Sim (`D:/workspace/zonio_app/simulace/home/`):**
   - Bojler byl `2026-07-25` přesunut z `solax_project` do `simulace/home/runtime/boiler-physics.js` (`simulator.js:289-291`), komunikace se světem běží přes MQTT (`simulace/home/README.md:41,98,270`).

### 1.2 Cílové rozdělení vlastnictví (`USER_DECISIONS.md:303`, body D1–D3)

| Vrstva / doména | Vlastník po migraci | Zdroj |
| --- | --- | --- |
| Fyzika PV polí/stringů, baterie, SOC, bilance fází L1–L3, úbytky, jištění, vazební stykač, ATS, generátor, HDO `N 0%` | **Elektro služba What If** (C# vedle `WhatIf.Workshop.Server`) | `USER_DECISIONS.md:303` (D1, D2) |
| SolaX Cloud API fasáda (`/api/v2/dataAccess/realtimeInfo/get`, `/api/v2/deviceManage/*`, `authCheck`, 5min cache, `api:log`) | **`solax_project` (`cloud_server.js`)** — beze změny pro Zonio klienty / AI bridge | `USER_DECISIONS.md:303` (D1), `cloud_server.js:285-399` |
| Spotřebiče v domě (bojler, světla, zásuvky) | **Home Sim** (`simulace/home/`) jako spotřebič připojený přes MQTT/HTTP | `USER_DECISIONS.md:303` (D3), `simulator.js:289-291` |
| Zrychlení času v Realitě 1 vs `1:1` v Realitě 2 | Zonio sim vlastní čas Reality 1; What If server `1:1` v Realitě 2 (`D-019`, `D-043`) | `wi041-elektro-architecture.md:146-149` |

### 1.3 Návrh kontraktu API a DTO (kompatibilní s `cloud_server.js` i `WhatIf.Workshop.Server`)

V `WhatIf.Workshop.Server/WorkshopServerHost.cs:368-704` používá server konvenci `/v0/...` (JSON camelCase). Pro elektro službu a přepojení `solax_project` navrhujeme:

1. **Push/Poll telemetrie z Elektro služby → `solax_project` (`cloud_server.js`):**
   - **Zpětně kompatibilní adaptér (bez změny `cloud_server.js`):** Elektro služba (nebo tenký Node bridge v `solax_project`) volá stávající `POST http://localhost:3003/internal/datalog` s povinným převodem znaménka baterie přes physics konvenci (`+` nabíjení, `-` vybíjení), protože `cloud_server.js:434` volá `physicsToCloudBattery(battery_power)`.
   - **Rozšířené DTO v2 (`POST /v0/electro/fve/telemetry` / `POST /internal/datalog/v2`, `návrh, nezměřeno`):** pro více měničů (master + slave 1..N), po fázích (`pac1..3`, `vac1..3`, `iac1..3`), stav EPS (`veps1..3`, `ieps1..3`, `peps1..3`, `epsActive: bool`), stav vazebního stykače (`couplingContactorClosed: bool`), stav ATS (`atsSource: "grid" | "generator" | "isolated"`), stav HDO `N 0%` (`hdoLimitPct: 0 | 100`).
2. **Příkazy z Cloud API → Elektro služba:**
   - `cloud_server.js:337-399` ukládá nastavení do `SYSTEM_STATE.settings` (`workMode`, `minSOC`, `targetSOC`, `exportLimit`, `gridCharge`, `tou`, `manualMode`).
   - Elektro služba čte `GET http://localhost:3003/internal/config` (nebo odebírá MQTT `zonio/solax/simulator/control` a `/settings`, `mqtt-bridge.js:53-55`) a aplikuje je v dalším simulačním kroku.
   - **Propojení na HDO / ČEZ PPnn (`USER_DECISIONS.md:306,308`):** Příkaz `exportLimit` nebo `N 0%` z HDO kontaktu `K1` (`0 %` / `100 % Pi`) má v elektro solveru vyšší prioritu než uživatelský `workMode` z Cloud API (distributorův limit nepřekročitelný ze strany uživatele).
3. **MQTT kompatibilita (`mqtt-bridge.js:27-46`):**
   - Pro stávající Zonio widgety a Home Sim publikuje elektro služba (nebo `solax_project` adaptér) zachovaná témata `zonio/solax/simulator/state`, `/power/pv`, `/power/grid`, `/power/battery`, `/power/load`, `/battery/soc`, a nová témata pro paralelní měniče a EPS/ATS (`zonio/solax/simulator/eps/active`, `zonio/solax/simulator/inverters/<id>/state` — `návrh, nezměřeno`).
4. **Elektro endpointy ve `WhatIf.Workshop.Server` (`návrh, nezměřeno`):**
   - `GET /v0/electro/state` — agregovaný stav sítě budovy (NN přípojnice, trafa, generátory, ATS, FVE stringy/měniče, HDO/OR, zátěže).
   - `POST /v0/electro/fve/step` (pro Realitu 1 s řízeným časem ze Zonio sim: předá `simTimeIso`, `dtSeconds`, `irradianceWm2`, `externalLoadsW[]` a vrátí nový stav bez zásahu do hodin Reality 2).
   - `POST /v0/electro/commands` (s `idempotencyKey` dle vzoru `WorkshopServerHost.cs` / `wi041 §5.1`): přepnutí `workMode`, `exportLimit`, manuální test výpadku VN/trafa, test ATS.

---

## 2. Bod (b): C7 — SolaX master/slave bez paralel boxu (oficiální limity a chování)

Uživatel v `USER_DECISIONS.md:310,312` uvedl zkušenost výhradně se zapojením **master/slave bez paralel boxu**. Níže jsou ověřená fakta z oficiální dokumentace SolaX (`solax-kb-parallel-solution.txt`, staženo `2026-12-01`):

1. **Počet měničů bez paralel boxu (Internal ATS):**
   - **Max. 3 měniče** řady X3-Hybrid G4 (5–15 kW/ks, tedy max. 45 kW při 3× 15 kW) lze zapojit paralelně **bez** `X3-EPS Parallel Box G2` v režimu **Internal ATS** (`solax-kb-parallel-solution.txt:181-188,233-236`).
   - Při potřebě **4 až 10 měničů** (až 60 kW s `X3-EPS PBOX-60kW-G2` nebo až 150 kW s `X3-EPS PBOX-150kW-G2`) je **nutný externí Parallel Box** a nastavení `External ATS = Enable` (`solax-kb-parallel-solution.txt:189-200,237-241,255`).
   - *Zaznamenaný rozpor mezi zdroji:* Starší/jiné zdroje SolaX (např. Zendesk poznámky ke starším generacím) občas uvádějí až 5 měničů bez EPS paralel boxu, zatímco aktuální oficiální KB pro **X3-Hybrid G4** (`2c9fa4148ceddee5018e6c58a9861da3`, `solax-kb-parallel-solution.txt:181-184,235`) uvádí striktně **Up to 3 inverters** bez `X3-EPS Parallel Box G2`. Pro návrh v What If bereme limit **3 měniče** pro režim bez paralel boxu (přesně odpovídá i předběžnému zadání uživatele `2–3× 10–15 kW` v `USER_DECISIONS.md:311`).
2. **Povinné podmínky shody (jinak paralelní režim nefunguje):**
   - Stejná verze FW (`ARM ≥ V1.18`, `DSP ≥ V1.19` — `solax-kb-parallel-solution.txt:202-206,350-351`).
   - Stejný výkonový model všech měničů (`solax-kb-parallel-solution.txt:207-211`).
   - Stejný typ a počet baterií připojených ke každému měniči (`solax-kb-parallel-solution.txt:212-216`).
   - `X3 Matebox-advanced` není s paralelním řešením kompatibilní (`solax-kb-parallel-solution.txt:217-218`).
3. **Silové propojení a synchronizace (bez paralel boxu):**
   - **Grid porty:** 5žilový měděný kabel, striktní sled fází a nulového vodiče (`L1–L1`, `L2–L2`, `L3–L3`, `N–N`), všechny `PE` na nejbližší `E-BAR` (`solax-kb-parallel-solution.txt:246-248`). Špatný sled fází poškodí měnič (`:226`).
   - **EPS (backup) porty:** 4žilový měděný kabel mezi Leader a Follower měniči (`L1–L1`, `L2–L2`, `L3–L3`, `N–N`, `PE` na `E-BAR`) (`solax-kb-parallel-solution.txt:246-248`).
   - **Komunikace CAN:** Standardní síťové kabely `Leader CAN2 → Follower 1 CAN1`, `Follower 1 CAN2 → Follower 2 CAN1`. Elektroměr/CT se připojuje **pouze** k `Meter/CT` svorce **Leader** měniče (`solax-kb-parallel-solution.txt:260-273`). Pro Internal ATS lze volitelně použít `200A CT` (`:336-342`).
   - **Terminace a role:** `Leader/Master` se nastaví ručně na hlavním měniči, ostatní se přepnou na `Follower` automaticky; `Resistance Switch = ON` na **Leader** a **posledním Follower** měniči (`solax-kb-parallel-solution.txt:304-320`). Odpojení komunikace bez přepnutí Followera do `Free` vyvolá `Parallel Fault` a zastavení Followera (`:327-330`).
4. **Chování EPS / backup v režimu Internal ATS (bez paralel boxu):**
   - V nastavení měniče musí být `External ATS = Disable` (`solax-kb-parallel-solution.txt:185-187`).
   - Při výpadku sítě přepínají vnitřní relé měničů zálohovanou zátěž na EPS výstup; Leader koordinuje fázi/frekvenci a sdílení výkonu mezi Followery přes CAN.

---

## 3. Bod (c): Přepínací čas EPS vs. servery, koordinace backup ↔ generátory přes ATS a vazební stykač

### 3.1 Přepínací čas EPS vs. požadavek serverů a IoT

- **Oficiální údaj SolaX X3-Hybrid G4:** Přepínací čas do EPS (`Switchover time`) je **`< 10 ms`** (`x3-hybrid-g4-product.txt:398,427-428,455-456`), přetížitelnost EPS až `200 %` po dobu `10 s` (`:397`).
- **Důležité omezení z SolaX KB:** Čas `< 10 ms` platí pro **Internal ATS** (≤ 3 měniče bez paralel boxu). U řešení s externím `X3-EPS Parallel Box G2` SolaX výslovně uvádí `"but switching time is longer"` (`solax-kb-parallel-solution.txt:194-195`).
- **Srovnání se servery (`USER_DECISIONS.md:313`):**
  - Běžné serverové a ATX zdroje mívají hold-up time přibližně `16–20 ms` (1 perioda 50 Hz = `20 ms`; `návrh, nezměřeno` bez datasheetu konkrétního serverového zdroje), takže teoreticky `< 10 ms` EPS přepnutí udrží server v chodu.
  - **Provozní riziko:** Pokud dojde k fázovému skoku při přechodu, přetížení EPS větve nad limit, vybití baterie FVE nebo servisnímu vypnutí měniče (bypass), servery bez vlastní UPS spadnou.
  - **Architektonické doporučení pro What If:**
    - Světla a IoT mohou běžet přímo na EPS větvi SolaX (`< 10 ms`, max. 3 měniče bez paralel boxu).
    - Pro **servery** doporučujeme zařadit lokální **online/line-interactive UPS** na EPS větvi (0 ms přenos, filtrace a možnost údržby FVE bez výpadku serverů), případně nechat v elektro simulátoru nastavitelnou citlivost serverového racku (s UPS vs. bez UPS s rizikem pádu při > 10 ms nebo fázovém skoku).

### 3.2 Koordinace backup FVE ↔ NN generátory přes ATS a vazební stykač

Podle `USER_DECISIONS.md:303,308,310-313`:
- NN sekce mrakodrapu obsahuje **trafo 22/0,4 kV** + **záložní generátor** (~2–2,5 MVA dle E1, `návrh, nezměřeno`) + **4pólový ATS (SZN)** (E2) oddělující síť DS od generátoru.
- **Vazební stykač (`USER_DECISIONS.md:307-308`):** Odpojuje FVE od distribuční sítě při poruše/práci na VN (fail-safe).
- **Klíčové pravidlo koordinace FVE EPS ↔ Generátor:**
  1. **Oddělené zálohované a nezálohované sběrnice:**
     - **Zálohovaná větev EPS (FVE + baterie):** Napájí průběžně **osvětlení, servery a IoT** z EPS výstupu master/slave SolaX (3× 10–15 kW, bez paralel boxu).
     - **Hlavní NN větev (zbytek budovy):** Napájena přes **4pólový ATS** buď z trafa `22/0,4 kV`, nebo při výpadku DS ze **záložního generátoru**.
  2. **Zákaz paralelního chodu FVE Grid portu s generátorem (v1, `USER_DECISIONS.md:303` E3/E4):**
     - Standardní síťové/hybridní měniče na Grid vstupu nesmí dodávat přetoky do běžícího dieselgenerátoru (zpětný výkon poškodí AVR a motor generátoru) a kolísání frekvence/napětí generátoru vyvolá odpojení měniče síťovou ochranou.
     - Proto při přepnutí 4pólového ATS na **generátor** musí řídicí logika / **vazební stykač** držet **Grid vstup FVE rozpojený** (FVE zůstává v ostrovním **EPS režimu** pro světla + servery + IoT, zatímco generátor napájí zbytek NN budovy).
     - *Volitelná v2 varianta (k potvrzení uživatelem):* Pokud by při dlouhodobém výpadku DS došla baterie FVE a generátor běžel, muselo by přepojení zálohované větve na generátor proběhnout přes **další blokovaný 4pólový přepínač (EPS ↔ Generátor)** mimo Grid port SolaX, nikoliv paralelním připojením Grid portu na generátor.

---

## 4. Bod (d): Seznam implementačních ticketů a acceptance dle PD-009

Podle `USER_DECISIONS.md:314,326` zůstává rozpad implementačních ticketů navázán na `WI-041` §5.1 a výsledky R1–R3. Každý implementační ticket musí podle **PD-009** obsahovat živý outcome test (ne jen compile/unit test):

| Ticket | Název a rozsah | Závislosti | Acceptance dle PD-009 (outcome verifikace) |
| --- | --- | --- | --- |
| **E1** | **Elektro DTO, NN sekce (trafo 22/0,4 kV, generátor, 4p ATS) a deterministický backbone generátor** (`src/WhatIf.Workshop/**`) | R1–R3, validace uživatelem | Generátor pro `building.skyscraper.v0.json` vytvoří adresovatelné uzly (trafo, generátor, 4p ATS, vazební stykač, hlavní/EPS přípojnice, MTP + ZS + ELM + OR + HDO) s `id` a validním stromem napájení; unit + schema round-trip testy projdou. |
| **E2** | **Serverová autorita, elektro solver (TN-C→TN-S, cos φ, Jištění, HDO `N 0%`, ATS, vazební stykač) a `/v0/electro/*`** (`src/WhatIf.Workshop.Server/**`) | E1 | Živý test na spuštěném `WhatIf.Workshop.Server`: simulace výpadku VN/trafa sepne 4p ATS na generátor, rozpojí vazební stykač FVE Grid, udrží EPS větev bez zpětného proudu do generátoru; HDO `K1=0%` omezí FVE přednostně před Cloud nastavením; odpojení napájení HDO nechá `K1` rozepnuté (`fail-safe`). |
| **E-FVE** | **Fyzikální modul FVE master/slave (≤ 3 měniče bez paralel boxu, PV pole, baterie, EPS < 10 ms)** v elektro službě (`src/WhatIf.Workshop.Server/**`) | E2 | Živý test na spuštěném serveru: 3× 15 kW SolaX master/slave bez paralel boxu sdílí zátěž na EPS větvi, při výpadku DS přepne do EPS v simulovaném čase `< 10 ms` (servery s UPS drží, bez UPS hlásí případné přetížení/výpadek), `POST /v0/electro/fve/step` deterministicky krokuje pro Realitu 1. |
| **E-SOLAX** | **Přepojení `solax_project` na elektro službu What If** (adaptér do `cloud_server.js` `/internal/datalog` a `/internal/config` + MQTT témata `zonio/solax/simulator/*`; `solax_project` zůstává Cloud API fasádou; práce v zonio lane) | E-FVE, R2 | Živý integrační test: `cloud_server.js` přijme telemetrii z What If elektro služby se správnou znaménkovou konvencí baterie (`+` vybíjení / `-` nabíjení v Cloud API), `POST /api/v2/dataAccess/realtimeInfo/get` vrací aktuální SOC/výkon a `setWorkMode`/`setExportLimit` se projeví v dalším kroku elektro služby. |
| **E3** | **Unity interaktivní editor komponent, svorek, tras a měřicích nástrojů** (`engine-unity/WhatIf/Assets/Scripts/Workshop/**`) | E2 | Živý play-mode / CLI scénář v Unity: hráč v Dílně vidí přípojnice, ATS, FVE rozvaděč a kabelové trasy, zapojí svorku nebo nasimuluje měření (multimetr / sled fází / `Zs` / RCD) a stav se propíše přes `/v0/electro/*`. |
| **E4** | **Volitelné napojení na Zonio Lab (Realita 1)** (`ZonioUnitRegistry.cs`, bez porušení `D-043`) | E2, E3 | Živý test v profilu `modules.reality1.v0.json`: namapovaná jednotka Zonio Lab čte napájecí/síťový stav z `/v0/electro/state` bez zásahu What If serveru do autority času nebo FW Zonio sim. |

---

## 5. Otevřené otázky a rozhodnutí pro uživatele (PD-001)

Žádné rozhodnutí patřící uživateli nebylo učiněno automaticky; níže jsou návrhy s doporučením:

1. **UPS pro servery za `< 10 ms` SolaX EPS (bod c):**
   - *Fakt:* SolaX X3-Hybrid G4 Internal ATS (≤ 3 měniče bez paralel boxu) má katalogový přepínací čas **`< 10 ms`**, což je pod typickým hold-up časem serverového zdroje (`16–20 ms`, `návrh, nezměřeno`), ale při přetížení, vybití baterie nebo servisním odpojení měniče servery spadnou.
   - *Možnosti:* (A) Na EPS větvi přidat pro serverové racky lokální **online UPS** (0 ms + bypass pro údržbu) — **doporučeno**; (B) Spoléhat čistě na `< 10 ms` EPS bez UPS.
2. **Dlouhodobý výpadek DS + vybitá baterie FVE vs. běžící generátor (bod c):**
   - *Možnosti:* (A) V `v1` zálohovaná EPS větev zůstává přísně oddělena od generátoru (jakmile dojde baterie FVE a nesvítí slunce, EPS vypadne; nula rizika zpětného proudu) — **doporučeno pro v1**; (B) Přidat v `v2` pomocný 4pólový přepínač `EPS ↔ Generátor` za měniči pro nouzové převzetí zálohované větve generátorem (nikoliv přes Grid port SolaX).
3. **Rozpor limitu měničů bez paralel boxu (3 vs. 5) a 45 kW strop pro mrakodrap (bod b):**
   - *Fakt:* Oficiální SolaX KB pro **X3-Hybrid G4** uvádí max. **3 měniče** bez `X3-EPS Parallel Box G2` (max. 45 kW při 3× 15 kW).
   - *Otázka:* Stačí pro zálohovanou větev (světla + servery + IoT) strop **3× 15 kW = 45 kW** bez paralel boxu, nebo bude mrakodrap potřebovat `X3-EPS Parallel Box G2` (až 10 měničů / 150 kW, ale s delším přepínacím časem a povinnou UPS pro servery)? **Doporučení:** Pro `v1` držet 3× 15 kW bez paralel boxu (přesně dle zkušenosti uživatele) + UPS pro servery.
4. **Potvrzení rozpadu `E1`–`E4`, `E-FVE`, `E-SOLAX` (bod d):**
   - Schválení uvolnění prvních implementačních ticketů po dokončení souvisejících researchů R2 (`WI-059`) a R3.
