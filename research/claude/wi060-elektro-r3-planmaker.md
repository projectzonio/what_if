# WI-060 — Elektro R3: `plan_maker` ↔ elektro DTO, 3D trasy, výpočet délek ve službě a rozhraní pro AI agenty

**Stav:** Research (`WI-060`), bez produkčního kódu (`zonio_app` pouze čteno). Implementace v `zonio_app` (zonio lane) i `what_if` (`E-planmaker` / `E1`–`E2`) navazuje na kontrakty `WI-041` a R1 (`WI-058`).  
**Třídy důkazů (`.planning/what-if/docs/research-rules.md:7-12`):** `[V]` ověřeno v kódu/zdroji v této relaci (`path:řádky`), `[O]` návrh / odhad / nezměřeno (`návrh, nezměřeno`).

---

## 1. Shrnutí výchozího stavu a ověřené chyby v `plan_maker` `[V]`

`plan_maker` (`D:/workspace/zonio_app/simulace/plan_maker/`) je samostatný Node.js/Express 2D editor elektroinstalace a půdorysů na portu `5177` (`D:/workspace/zonio_app/simulace/plan_maker/server.js:7`, `docs/README.md:7`). Podle rozhodnutí uživatele (`decisions/USER_DECISIONS.md:316,319`) zůstává `plan_maker` **2D editor a vizuál v Zonio**, zatímco **3D výpočty délek a elektro fyzika** patří do backend elektro služby `What If` (`C#` vedle `WhatIf.Workshop.Server`, `decisions/USER_DECISIONS.md:303`); `what_if` a `plan_maker` sdílejí formát dat.

### 1.1 Ověřená struktura formátu `plan-editor-v2` `[V]`

Zdroj: `D:/workspace/zonio_app/simulace/plan_maker/public/modules/01-state.js:3-23,65-119`, `05-interactions.js:35-66,81-110`, `zonio-modern-house-4plus1.plan-editor.json:1-638`.

| Pole kořene JSON | Typ a obsah | Poznámka z kódu |
| --- | --- | --- |
| `version` | `2` | Pevné číslo verze (`01-state.js:67`). |
| `defaultSymbolSize` | `number` (`1`) | Výchozí měřítko symbolu (`01-state.js:30,68`). |
| `sourceName` | `string` | Název zdrojového PDF/SVG (`01-state.js:69`). |
| `symbols[]` | `{ id, type, x, y, rot, size, connector: { angle, length }, name, meta? }` | `type` z `SymbolRegistry`: `socket1`, `socket3`, `switch1`, `switch5`, `switch6`, `switch7`, `light`, `switchboard` (`symbol-loader.js:6-16`). `connector` je jediný pro celý symbol (`01-state.js:21-23,83-87`). `meta` nese `{ room, class, fw }` (`zonio-modern-house-4plus1.plan-editor.json:18-22`). |
| `routes[]` | `{ id, circuitId, kind: 'link'\|'supply', name?, points: [{ x, y, symbolId? }], segmentKinds?: string[] }` | 2D polyline v px; napojený bod má `symbolId` a ukládá `symbol.x, symbol.y` (`05-interactions.js:54-60`, `01-state.js:88-93`). |
| `circuits[]` | `{ id, name, color }` | Pouze vizuální seskupení tras bez jištění, fází a vazby na rozvaděč (`01-state.js:26,75`, `05-interactions.js:84`). |
| `activeCircuitId`, `activeRouteKind` | `string` | Stav editoru (`01-state.js:73,76`). |
| `masks[]` | `{ id, x, y, w, h }` | Krycí masky půdorysu (`01-state.js:72`, `05-interactions.js:75`). |
| `materialSettings` | `{ metersPer100px, socketHeightM, switchHeightM, lightHeightM, switchboardHeightM, linkRouteHeightM, supplyRouteHeightM, switchboardDropM, wastePercent }` | Výšky odvozené globálně podle typu symbolu a druhu trasy (`01-state.js:3-15`). |

### 1.2 Ověřené chyby v `09-material.js` a `server.js` `[V]`

1. **Průběžný přístroj počítá jen 1 svislý úsek místo 2 (`public/modules/09-material.js:107,136-149`):**  
   Funkce `routeMaterialSegments` udržuje množinu `countedDevices = new Set()` (`09-material.js:107`). Když trasa prochází přes průběžný přístroj (`nextSymbol`), podmínka `!countedDevices.has(nextSymbol.id)` (`09-material.js:144`) přičte `deviceExtraMeters(settings, nextSymbol, kind)` (`|routeHeight - symbolHeight|`, `09-material.js:162-167`) **jen jednou**, ačkoli u průběžného napojení kabel z trasy k přístroji sestoupí a pak vystoupá zpět do trasy (2 svislé úseky; 1 úsek má jen koncový přístroj větve). Navíc pro počáteční bod `i === 1` (`prevSymbol`) je natvrdo předáno `'link'` (`09-material.js:137`) bez ohledu na skutečný `kind` úseku.
2. **Pevný `switchboardDropM` (`3 m`) nezávislý na výšce rozvaděče/trasy (`public/modules/09-material.js:130-134`, `01-state.js:9,11-12`):**  
   Při prvním styku úseku se symbolem `switchboard` se přičte pevná konstanta `numberOr(settings.switchboardDropM, 3)` (`09-material.js:131`), ignoruje se `switchboardHeightM` (`0 m`), `supplyRouteHeightM` (`3 m`), `linkRouteHeightM` (`0.5 m`) i případná výška rozvaděče; navíc pojistka `!switchboardDropAdded` způsobí, že při opětovném přivedení/odvedení k rozvaděči se další svislý úsek nepřičte.
3. **Chybějící přechod výšky trasy přívod (`3 m`) → propoj (`0.5 m`) (`public/modules/09-material.js:125-126,151-157,162-167`):**  
   `routeLengthM` počítá jen 2D rovinnou vzdálenost `Math.hypot(b.x - a.x, b.y - a.y) * metersPerPixel` (`09-material.js:154`). Když trasa přechází z `kind === 'supply'` (`supplyRouteHeightM = 3 m`) na `kind === 'link'` (`linkRouteHeightM = 0.5 m`), nikde se nepřičítá svislý přechod `|3 - 0.5| = 2.5 m`.
4. **Rozdíl bodu trasy vs. konektoru (`05-interactions.js:54-56` vs. `09-material.js:176-193`):**  
   `addRoutePoint` ukládá do `route.points` souřadnice středu symbolu `{ x: hitSymbol.x, y: hitSymbol.y, symbolId: hitSymbol.id }` (`05-interactions.js:55`), ale `routePointPosition` pro výpočet délky nahrazuje bod polohou `connectorPosition(symbol)` posunutou o `connector.length * size` (`09-material.js:177-193`).
5. **Rozbitá cesta `rootDir` v `server.js` (Upgrade 5):**  
   - **Zjištěný rozpor citací řádku:** `decisions/USER_DECISIONS.md:324` a brief `WI-060` uvádějí `server.js:8`, kdežto `research/gemini/zonio-lab-reality1-20261126.md:29` i přímé čtení `D:/workspace/zonio_app/simulace/plan_maker/server.js:8-9` potvrzují, že na řádku `8` je `publicDir` a chybná cesta `const rootDir = path.resolve(__dirname, '..', '..', 'v1.11');` leží na **řádku `9`**.  
   - Důsledek `[V]`: `DEFAULT_HOME_PLAN_DIR` (`server.js:12-15`), `/pdfjs` (`server.js:26`), `/jspdf` (`server.js:27`), `/api/plan-maker/plans/default-home` (`server.js:34-42`), `/api/plan-maker/export/default-home/plan-editor-v2` (`server.js:45-54`) a `/api/plan-maker/export/default-home/home-3d` (`server.js:57-101`) ukazují do neexistujícího `../../v1.11` místo `../../vanilla_v1.11` (kde reálný soubor leží: `D:/workspace/zonio_app/vanilla_v1.11/v1.11_workplan/agent_pool/projects/virtual_house/plan_editor/zonio-modern-house-4plus1.plan-editor.json`).

---

## 2. Obousměrné mapování `plan-editor-v2` ↔ elektro DTO (`WI-041`) `[O]`

Cílem Upgradu 1 a 4 je zajistit, aby výkres z `what_if` (`ElectroComponentDef`, `ElectroTerminalDef`, `ElectroRouteSegmentDef`, `ElectroCableDef` z `research/claude/wi041-elektro-architecture.md:35-79`) šel otevřít a upravit v `plan_maker`u a naopak bez ztráty dat. DTO v `WhatIf.Workshop` dodržují konvenci `[Serializable]` camelCase tříd bez slovníků (`research/claude/wi041-elektro-architecture.md:33`).

### 2.1 Souřadnicová transformace 2D ↔ 3D `[V]` + `[O]`

- `plan-editor-v2` používá 2D canvasové pixely `(x_px, y_px)` s osou `y` dolů a měřítkem `metersPer100px` (`01-state.js:5`). Po Upgradu 2 mají body tras i výšku `z_m` v metrech (`návrh, nezměřeno`).
- `WhatIf.Workshop` používá lokální souřadnice v metrech: `x` = východ, `z` = sever, `y` = výška nahoru od `0` (`BuildingModel.cs:26-90` citováno v `wi041-elektro-architecture.md:14`; `PROTOCOL-v0.md:17`).
- **Transformace (`[O]`):** pro definovaný počátek půdorysu `(originX_px, originY_px)` a výšku patra `floorElevationM`:
  - `whatIf.x = (plan.x - originX_px) * (metersPer100px / 100)`
  - `whatIf.z = -(plan.y - originY_px) * (metersPer100px / 100)` (invertovaná osa Y canvasu nebo dle orientace půdorysu `planOrigin`)
  - `whatIf.y = floorElevationM + plan.z_m`
  - Aby byla transformace přesně vratná, `plan-editor-v2` (rozšířený na v2.1 / v3 nebo volitelným blokem `workshopMeta`) uchová `buildingId`, `floorIndex`, `originX_px`, `originY_px`, `metersPer100px`.

### 2.2 Tabulka obousměrného mapování entit `[O]`

| `plan-editor-v2` (vstup/výstup v `plan_maker`) | Elektro DTO (`WI-041`, `wi041-elektro-architecture.md:35-79,117`) | Směr `plan-editor-v2` → `Electro*` | Směr `Electro*` → `plan-editor-v2` |
| --- | --- | --- | --- |
| **`symbols[]`** (`id, type, x, y, z?, rot, size, name, meta`) | **`ElectroComponentDef`** (`componentId, catalogId, domainMask, origin, placement, lifecycleState, ratedVoltageV, ratedCurrentA, terminals[]`) | `id` → `componentId`; `type` + `meta.class` → `catalogId` (mapovací tabulka níže); `x, y, z` → `placement.{x,y,z}`; `rot` → `placement.yawDeg`; `meta.fw` → vazba na `ZonioUnitDescriptor` (`wi041:88`); `origin = "player"` nebo `"zonio-linked"` | `componentId` → `id`; `catalogId` → `type` (přes reverzní tabulku + fallback ikona); `placement.{x,y}` → `x, y`; `placement.y - floorElevationM` → `z`; `placement.yawDeg` → `rot`; `catalogId, domainMask, mountSurface, parentComponentId, rated*` uložit do `symbol.electro` (zachová round-trip) |
| **`connector`** (`{ angle, length }`) + nový **`terminals[]`** (Upgrade 4) | **`ElectroTerminalDef`** (`terminalId, domain, poleRole, direction, nominalVoltageV, maxCrossSectionMm2, maxConductors`) | Starší 2D plán bez `terminals[]`: z `type` se vygeneruje výchozí sada svorek (např. `socket1` → `L_in, N_in, PE, L_out, N_out, PE_out`, viz §2.3) a `connector` určí společnou 2D pozici vstupního bodu. Nový model: každá svorka v `symbol.terminals[]` se mapuje `1:1` na `ElectroTerminalDef`. | Každý `ElectroTerminalDef` se promítne do `symbol.terminals[]`; pro 2D kreslení se z `placement`/svorek odvodí jeden vizuální `connector { angle, length }` (zpětná kompatibilita se starým rendererem). |
| **`routes[].points[]`** (`{ x, y, z?, symbolId?, terminalId? }`) | **`ElectroRouteSegmentDef`** (`routeId, kind, scope, buildingId, floorIndex, start(x,y,z), end(x,y,z), widthMm, heightMm, maxFillPct`) | Každý sousední pár `(points[i-1], points[i])` vytvoří geometrický `ElectroRouteSegmentDef` (3D úsečka; bez `z` se použije `linkRouteHeightM`/`supplyRouteHeightM` jako fallback). Průchod přes symbol bez přerušení generuje svislé stoupací/klesací segmenty k výšce svorky. | Každý `ElectroRouteSegmentDef` aktuálního patra (`floorIndex`) se promítne do 2D polyline bodů v `routes[]`; `start.y`/`end.y` se uloží jako relativní `z` bodu nad podlahou patra. |
| **`routes[]`** (`id, circuitId, kind, cableSpecId?, cores?`) | **`ElectroCableDef`** (`cableId, origin, cableSpecId, conductorMaterial, crossSectionMm2, insulationType, installationMethod, routeSegmentIds[], lengthMeters, cores[], ampacityA, ...`) | Jedna pojmenovaná trasa (nebo přiřazený kabel v trase podle Upgradu 4) vytvoří `ElectroCableDef` s odkazem na `routeSegmentIds[]` a `cores[]` (`poleRole`, `sourceComponentId/TerminalId`, `targetComponentId/TerminalId`). | `ElectroCableDef` se přiřadí k odpovídající `route` přes `routeSegmentIds` (sdílený žlab = více kabelů sdílejících segmenty trasy, viz Upgrade 4). |
| **`circuits[]`** (`id, name, color` + nové `switchboardId, breakerSpec, rcdSpec, phase`) | **Vývod v rozvaděči (`ElectroComponentDef` s `parentComponentId`)** | Každý `circuit` odpovídá jističi/vývodu (`parentComponentId = switchboardId`) s `ratedCurrentA`, charakteristikou (`B/C`), `rcd` a přiřazenou fází (`L1/L2/L3/3P`). | Vývodové jističe uvnitř rozvaděče se seskupí do `circuits[]` se stabilním `id`, názvem, barvou a parametry jištění. |

### 2.3 Mapování typů symbolů `plan_maker` ↔ `catalogId` a svorek `[V]` + `[O]`

| `symbol.type` (`symbol-loader.js:6-16`) | `catalogId` (`[O]` návrh) | Výchozí svorky `ElectroTerminalDef` (`[O]` návrh, nezměřeno) |
| --- | --- | --- |
| `switchboard` | `switchboard-main` / `switchboard-floor` | Přívod `L1_in, L2_in, L3_in, N_in, PE` (`PEN` u TN-C) + dynamické vývodové svorky dle `circuits[]` |
| `socket1` | `socket-1f-16a` | `L_in, N_in, PE_in` + průchozí `L_out, N_out, PE_out` (`maxConductors = 2` nebo dvojitá svorka) |
| `socket3` | `socket-3f-16a` / `socket-3f-32a` | `L1_in, L2_in, L3_in, N_in, PE_in` (+ průchozí dle typu) |
| `light` | `luminaire-1f` | `L_sw, N, PE` (příp. bez `PE` u tř. II) |
| `switch1` | `switch-1p` | `L_in`, `L_out` (spínaný) |
| `switch5` | `switch-5-series` *(pozn.: v `zonio-modern-house-4plus1.plan-editor.json:8,20` zneužito pro `motion` radar)* | `L_in`, `L_out_1`, `L_out_2` (u Zonio `meta.class` rozlišit skutečný vypínač vs. `motion` čidlo `24V/230V`) |
| `switch6` | `switch-6-two-way` *(v `zonio-modern-house-4plus1.plan-editor.json:62,74` použito pro `smoke`)* | `L_com`, `L_1`, `L_2` (příp. dle `meta.class`) |
| `switch7` | `switch-7-intermediate` | `L_in_1, L_in_2, L_out_1, L_out_2` |

> [!NOTE]
> V `zonio-modern-house-4plus1.plan-editor.json:8,62` jsou typy `switch-5` a `switch-6` použity jako zástupné ikony pro `motion` a `smoke` senzory s `meta.class`. Mapovač musí číst přednostně `meta.class` / `meta.fw` a teprve poté `symbol.type`, jinak by senzor chybně dostal silnoproudé svorky vypínače (`[V]` + `[O]`).

---

## 3. Návrh API výpočtu délek v elektro službě (`WhatIf.Workshop.Server`) `[O]`

Všechny výpočty délek a 3D geometrie se přesouvají do C# elektro služby (`decisions/USER_DECISIONS.md:303,319,322`). Server zachová konvenci `PROTOCOL-v0.md:9-12`: naslouchá pouze na `127.0.0.1:<port>`, UTF-8 JSON camelCase bez slovníků, každá odpověď nese `"protocol": "v0"`.

### 3.1 Endpointy pro `plan_maker` a Unity klienta `[O]`

| Metoda a cesta | Účel | Vstup / Výstup |
| --- | --- | --- |
| `POST /v0/electro/routes/compute-lengths` | Bezestavový 3D výpočet délek kabelů a výkaz materiálu pro `plan_maker` (Upgrade 3). | **Vstup:** `{ format: "plan-editor-v2" \| "electro-dto", plan?: ..., components?: ..., routeSegments?: ..., cables?: ..., scale?: { metersPer100px, floorHeightM, defaultHeights } }`. **Výstup:** `{ protocol: "v0", totals: { totalRawM, totalWithWasteM, byCableSpec: [...] }, cables: [{ cableId, routeId, horizontalM, verticalM, switchboardDropM, totalRawM, segments: [...] }], warnings: [...] }`. |
| `POST /v0/electro/dto/convert` | Obousměrný převodník `plan-editor-v2` ↔ `Electro*` DTO (Upgrade 1), aby `plan_maker` nemusel duplikovat mapovací logiku. | **Vstup:** `{ direction: "to-electro" \| "to-plan-editor-v2", payload: ... }`. **Výstup:** převedený dokument + případné ztrátové/mapovací varování. |
| `POST /v0/electro/validate` | Deterministický validátor pravidel pro AI agenty i UI (Upgrade 6a). | **Vstup:** graf/DTO nebo `plan-editor-v2` + provozní režim (`grid \| eps \| generator`) + profil distributora (`cez-ppnn` aj.). **Výstup:** `{ protocol: "v0", valid: bool, errors: [...], warnings: [...] }`. |
| `POST /v0/electro/agent/op` | Vykonání sémantické operace nad grafem instalace (Upgrade 6b). | **Vstup:** `{ op, args, idempotencyKey }`. **Výstup:** aktualizovaný stav/diff + stromový výpis + validační výsledky. |
| `GET /v0/electro/agent/tree` | Kompaktní stromový textový výpis s ID uzlů + dotazy `what-feeds` / `downstream-of` (Upgrade 6b, 6c). | **Výstup:** `{ protocol: "v0", treeText, nodes: [...] }`. |

### 3.2 Pravidla 3D výpočtu délek ve službě (oprava chyb z `09-material.js`) `[O]`

1. **Skutečná 3D délka segmentu:** Pro každý úsek trasy `A(x1, y1, z1) → B(x2, y2, z2)` v metrech je délka `L_seg = √((x2 - x1)² + (y2 - y1)² + (z2 - z1)²)`. Pokud trasa vede v pravoúhlém žlabu/liště (ortogonální režim), lze volitelně použít `|x2 - x1| + |y2 - y1| + |z2 - z1|`.
2. **Průběžný vs. koncový přístroj:** Služba sleduje topologii svorek (`ElectroCoreConnDef`). Pokud má přístroj na daném kabelu příchozí i odchozí žílu (nebo uzel v trase není koncovým listem), přičtou se **2 svislé úseky** (`|z_route - z_device| * 2` + rezerva na zapojení ve krabici/přístroji). Koncový přístroj má **1 svislý úsek**.
3. **Napojení na rozvaděč:** Počítá se ze skutečné 3D polohy svorky v rozvaděči (`switchboard.z` + výška příslušného DIN řádku/svorkovnice) k prvnímu bodu trasy (`z_route`), plus vnitřní drátování/rezerva v rozvaděči (parametr rozvaděče, ne fixní `3 m` konstanta).
4. **Přechod mezi trasami různých výšek:** Pokud má bod `i` trasu ve výšce `z_1` (např. přívodní žlab `3.0 m`) a bod `i+1` ve výšce `z_2` (např. propoj `0.5 m`), rozdíl `|z_2 - z_1|` je přímo obsažen v 3D souřadnici `z` bodu trasy (nebo explicitně vloženým svislým segmentem mezi dvěma `z` na stejných `(x, y)`).
5. **Chování `plan_maker` při nedostupné službě:** `plan_maker` zůstane použitelný jako 2D editor; v panelu materiálu zobrazí stav `Elektro služba nedostupná` a případný orientační 2D odhad jasně označí jako `lokální 2D odhad (bez 3D výšek)`.

---

## 4. Upgrady 1–6 a rozhraní pro AI agenty `[O]`

Požadavky vycházejí přímo z `decisions/USER_DECISIONS.md:320-325`.

### 4.1 Přehled pokrytí upgradů 1–4 a 5 `[V]` + `[O]`

- **Upgrade 1 (Obousměrné DTO):** Definováno v §2; `plan_maker` dostane akce `Import WhatIf DTO` / `Export WhatIf DTO` volající `POST /v0/electro/dto/convert` (nebo sdílený JS/JSON modul pro offline import).
- **Upgrade 2 (3D polyline `Z`):** Každý bod v `routes[].points[]` dostane volitelné pole `z` (v metrech nad podlahou patra, výchozí odvozeno jen při konverzi starých plánů) a `symbols[]` volitelné `z` (výška montáže). V 2D canvasu se u vybraného/změněného bodu zobrazí výšková kóta (např. `z=2.8m`) a rychlý editor výšky v inspektoru; přepínání pohledu zůstává čistě 2D (`USER_DECISIONS.md:316,321`).
- **Upgrade 3 (Výpočet délek ve službě + opravy `09-material.js`):** Definováno v §1.2 a §3; `09-material.js` přejde na volání `POST /v0/electro/routes/compute-lengths` (s debounce a cache), lokální chybný výpočet bude opraven nebo označen jen jako nouzový 2D odhad.
- **Upgrade 4 (Rozšíření datového modelu):**
  - **Kabel / okruh:** `cableSpecId` (např. `cyky-j-3x1.5`, `cyky-j-3x2.5`, `cyky-j-5x4`), `crossSectionMm2`, `coreCount`, `conductorMaterial` (`Cu|Al`), `phaseAssignment` (`L1|L2|L3|3P`), `breaker` (`{ type: 'B'|'C'|'gG', ratedCurrentA }`), `rcd` (`{ ratedCurrentA, residualCurrentMa, type: 'A'|'B' }`).
  - **Svorky po vodičích:** `symbol.terminals[]` nahrazuje jediný `connector` v datovém modelu (`connector` zůstává jako 2D kotevní bod pro starší plány).
  - **Vazba na rozvaděč/vývod:** `circuit.switchboardId`, `circuit.outgoingTerminalId` a na trase `cableIds[]` (jedna fyzická trasa/žlab může nést více kabelů různých okruhů).
- **Upgrade 5 (`server.js` cesta):** Oprava `server.js:9` (`../../v1.11` → `../../vanilla_v1.11`) + přidání smoke testu na `GET /api/plan-maker/plans/default-home` a `/api/plan-maker/export/default-home/home-3d`.

### 4.2 Upgrade 6 — Rozhraní pro AI agenty `[O]`

Podle `decisions/USER_DECISIONS.md:325` je základem **graf s invariantem**:

> **Invariant:** Vazby *napájí* (`feeds`) tvoří v každém provozním stavu (`grid`, `eps`, `generator`) **strom** (resp. les kořeněný v aktivních zdrojích — žádný cyklus a žádný uzel napájený ze dvou aktivních zdrojů současně).

**Příčné vrstvy nad stromem *napájí*:**
1. **Ovládání (`control`):** HDO (`K1 a/b`), oddělovací relé (`OR`), stykače (`AKU`, `TUV`, vazební stykač), ovládací vodiče (`N` ovládací vodič je při uzavřeném okruhu živý — `USER_DECISIONS.md:308`).
2. **Alternativní napájení (`alt-feed`):** Síť (`230/400 V`), backup/EPS měniče FVE, záložní generátor přes 4pólový ATS (`USER_DECISIONS.md:303,310-313`).
3. **Ochranné pospojení a uzemnění (`pe-bonding`):** `PEN`, `PE`, hlavní ochranná přípojnice, uzemnění `S1(k)` u MTP (`USER_DECISIONS.md:306`).
4. **Fyzické trasy a žlaby (`physical-route`):** `ElectroRouteSegmentDef` (sdílení jednoho žlabu více kabely, kontrola souběhu a plnění).

#### (6a) Deterministický validátor pravidel s přesnými hláškami `[O]`

Každé pravidlo vrací strukturovaný nález `{ code, severity: 'error'|'warning', ruleSource, nodeIds, cableIds, measured, limit, message, suggestedFix }`:

| Kód pravidla | Kontrolovaný invariant / norma | Zdroj požadavku |
| --- | --- | --- |
| `E_FEED_CYCLE` / `E_DUAL_ACTIVE_SOURCE` | Stromovost vazby *napájí* v daném provozním režimu (zákaz cyklu a zákazu paralelního spojení dvou zdrojů bez povolení). | `USER_DECISIONS.md:303,325` |
| `E_IB_IN_IZ` | `I_b ≤ I_n ≤ I_z` (výpočtový proud okruhu ≤ jmenovitý proud jističe ≤ dovolený proud kabelu dle uložení). | `USER_DECISIONS.md:325` |
| `E_VOLTAGE_DROP` | Úbytek napětí `ΔU [%]` od zdroje/rozvaděče ke spotřebiči přesáhne limit (např. `3 %` / `5 %` — `návrh, nezměřeno`). | `USER_DECISIONS.md:325`; `wi041:136` |
| `E_LOOP_IMPEDANCE_ZS` | Smyčková impedance `Z_s` neumožní včasné vypnutí jističe `B` (`3–5× I_n`) / `C` (`5–10× I_n`) (`návrh, nezměřeno`). | `USER_DECISIONS.md:325`; `wi041:138` |
| `E_SELECTIVITY` | Neselektivní jištění v sérii (`I_n,downstream ≥ I_n,upstream` nebo nevhodný poměr `I_n` ve `v1`). | `USER_DECISIONS.md:305,325` |
| `E_RCD_MISSING` / `E_RCD_TYPE` | Chybí `RCD 30 mA` na zásuvkovém okruhu; u FVE okruhu vyžadován `RCD typ B`. | `USER_DECISIONS.md:305,325` |
| `E_MTP_CROSS_SECTION` | Průřezy MTP–ZS–ELM podle distributora: ČEZ PPnn Tab. 5 do 5 m (proud `4 mm²`, napětí `2,5 mm²`, PE k S1 `4 mm²`, ovládací `1–1,5 mm²`) vs. pravidlo uživatele nad 5 m (`4 mm²`; rozpor do 5 m `2,5` vs. `4 mm²` hlásit dle zvoleného profilu distributora). | `USER_DECISIONS.md:306,309,311,325` |
| `E_CTRL_LIVE_N_UNMARKED` | Ovládací `N` vodič za HDO/OR při uzavřeném okruhu musí být solverem i pravidly veden jako živý. | `USER_DECISIONS.md:308` |
| `E_CT_SECONDARY_OPEN` | Rozpojený sekundár MTP (`S1/S2`) pod zátěží bez zkratování v `ZS`. | `wi042` / `workshop-elektro.md:48` |

#### (6b) Operace místo přímé editace JSON + dotazy `[O]`

AI agent nikdy nepatchuje surový `plan-editor-v2` JSON ručně; volá typované operace (mapují se na `ElectroMutationLog` z `wi041-elektro-architecture.md:103-110`):
- **Mutace:**
  - `add_circuit({ switchboardId, name, phase, breakerType, ratedCurrentA, rcdMa, cableSpecId })`
  - `place_device({ catalogId, x, y, z, room, mountSurface, parentComponentId? })`
  - `route({ circuitId, cableSpecId, points3d: [{ x, y, z, symbolId?, terminalId? }], installationMethod })`
  - `connect_terminals({ cableId, cores: [{ poleRole, fromComponentId, fromTerminalId, toComponentId, toTerminalId }] })`
  - `compute({ mode })` — přepočítá 3D délky, proudy, `ΔU`, `Z_s` a stav `lifecycleState`.
- **Dotazy (read-only):**
  - `what_feeds(nodeId, mode?)` — vrátí cestu ze zdroje až k `nodeId` včetně jištění a kabelů.
  - `downstream_of(nodeId, mode?)` — vrátí celý podstrom za prvkem (např. „co je za `FA3`“), celkový příkon a jištěné okruhy.
  - `cross_layers(nodeId)` — vrátí související vazby z vrstev `control`, `alt-feed`, `pe-bonding` a `physical-route`.

#### (6c) Stromový textový výpis s ID uzlů + šablony okruhů + role GraphRAG `[O]`

Do kontextu AI agenta se posílá deterministický textový výpis stromu *napájí* s ID uzlů a příčnými tagy:

```text
[SRC:grid_in] Přívod 400V TN-C (FA01 400A) [PE:pen_main]
 └─ [SWB:swb_main] Hlavní rozvaděč (tech-base, z=1.5m)
     ├─ [BRK:fa1] B16/1P (L1, RCD 30mA typ A) -> [CBL:c1 CYKY-J 3x2.5, 18.4m, Ib=6.2A, dU=1.4%]
     │   ├─ [DEV:sock_1] Zásuvka 1f (room=kitchen, z=0.4m) [TRAY:tray_1]
     │   └─ [DEV:sock_2] Zásuvka 1f (room=kitchen, z=0.4m) [TRAY:tray_1]
     └─ [BRK:fa3] B10/1P (L2) -> [CBL:c3 CYKY-J 3x1.5, 12.1m, Ib=0.8A, dU=0.3%]
         └─ [DEV:sw_1] Vypínač č.1 (room=hall, z=1.2m) -> [DEV:lgt_1] Světlo (z=2.6m)
```

- **Šablony typických okruhů jako podstromy:** předdefinované makro-operace (`instantiate_template('light-switch1' | 'socket-1f-rcd' | 'socket-3f' | 'mtp-hdo-100kw')`) vloží ověřenou skupinu komponent, svorek a propojení jako jeden podstrom (`USER_DECISIONS.md:325`).
- **Hranice GraphRAG (`USER_DECISIONS.md:325`):** GraphRAG se používá **výhradně pro znalosti** (normy ČSN/IEC, ČEZ PPnn, manuály SolaX → odvozování pravidel s citací), **nikdy** pro ukládání nebo prohledávání samotné topologie konkrétní instalace (tu drží deterministický stromový graf výše).

---

## 5. Návrh ticketů pro `zonio lane` (a návaznost na `what_if`) `[O]`

Implementace v `D:/workspace/zonio_app/simulace/plan_maker/` probíhá v `zonio lane` po dokončení R1 (`WI-058`, kontrakt elektro služby) a R3 (`WI-060`). Níže je navržený rozpad do samostatných ticketů:

| Ticket (návrh) | Název a rozsah | Závislosti | Write scope (`zonio_app` / `what_if`) | Klíčová akceptace |
| --- | --- | --- | --- | --- |
| **`ZPM-01`** | **Oprava `server.js:9` (`../../vanilla_v1.11`) + smoke testy endpointů** (Upgrade 5) | Žádné | `zonio_app/simulace/plan_maker/server.js`, testy v `zonio_app` | `/api/plan-maker/plans/default-home`, `.../plan-editor-v2`, `.../home-3d`, `/pdfjs`, `/jspdf` vrací `200 OK` s validním JSON/assetem. |
| **`ZPM-02`** | **3D body tras (`z`) a rozšíření datového modelu `plan-editor-v2`** (Upgrady 2 + 4) | `WI-041` DTO | `zonio_app/simulace/plan_maker/public/modules/01-state.js`, `03-renderer.js`, `05-interactions.js`, `07-ui-bindings.js` | Zpětně kompatibilní načtení starých 2D JSONů; editace `z` u bodů tras a symbolů; více svorek (`terminals[]`), typ/průřez kabelu, fáze `L1–L3`, jištění na `circuits[]`, vazba na rozvaděč; 2D renderer zachován s výškovými kótami. |
| **`E-PM-01`** *(what_if)* | **Backend API výpočtu délek, DTO konverze a validátoru v `WhatIf.Workshop.Server`** (Upgrady 1, 3, 6a) | `WI-041` (`E1`), `WI-058` (R1) | `what_if/src/WhatIf.Workshop/**`, `what_if/src/WhatIf.Workshop.Server/**`, `tests/**` | Endpointy `/v0/electro/routes/compute-lengths`, `/v0/electro/dto/convert`, `/v0/electro/validate`; jednotkové testy na všechny 3 známé chyby z `09-material.js` (průběžný přístroj `2×`, rozvaděč z 3D výšek, přechod výšky trasy) a validační pravidla §4.2. |
| **`ZPM-03`** | **Napojení `plan_maker` výkazu na elektro službu + obousměrný DTO export/import** (Upgrady 1 + 3) | `ZPM-02`, `E-PM-01` | `zonio_app/simulace/plan_maker/public/modules/09-material.js`, `06-export.js`, `07-ui-bindings.js` | `plan_maker` volá `/v0/electro/routes/compute-lengths` a zobrazuje výkaz; export/import `Electro*` DTO round-trip projde beze ztráty klíčových polí; jasný stav při nedostupné službě. |
| **`ZPM-04`** | **Rozhraní pro AI agenty: grafový strom, operace, dotazy a šablony okruhů** (Upgrade 6a–6c) | `E-PM-01`, `ZPM-02` | `what_if/src/WhatIf.Workshop.Server/**` (nebo sdílený modul + MCP/HTTP bridge v `zonio_app/simulace/plan_maker/**`) | Endpointy `/v0/electro/agent/op` a `/v0/electro/agent/tree`; invariant stromu *napájí* testován pro režimy `grid/eps/generator`; šablony okruhů (`light-switch1`, `socket-1f-rcd`, `mtp-hdo-100kw`); deterministický textový výpis s ID uzlů. |

---

## 6. Otevřené body a rozhodnutí pro uživatele

1. **Rozpor citace `server.js` (informativní):** `decisions/USER_DECISIONS.md:324` uvádí `server.js:8`, ve skutečném souboru `D:/workspace/zonio_app/simulace/plan_maker/server.js` je chybná cesta `../../v1.11` na řádku **`9`** (shodně s `research/gemini/zonio-lab-reality1-20261126.md:29`).
2. **Rozpor průřezů MTP–ELM do 5 m (přenášeno z `USER_DECISIONS.md:309`):** Validátor pravidel (Upgrade 6a) potřebuje potvrdit, zda výchozí profil ČEZ do 5 m používá ČEZ PPnn Tab. 5 (proud `4 mm²`, napětí `2,5 mm²`) nebo pravidlo uživatele (`2,5 mm²` do 5 m, `4 mm²` nad 5 m) — **doporučení:** parametrizovat podle zvoleného profilu distributora v validátoru a pro ČEZ do 5 m použít `4 mm²` proud / `2,5 mm²` napětí dle PPnn Tab. 5, nad 5 m `4 mm²`.
3. **Kde poběží agentní operace `ZPM-04`:** zda výhradně na `WhatIf.Workshop.Server` (`/v0/electro/agent/*`), nebo i jako tenká proxy v `plan_maker/server.js` pro lokální zonio workflow — **doporučení:** autoritativní logika v C# `WhatIf.Workshop.Server` (`E-PM-01` / `ZPM-04`), v `plan_maker/server.js` jen volitelná pass-through proxy.
