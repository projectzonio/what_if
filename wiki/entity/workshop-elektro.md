---
type: entity
sources:
  - research/claude/wi041-elektro-architecture.md
  - research/claude/wi042-elektro-mtp-hdo.md
  - research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg
  - src/WhatIf.Workshop/BuildingModel.cs
  - src/WhatIf.Workshop/BuildingGenerator.cs
  - src/WhatIf.Workshop/SiteModel.cs
  - src/WhatIf.Workshop/SiteLayout.cs
  - data/workshop/site.v0.json
  - data/workshop/building.skyscraper.v0.json
  - agent_pool/shared/reviews/WI-041.md
  - agent_pool/shared/reviews/WI-042.md
updated: 2026-11-27
status: provisional
aliases:
  - dílna elektro
  - elektro vrstva
  - MTP
  - HDO
  - oddělovací relé
  - zkušební svorkovnice
  - N 0%
  - kabelové trasy
  - silnoproud
---

# Dílna Elektro: architektura kabeláže, tras a nepřímého měření s MTP (`WI-041`, `WI-042`)

Research základ před implementací elektro vrstvy v [[workshop]] (elektronika, silnoproud i sítě). Podle pokynu uživatele z `2026-11-27` (elektrikář z povolání) zůstává veškerá elektro implementace (`WI-043` / `E1`–`E4`) **`blocked`** až do ruční validace architektonického návrhu a schémat zapojení. Pravidla citací a třídy `V/M/E/O` viz [[research-evidence]].

## 1. Architektura hratelné a generovatelné elektro vrstvy (`WI-041`, `research/claude/wi041-elektro-architecture.md`)
- **Identifikované mezery v `WhatIf.Workshop`:** `SiteElementDef` (`src/WhatIf.Workshop/SiteLayout.cs:27-37`) nemá vlastní `id` pro adresování konkrétních transformátorů/generátorů, `ShaftKinds` zná jen `"elevator"` a `"stair"` (`src/WhatIf.Workshop/BuildingModel.cs:5-9`), `SlotDef` je jen 2D půdorysný obdélník bez montáže na stěnu/strop/skříň, chybí prostupy deskou (`FloorDef.slabThickness`), fyzické svorky/kabely nad rámec logického `ZonioUnitLinkDef` (`ProtocolModels.cs:292-303`) a vrstva uživatelských mutací nad čistě deterministickým generátorem.
- **Navržený datový model (`[Serializable]` camelCase DTO bez slovníků):**
  - `ElectroComponentDef` (`componentId`, `catalogId`, `domainMask`, `origin`, `placement` včetně `mountSurface` a `parentComponentId`, `lifecycleState`, `terminals[]`).
  - `ElectroTerminalDef` (`terminalId`, `domain` `power-mv|power-lv|dc-elv|control-meas|net-eth|net-rs485|net-fiber`, `poleRole` `L1/L2/L3/N/PE/PEN/...`, `direction`, `nominalVoltageV`, `maxCrossSectionMm2`, `maxConductors`).
  - `ElectroCableDef` + `ElectroCoreConnDef` (`cableId`, `cableSpecId`, `conductorMaterial` `Cu|Al`, `crossSectionMm2`, `insulationType`, `installationMethod`, `routeSegmentIds[]`, `lengthMeters` z geometrie, `cores[]`).
  - `ElectroRouteSegmentDef` (žlaby, lišty, chráničky, stoupačky, zemní kanály) a `BuildingPenetrationDef` (průrazy stěnami a stropy s validací proti `CoreDef` a `ColumnDef`).
- **Dualita generování + hráčské editace:** Vrstva 0 deterministický `ElectroBackboneGenerator` (`substation` → `tech-base` → stoupačky jádrem → patrové rozvaděče a žlaby) + Vrstva 1 idempotentní `ElectroMutationLog` (atomický žurnál včetně `TombstoneGenerated` po vzoru `WorkshopStateStore.cs:105-137`).
- **Oddělení realit (`D-019`, `D-029`, `D-043`, `D-044`):** Realita 2 má plnou serverovou autoritu elektro solveru (čas `1:1`); v Realitě 1 zůstává elektro jen prostorový/vizuální podklad bez zásahu do autority Zonio sim ([[external-tools-zonio]]; poznámka z review `WI-041`: hlídání `zonio-observer-disabled` leží v `WorkshopServerHost.cs:209-230,547-675`).
- **Číselné parametry a rozpad:** Veškeré průřezy (`0.5`–`240 mm²`), dovolené proudy `I_z`, odpory `R_20`, charakteristiky jištění `B`/`C`/`gG` a limity plnění tras jsou **`[O] návrh, nezměřeno`**. Navržený implementační rozpad `E1`–`E4` čeká na validaci uživatele (§5.2).

## 2. Přímé/nepřímé měření s MTP, HDO `K1` / `N 0%` a oddělovací relé (`WI-042`, `research/claude/wi042-elektro-mtp-hdo.md`)
- **Rozbor uživatelského podkladu (`research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg`):** Schéma zapojení nepřímého měření s MTP pro výrobnu elektřiny do `100 kW` (Připojovací podmínky nn od `1. 2. 2025`; na webu ČEZ Distribuce od `1. 9. 2025` nahrazeno novou edicí s `VP_01` schématy č. `4` a `5`).
  - Viditelné prvky: zóny `Přívod | Měření | Vývod`, vodiče `L1(h)`, `L2(č)`, `L3(š)`, `PEN(zž)`, `sm`; hlavní jistič/odpínač `FA01 400A`; třípólové napěťové pojistky `FU01` za `FA01`; `MTP1–3` (`P1(K)/P2(L)`, `S1(k)/S2(l)` s uzemněním všech `S1(k)` na `PEN`); zkušební svorkovnice `ZS`; elektroměr `ELM` s kontaktem `BS`; oddělovací relé `OR` (cívka + 2 spínací kontakty k `TUV (AKU)` čárkovaně a `PV (TUV)` plně); přijímač `HDO` napájený a snímající signál z `L1` (mezi `ZS` a `ELM`, tj. za `FU01`) proti `PEN`, kontakt `K1 a/b` → `N 0%`.
- **Kritické simulační vazby a fail stavy (`[O] návrh, nezměřeno` / `k potvrzení uživatelem`):**
  1. **Zkušební svorkovnice `ZS` a sekundár `MTP` (`S1/S2`):** Rozpojení sekundáru `MTP` pod proudovou zátěží (`I_prim > 0`) bez předchozího uzavření zkratovacích můstků v `ZS` musí v simulátoru vyvolat kritickou poruchu přepětí (`ct-secondary-open-overvoltage`).
  2. **Fail-safe `N 0%` a ztráta `L1`:** `HDO` i `OR` berou napájení/signál z `L1` proti `PEN`; výpadek `L1` nebo `FU01` na `L1` způsobí odpadnutí `HDO`/`OR` (nutno potvrdit `NO` vs `NC` logiku `K1` a beznapěťový vs spínaný kontakt `OR`/`HDO`).
  3. **Oddělení měřítka v `data/workshop/site.v0.json`:** Velkovýkonová trafostanice (`substation`, `4 × 40 MVA` odhad) a generátory (`generator-yard`, `27 × 3,5 MW` odhad v `SiteLayout.cs:64,77`) jsou VN/VVN infrastruktura areálu, oddělená od nn rozváděče dílny/výrobny ≤ `100 kW`.
- **Pravidlo bez stahování (`research-rules.md` §4):** PDF přílohy ČEZ Distribuce (`schema_4.pdf`, `schema_5.pdf`, `vp_b_pripojovaci_podminky.pdf`, `vp_03-stavy-povelovych-rele-prijimace-hdo.pdf`, `pripojovaci_podminky_nn.pdf`), uzamčené PN PREdistribuce (`MM 501`) i timeoutované stránky EG.D nebyly staženy; normové meze (`A`/`kW` pro přechod na MTP, hodnota `FU01`, funkce `BS`, převod a třída přesnosti MTP) zůstávají **`neověřeno` / `k potvrzení uživatelem`**.
