# WI-041 — Dílna Elektro: architektura hratelné a generovatelné elektro vrstvy

**Stav:** Návrh z výzkumu (`WI-041`), čeká na ruční validaci uživatele (elektrikář z povolání). Implementační kroky (`E1`–`E4`) zůstávají blokované do schválení uživatelem.  
**Třídy důkazů (`.planning/what-if/docs/research-rules.md:7-12`):** `[V]` ověřeno v kódu/zdroji v této relaci (`path:řádky`), `[M]` projektové měření, `[E]` externí batch, `[O]` návrh / odhad / nezměřeno (`návrh, nezměřeno`).

---

## 1. Výchozí stav v `what_if` a identifikované mezery

### 1.1 Ověřený stav v kódu `[V]`

| Oblast | Současná reprezentace v `what_if` | Ověřený zdroj `[V]` |
| --- | --- | --- |
| **Specifikace budovy** | `BuildingSpec` nese `id`, `width`, `depth`, `floorCount`, `groundFloorHeight`, `floorHeight`, `slabThickness`, `columnSpacing`, `slotKinds[]`, `core` (`CoreSpec`), `bands[]` (`FloorBandSpec`). Souřadnice v metrech: `[0, width] × [0, depth]`, `y` nahoru od `0`. | `src/WhatIf.Workshop/BuildingModel.cs:26-90` |
| **Jádro a šachty** | `CoreSpec` definuje obdélník jádra přes všechna patra; `ShaftSpec` podporuje pouze `ShaftKinds.Elevator` (`"elevator"`) a `ShaftKinds.Stair` (`"stair"`), s `doorSide` (`south/north/west/east`) a `landingOffset`. | `src/WhatIf.Workshop/BuildingModel.cs:5-17,50-75`; `src/WhatIf.Workshop/BuildingGenerator.cs:210-213` |
| **Patra, sloupy a sloty** | `BuildingGenerator.Generate` vytváří deterministicky `FloorDef[]` (`index`, `elevation`, `height`, `slabThickness`, `bandId`, `columns[]`, `slots[]`). `SlotDef` je 2D obdélník `[x, x+width] × [z, z+depth]` mimo jádro s `id` (`"f{f}-s{i}"`) a `allowedKinds[]` (výchozí `SlotKinds`: `"power"`, `"data"`, `"rack"`). Hala (`columnSpacing == 0`) má sloupy jen po obvodu. | `src/WhatIf.Workshop/BuildingModel.cs:19-24,148-184`; `src/WhatIf.Workshop/BuildingGenerator.cs:21,28-105,308-447` |
| **Mrakodrap `v0`** | `building.skyscraper.v0.json`: `160 × 120 m`, `108` pater, jádro `36 × 20 m` na `(62, 50)`, `8` výtahů + `2` schodiště, pásy `tech-base` (`1..2`, `"plant"`), `datacenter` (`3..4`, `"rack_hall"`, `"cooling"`), `karting` (`5`), `shooting` (`6`), `tech-mid` (`54..55`), `tech-top` (`107`, `"plant"`, `"antenna"`). | `data/workshop/building.skyscraper.v0.json:1-190` |
| **Venkovní parcely** | `SiteDef` + `PlotDef` (`PlotKinds`: `building`, `substation`, `generator-yard`, `street`, `empty`). `SiteLayoutGenerator.Generate` generuje `SiteElementDef[]` (`plotId`, `kind`, `x, y, z, width, height, depth`): pro `substation` `4` transformátory + `control-house` + `fence`, pro `generator-yard` až `27` `generator-container` + `fence`. | `src/WhatIf.Workshop/SiteModel.cs:8-44`; `src/WhatIf.Workshop/SiteLayout.cs:9-45,64-85,178-264`; `data/workshop/site.v0.json:1-106` |
| **Zonio jednotky a vazby** | `ZonioUnitDescriptor` nese `unitId`, `simInstanceId`, `family`, `lifecycleState`, `baseTopic`, `mac`, `placement` (`buildingId`, `floorIndex`, `slotId`, `x, y, z, yawDeg`). `ZonioUnitLinkDef` nese `linkId`, `kind` (`link_bridge`, `source_topic`, `home_binding`, `world_binding`), `sourceUnitId`, `targetUnitId`, `trigger`, `targetSuffix`, `configKey`, `state`. | `src/WhatIf.Workshop.Server/ProtocolModels.cs:258-303`; `architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md:81-105`; `src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs:627-660` |

### 1.2 Co dnes chybí pro elektro vrstvu `[V]` + `[O]`

1. **`SiteElementDef` nemá vlastní `id` `[V]`:** `SiteElementDef` obsahuje jen `plotId` a `kind` (`src/WhatIf.Workshop/SiteLayout.cs:27-37`), takže nelze jednoznačně adresovat konkrétní transformátor (`T1`–`T4`) nebo generátor (`G1`–`G27`) pro připojení kabelu.
2. **`SlotDef` nemá výškovou/povrchovou montáž ani kapacitu `[V]`:** `SlotDef` je pouze půdorysný obdélník na podlaze patra (`src/WhatIf.Workshop/BuildingModel.cs:176-184`). Chybí montáž na stěnu, strop, do rozvaděčové skříně nebo do stoupačky.
3. **Chybí elektro/datové šachty, trasy a prostupy `[V]`:** `ShaftKinds` zná jen `"elevator"` a `"stair"` (`BuildingModel.cs:5-9`). `FloorDef.slabThickness` je jednotná deska bez modelu prostupů (`BuildingModel.cs:153`). Neexistují kabelové žlaby, lišty, chráničky ani rozvaděče.
4. **Chybí svorky, vodiče, kabely a fyzikální domény `[V]`:** `ZonioUnitLinkDef` popisuje výhradně logickou/MQTT/HomeBridge vazbu (`ProtocolModels.cs:292-303`, `ZONIO-UNIT-ASSEMBLY-CONTRACT.md:50-54`), nikoli fyzické svorky (`L1/L2/L3/N/PE`, `24V`, `Ethernet`, `RS485`), průřezy ani jištění.
5. **Chybí vrstva hráčských mutací nad generátorem `[V]`:** `BuildingGenerator` i `SiteLayoutGenerator` jsou čistě deterministické funkce bez vstupního seznamu stavebních/elektro úprav hráče (`BuildingGenerator.cs:28`, `SiteLayout.cs:86`).

---

## 2. Model komponent s vlastním ID, svorek a propojování `[O]`

Všechna navržená DTO dodržují konvenci `WhatIf.Workshop`: `[Serializable] public sealed class`, veřejná camelCase pole, bez slovníků v JSON (místo nich pole), kompatibilní s `JsonUtility` i `System.Text.Json` (`IncludeFields = true`) `[V]` (`wiki/entity/workshop.md:116`, `ProtocolModels.cs:11-14`).

### 2.1 Jednotná reprezentace komponenty (`ElectroComponentDef`) `[O]`

| Pole | Typ | Význam |
| --- | --- | --- |
| `componentId` | `string` | Unikátní stabilní ID (`"gen:substation:tr-1"` pro generované, `"cmp_<guid>"` pro hráčem vložené). |
| `catalogId` | `string` | Odkaz na katalog typu (např. `tr-mv-lv-40mva`, `switchboard-main`, `switchboard-floor`, `mcb-b16-1p`, `rcd-40a-30ma`, `psu-24v-10a`, `eth-switch-24p`, `rs485-gw`, `pcb-breadboard`, `zonio-unit-proxy`). |
| `domainMask` | `string[]` | Podporované domény: `power-mv`, `power-lv-3p`, `power-lv-1p`, `dc-elv`, `control-meas`, `net-eth`, `net-rs485`, `net-fiber`. |
| `origin` | `string` | `"generated" | "player" | "zonio-linked"`. |
| `placement` | `ElectroPlacement` | `scope` (`"building" | "plot"`), `buildingId`, `floorIndex`, `slotId`, `plotId`, `siteElementId`, `mountSurface` (`"floor" | "wall" | "ceiling" | "rack" | "riser" | "enclosure"`), `parentComponentId` (např. jistič uvnitř rozvaděče), `x, y, z, yawDeg`. |
| `lifecycleState` | `string` | `"unpowered" | "energized" | "tripped" | "fault" | "isolated" | "removed"`. |
| `ratedVoltageV` | `double` | Jmenovité napětí (např. `22000`, `400`, `230`, `24`, `12`, `5`, `3.3` — `návrh, nezměřeno`). |
| `ratedCurrentA` | `double` | Jmenovitý / maximální proud (`návrh, nezměřeno`). |
| `terminals` | `ElectroTerminalDef[]` | Pole svorek a portů komponenty. |

### 2.2 Svorky a porty (`ElectroTerminalDef`) `[O]`

| Pole | Typ | Povolené hodnoty / poznámka |
| --- | --- | --- |
| `terminalId` | `string` | Unikátní v rámci komponenty (`"L1_in"`, `"L2_in"`, `"L3_in"`, `"N_in"`, `"PE"`, `"PEN"`, `"L_out_1"`, `"24V+"`, `"GND"`, `"eth0"`, `"rs485_A"`, `"gpio_0"`). |
| `domain` | `string` | `"power-mv" | "power-lv" | "dc-elv" | "control-meas" | "net-eth" | "net-rs485" | "net-fiber"`. |
| `poleRole` | `string` | Silnoproud: `L1 | L2 | L3 | N | PE | PEN`; ELV/elektronika: `V+ | V- | GND | SIG_A | SIG_D | PWM | ADC`; Sítě: `ETH_RJ45 | SFP | RS485_A | RS485_B | SHIELD`. |
| `direction` | `string` | `"in" | "out" | "bidir"`. |
| `nominalVoltageV` | `double` | Napěťová hladina svorky (`návrh, nezměřeno`). |
| `maxCrossSectionMm2` | `double` | Max. průřez vodiče svorky v mm² (`návrh, nezměřeno`). |
| `maxConductors` | `int` | Počet vodičů na svorku (např. `1` pro běžnou šroubovou svorku, `2` pro dvojitou, `N` pro přípojnici — `návrh, nezměřeno`). |

### 2.3 Spoje, vodiče a kabely (`ElectroCableDef` + `ElectroCoreConnDef`) `[O]`

Jeden fyzický kabel může mít jednu žílu (CYA vodič v rozvaděči / na nepájivém poli) nebo více žil (např. `CYKY-J 5×16`, `CYKY-J 3×2.5`, `Cat6A`, `JY(St)Y 2×2×0.8`).

| Pole (`ElectroCableDef`) | Typ | Význam |
| --- | --- | --- |
| `cableId` | `string` | Unikátní ID kabelu/vodiče (`"gen:cbl:..."` nebo `"cbl_<guid>"`). |
| `origin` | `string` | `"generated" | "player"`. |
| `cableSpecId` | `string` | Typ z katalogu (např. `cyky-j-3x1.5`, `cyky-j-5x16`, `cya-2.5-bl`, `utp-cat6a`, `rs485-2x0.5-st`). |
| `conductorMaterial` | `string` | `"Cu" | "Al"`. |
| `crossSectionMm2` | `double` | Průřez jedné silové/signálové žíly v mm² (`návrh, nezměřeno`). |
| `insulationType` | `string` | `"PVC" | "XLPE" | "LSHF"`. |
| `installationMethod` | `string` | `"tray" | "conduit" | "wall-chase" | "underground" | "free-air" | "enclosure-internal"`. |
| `routeSegmentIds` | `string[]` | Uspořádaný seznam ID úseků tras (`ElectroRouteSegmentDef`), kterými kabel prochází. |
| `lengthMeters` | `double` | Délka vypočtená z geometrie trasy a svorek (nikdy neuhodnutá konstanta). |
| `cores` | `ElectroCoreConnDef[]` | `{ coreIndex, poleRole, color, sourceComponentId, sourceTerminalId, targetComponentId, targetTerminalId }`. |
| `ampacityA` | `double` | Dovolený proud pro daný průřez a uložení (`návrh, nezměřeno`). |
| `computedCurrentA` | `double` | Aktuální vypočtený proud ze solveru (`návrh, nezměřeno`). |
| `computedVoltageDropPct` | `double` | Vypočtený úbytek napětí `ΔU [%]` (`návrh, nezměřeno`). |

### 2.4 Hranice vůči `ZonioUnitLinkDef` (`WI-038` / `WI-040`)

| Vrstva | Vlastník a rozsah | Co řeší | Zdroj |
| --- | --- | --- | --- |
| **Fyzická elektro a síťová vrstva (`Electro*`)** | `WhatIf.Workshop` + `WhatIf.Workshop.Server` | Napájení (`230 V` / `24 V` / `PoE`), jištění, průřezy, fyzický port (`Ethernet` / `RS485` / Wi-Fi AP). Určuje, zda má uzel fyzické napájení a konektivitu. | `[O]` návrh `WI-041` |
| **Logická Zonio vazba (`ZonioUnitLinkDef`)** | Zonio sim (`D-044`), zrcadleno přes `ZonioUnitRegistry` | Aplikační vazba mezi FW instancemi (`link_bridge`, `source_topic`, `home_binding`, `world_binding`), MQTT `base_topic` a AES/HMAC přenos. | `[V]` `ProtocolModels.cs:292-303`; `ZONIO-UNIT-ASSEMBLY-CONTRACT.md:50-54` |

`ZonioUnitDescriptor` se nemění způsobem, který by rozbil `WhatIf.Workshop.dll` v `race_game` `[V]` (`ZONIO-UNIT-ASSEMBLY-CONTRACT.md:278`). Vazba probíhá přes mapovací tabulku `electroComponentId <-> zonioUnitId` na serveru: v Realitě 1 může fyzická elektro vrstva dodávat pouze kontext umístění/napájení, aniž by zasahovala do autority Zonio sim (`D-043`).

---

## 3. Kabely, průřezy, jištění a trasy / úpravy budovy `[O]`

### 3.1 Dualita: deterministický generátor + vrstva hráčských úprav

Aby bylo elektro **generovatelné i hratelné zároveň** bez ztráty determinismu a autority serveru (`D-001`, `D-034`, `D-022`):

1. **Vrstva 0 — Deterministický páteřní generátor (`ElectroBackboneGenerator`):**
   - Z `BuildingDef` + `SiteDef` + `ElectroBackboneSpec` vygeneruje čistě deterministicky výchozí páteřní síť:
     - `substation` (`4` transformátory + `control-house` `[V]` `SiteLayout.cs:64,207-228`) → podzemní kabelové kanály přes `street-service` (`data/workshop/site.v0.json:86-94`) → hlavní rozvaděč v `tech-base` (patra `1..2` `[V]` `building.skyscraper.v0.json:124-133`).
     - Páteřní stoupačky (`riser-power`, `riser-data`) v jádru budovy (`CoreDef` `[V]` `BuildingModel.cs:111-120`) napájející patrové podružné rozvaděče (`floor-db`) a `datacenter` (patra `3..4`, `10 kW/rack` návrh z `D-013` `[V]` `DECISION_LOG.md:43`) a `tech-mid`/`tech-top`.
     - Výchozí obvodové kabelové žlaby na každém patře.
2. **Vrstva 1 — Serverový žurnál uživatelských mutací (`ElectroMutationLog`):**
   - Hráč neupravuje přímo vygenerovaný JSON, ale posílá idempotentní mutace (`idempotencyKey`, atomické uložení `tmp + Flush + Move` po vzoru `WorkshopStateStore.cs:105-137` `[V]`):
     - `AddComponent` / `RemoveComponent` / `MoveComponent`
     - `AddCable` / `RemoveCable` / `RewireTerminal`
     - `AddRouteSegment` / `RemoveRouteSegment`
     - `CutPenetration` / `SealPenetration`
     - `SetBreakerState` (`on | off | reset-trip`)
     - `TombstoneGenerated` (skrytí/nahrazení konkrétního generovaného prvku s `generatedId` při zachování deterministického základu).
3. **Výsledný stav:** `EffectiveElectroGraph = ApplyMutations(ElectroBackboneGenerator.Generate(building, site), MutationLog)`. Re-generace budovy při shodném `BuildingSpec` zůstává deterministická; kolize mutace se změněnou geometrií budovy vyvolá validní stav `detached` / `needs-reroute` místo tichého pádu.

### 3.2 Úpravy budov: trasy, prostupy a rozvaděčové niky `[O]`

| Prvek (`WhatIf.Workshop` rozšíření) | Datový model | Vazba na stávající model `[V]` |
| --- | --- | --- |
| **Kabelová trasa (`ElectroRouteSegmentDef`)** | `routeId`, `kind` (`"tray" | "conduit" | "trunking" | "riser" | "underground-duct"`), `scope` (`"building" | "site"`), `buildingId`/`plotId`, `floorIndex` (nebo `fromFloor..toFloor`), `start(x,y,z)`, `end(x,y,z)`, `widthMm`, `heightMm`, `maxFillPct` (`návrh, nezměřeno`). | Souřadnice v lokálním systému budovy (`BuildingModel.cs:28`) nebo parcely (`SiteLayout.cs:22-24`). |
| **Stavební prostup (`BuildingPenetrationDef`)** | `penetrationId`, `kind` (`"slab-core" | "slab-field" | "wall"`), `buildingId`, `floorIndex`, `x, z, width, depth`, `thicknessMeters` (odvozeno ze `SlabThickness`), `fireSealed` (`bool`), `origin` (`"generated" | "player"`). | Validace proti `CoreDef` (`BuildingModel.cs:111-120`), `ColumnDef` (`BuildingModel.cs:163-170`, nesmí protnout nosný sloup) a `FloorDef.slabThickness` (`BuildingModel.cs:153`). |
| **Rozvaděčové skříně / niky** | Rozšíření `SlotKinds` (`"switchboard"`, `"riser"` vedle `Power/Data/Rack` v `BuildingModel.cs:19-24`) nebo vnořený `EnclosureDef` uvnitř `SlotDef` se jmenovitým počtem DIN modulů (`modulesCount` — `návrh, nezměřeno`). | Zachovává zpětnou kompatibilitu `SlotDef` (`BuildingModel.cs:176-184`). |

### 3.3 Kabely, průřezy, jištění a fyzika zátěže (herní model) `[O]`

Veškeré číselné hodnoty níže jsou **`[O] návrh, nezměřeno (k potvrzení elektrikářem)`**; přesné normové tabulky (např. ČSN 33 2000-5-523 / IEC 60364-5-52) budou doplněny až po validaci uživatelem.

| Průřez Cu (`mm²`) | Typické použití v Dílně | Orientační `I_z` (`A`, uložení v žlabu/liště) | Orientační `R_20` (`Ω/km`) | Typické jištění (`B`/`C`/`gG`) | Stav |
| --- | --- | --- | --- | --- | --- |
| `0.5` – `0.75` | Elektronika, `24 V` DC, ovládání, RS485 | `3` – `6 A` | `~36` – `24.5` | pojistka `2 A` – `6 A` | `[O] návrh, nezměřeno` |
| `1.5` | Světelné okruhy `230 V`, čidla | `13` – `16 A` | `~12.1` | `B10` / `B13` / `B16` | `[O] návrh, nezměřeno` |
| `2.5` | Zásuvkové okruhy `230 V`, menší stroje | `20` – `25 A` | `~7.41` | `B16` / `C16` / `B20` | `[O] návrh, nezměřeno` |
| `4` – `6` | `3f` zásuvky, podružné přívody | `27` – `41 A` | `~4.61` – `3.08` | `B25` / `C25` / `C32` | `[O] návrh, nezměřeno` |
| `10` – `16` | Patrové rozvaděče, menší racky | `57` – `80 A` | `~1.83` – `1.15` | `gG 50 A` / `63 A` | `[O] návrh, nezměřeno` |
| `35` – `95` | Hlavní stoupačky, datacentrum `10 kW/rack` | `125` – `240 A` | `~0.524` – `0.193` | `gG 125 A` – `200 A` | `[O] návrh, nezměřeno` |
| `150` – `240` | Páteř `substation` → `tech-base` (případně přípojnice) | `320` – `450+ A` | `~0.124` – `0.0754` | `gG 315 A` – `400 A` / výkonový jistič | `[O] návrh, nezměřeno` |

**Zjednodušený herní solver (serverová autorita `[O] návrh, nezměřeno`):**
- **Proud a úbytek napětí:** `I = P / (U · cos φ)` (1f) resp. `I = P / (√3 · U_L · cos φ)` (3f); úbytek `ΔU ≈ b · I · L · (R·cos φ + X·sin φ)` (`b = 2` pro 1f, `b = 1` pro 3f sdružené napětí).
- **Přetížení a tepelná ochrana:** Při `I > I_n` jističe se integruje tepelná akumulace (`I²t` zjednodušená křivka `B/C/gG`), po překročení prahu přejde jistič do stavu `tripped` a odpojí větev.
- **Zkrat (`L–N`, `L–L`, `L–PE`):** Okamžité vybavení elektromagnetické spouště podle smyčkové impedance a charakteristiky `B` (`3–5× I_n`), `C` (`5–10× I_n`) `[O] návrh, nezměřeno`.

---

## 4. Oddělení Reality 1 (Zonio Lab) vs Reality 2 (What If hra)

| Aspekt | Realita 1 — Zonio Lab (`D-019`, `D-029`, `D-043`, `D-044`) | Realita 2 — What If hra (`D-001`, `D-016`, `D-029`, `D-034`) |
| --- | --- | --- |
| **Čas a autorita** | Čas i stav FW jednotek vlastní výhradně **Zonio sim** (smí zrychlovat čas) `[V]` (`DECISION_LOG.md:59,73-74`). | Čas serveru What If `1:1` s reálným časem, bez manipulace času `[V]` (`DECISION_LOG.md:46,59`). |
| **Role elektro vrstvy** | Pouze **prostorový/vizuální podklad** (rozvaděče, trasy, napájecí/síťové zázemí stolu `ZonioDesk3D` a slotů). What If server nesmí zasahovat do fyziky Zonio sim `[V]` (`D-043`, `WorkshopServerHost.cs:189-193`). | **Plná autoritativní simulace** komponent, kabelů, průřezů, jištění, zátěže, úbytků napětí a úprav budovy na serveru What If `[O]`. |
| **Profil `ModuleSelection`** | `modules.reality1.v0.json` (`zonio-observer` + `zonio-unit-bridge` aktivní) `[V]` (`ZONIO-UNIT-ASSEMBLY-CONTRACT.md:16,273`). | `modules.v0.json` (bez `zonio-observer`; `/v0/zonio/*` vrací `404 zonio-observer-disabled`) `[V]` (`WorkshopServerHost.cs:514-521`). |
| **Propojení na Zonio** | Volitelné mapování napájecího/síťového portu na `ZonioUnitDescriptor` pouze pro vizualizaci nebo explicitní simulovanou poruchu napájení (nikdy bez souhlasu simu) `[O]`. | Žádné živé napojení na Zonio sim; herní elektronika/PLC/ARM desky běží v sandboxu What If `[V]` (`D-004`, `D-009`, `D-019`). |

---

## 5. Návrh implementačního rozpadu a validační checklist pro uživatele

### 5.1 Navrhovaný rozpad implementačních ticketů (všechny `blocked` do ruční validace) `[O]`

| Krok | Název a cíl | Navrhovaný write scope |
| --- | --- | --- |
| **E1** | **Datový model + deterministický elektro generátor:** doplnit `id` do `SiteElementDef`, definovat DTO (`ElectroComponentDef`, `ElectroTerminalDef`, `ElectroCableDef`, `ElectroRouteSegmentDef`, `BuildingPenetrationDef`) a `ElectroBackboneGenerator` v `WhatIf.Workshop` (se zachováním kompatibility `WhatIf.Workshop.dll`). | `src/WhatIf.Workshop/**`, `tests/WhatIf.Workshop.Tests/**` |
| **E2** | **Serverová autorita a elektro solver:** `ElectroStateStore` (atomický žurnál mutací s `idempotencyKey`), routování kabelů po trasách, solver zátěže/úbytku/jištění, HTTP + WS `/v0/electro/*`. | `src/WhatIf.Workshop.Server/**`, `architecture/workshop/PROTOCOL-v0.md`, `tests/WhatIf.Workshop.Server.Tests/**` |
| **E3** | **Unity interaktivní editor komponent, svorek a tras:** vykreslení žlabů, stoupaček, rozvaděčů a kabelů na aktuálním patře (`Boot.CurrentIndex`), nástroj pro zapojování svorek a řezání prostupů, měřicí HUD. | `engine-unity/WhatIf/Assets/Scripts/Workshop/**`, `tools/whatif-workshop/**` |
| **E4** | **Volitelné napojení na Zonio Lab (Realita 1):** mapování fyzických napájecích a síťových svorek na `ZonioUnitDescriptor` bez porušení `D-043`. | `src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs`, `engine-unity/WhatIf/Assets/Scripts/Workshop/Zonio*` |

### 5.2 Validační checklist a otázky pro elektrikáře z povolání (uživatel)

Před odblokováním `E1` prosíme o ruční validaci a rozhodnutí následujících bodů:

1. **Úroveň realismu silnoproudu (hratelnost vs. norma):**
   - Stačí v `v1` modelovat **3f + N + PE (TN-S)** a **1f + N + PE** s činným výkonem (`P`, `I`, `ΔU`, přetížení, zkrat), nebo chceš od začátku i rozlišování **TN-C (`PEN`) vs TN-C-S**, účiník (`cos φ`) a nesymetrii fází?
2. **Napěťové hladiny v Dílně:**
   - Navrhované hladiny: `substation` (`22 kV` → `400/230 V` AC), patrové rozvody (`400/230 V` AC), elektronika a automatizace (`24 V` DC, `12 V` DC, `5 V` DC, `3.3 V` DC, `PoE 48 V`). Souhlasíš s tímto rozsahem?
3. **Jištění a selektivita:**
   - Které ochranné prvky jsou pro hratelnost klíčové v první vlně (`E2`): jističe charakteristik `B`/`C`, pojistky `gG`, proudové chrániče `RCD 30 mA / 300 mA`, nebo i přepěťové ochrany (`SPD T1/T2/T3`)?
4. **Revize a měření ve hře:**
   - Má mít hráč v Unity nástroj pro měření (multimetr `U/I/R`, zkoušečka sledu fází, měřič smyčkové impedance `Z_s` a vybavovacího času `RCD`, termokamera na přetížené spoje)?
5. **Pravidla pro úpravy budovy:**
   - Jak přísně má hra hlídat zásahy do konstrukce (zákaz průrazu nosného sloupu `ColumnDef`, povinná protipožární ucpávka prostupu mezi patry, max. plnění kabelového žlabu)?
6. **Potvrzení tabulky průřezů a proudové zatížitelnosti (§3.3):**
   - Schvaluješ zjednodušenou tabulku průřezů `0.5`–`240 mm²` pro první prototyp `E1/E2`, nebo chceš dodat přesné normové meze podle vybraného způsobu uložení (např. `B1/B2/C/E`)?
