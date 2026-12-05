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
  - research/claude/wi058-elektro-r1-fve-backup.md
  - research/claude/wi059-elektro-r2-zonio-fve-sim.md
  - agent_pool/shared/reviews/WI-059.md
  - research/claude/wi060-elektro-r3-planmaker.md
  - agent_pool/shared/reviews/WI-058.md
  - agent_pool/shared/reviews/WI-060.md
  - decisions/USER_DECISIONS.md
  - research/claude/wi095-elektro-r4-odpovedi-20261205.md
  - agent_pool/shared/reviews/WI-095.md
  - research/claude/wi096-planmaker-konstrukce.md
  - agent_pool/shared/reviews/WI-096.md
  - research/claude/wi098-konstrukce-model.md
updated: 2026-12-05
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
  - plan_maker
  - vazební spínač
  - průřezy měřicích obvodů
  - Solax Cloud sim v7
---

# Dílna Elektro: architektura kabeláže, tras a nepřímého měření s MTP (`WI-041`, `WI-042`)

Research základ před implementací elektro vrstvy v [[workshop]] (elektronika, silnoproud i sítě). Elektro implementace (`WI-043` / `E1`–`E4`) je **`blocked`**: elektro není validované (D-050). WI-095 a WI-096 jsou hotové (2026-12-05). Brána WI-043 teď čeká jen na odpovědi uživatele k bodu 12 (otázky Q1–Q9 ve WI-095 §Z2).

**Účinný stav 2026-12-05 (D-051, `decisions/USER_DECISIONS.md` § „Pokyn uživatele 2026-12-05 ~18:30“) má přednost před §3–§5 níže.** (1) Autoritou PV/baterie je Zonio Rust backend: „Zonio sim jsou součástí backend RUST serveru, do hry nemíchat!“. Hra simulaci FVE nedělá a D1 z 2026-11-28 neplatí. (2) Průchozí backup z FVE se ruší. Servery drží online UPS (server → UPS → síť → paralelní zdroje), generátory běží stále, přes den je hlavním zdrojem FVE a grid vyrovnává špičky. (3) Měniče jsou nejsilnější hybridy SolaX Ultra a baterie TriplePower v max konfiguraci. (4) Průřezy: WI-095 §10.2 odděluje obvody proudový a napěťový, každý před a za ZS, dále PE k S1 MTP a ovládací vodiče, každý se zdrojem (ČEZ PPnn Tab. 5 nebo výrok uživatele). Původní chyba vznikla v zápisu `USER_DECISIONS.md:309,311` a přenesla se do `wi060:149,203`, WI-042 ji neobsahuje. Validátor má místo `E_MTP_CROSS_SECTION` čtyři pravidla (`návrh`). (5) Topologie (WI-095 §4, §6): zdroje DS ‖ GEN ‖ FVE paralelně, **bez EPS větve a bez 4p ATS**. Zůstává vazební spínač s předřazenou ochranou pro přechod do ostrova (stavy `S1`–`S6`). E-FVE se ve what_if ruší a E-SOLAX se obrací: What If je klient Zonio sim / Solax Cloud sim **v7**, fyzikální třída je `SolaxSimulatorV5`. Rozpory ČEZ PPnn:1547 (náhradní zdroj ne v trvalém paralelu) vs. „generátory poběží stále“ a oddělení realit (`wi041:146-149`) vs. bod 8 jsou otázky Q1 a Q5. (6) plan_maker (WI-096): z aplikace se do What If přenáší **znalost, ne kód** (pravidla výkazu kabelů z `09-material.js` a katalog 8 symbolů). 2D editor, PDF import a server se nepřenáší a předpoklad ZPM-04 (WI-060 §6.3) padá. Model konstrukce domů, sítí a rozvodů navrhuje WI-098, viz [[workshop-konstrukce]] (prostup patří konstrukci, R3). Účinný návrh: `research/claude/wi095-elektro-r4-odpovedi-20261205.md`, `research/claude/wi096-planmaker-konstrukce.md`. Pravidla citací a třídy `V/M/E/O` viz [[research-evidence]].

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

## 3. FVE, backup/EPS SolaX a kontrakt se `solax_project` (`WI-058`, `research/claude/wi058-elektro-r1-fve-backup.md`)
- *Překonáno v části vlastnictví fyziky a backupu (D-051 body 4 a 8, viz účinný stav nahoře). Ve WI-058 platí audit, manuály a SolaX bez paralel boxu.*
- Kontrakt elektro služba What If ↔ `solax_project` v `zonio_app` (§1: audit současného stavu, rozdělení vlastnictví podle `USER_DECISIONS.md` D1–D3, návrh API/DTO), SolaX master/slave bez paralel boxu z oficiálních manuálů (§2, manuály jen git-ignored v `artifacts/tmp/solax-manuals/`, licence výrobce), přepínací čas EPS vs. servery a koordinace backup ↔ nn generátory přes ATS (§3), návrh ticketů s acceptance PD-009 (§4) a otázky pro uživatele (§5). Čísla bez zdroje jsou „návrh, nezměřeno“. Navazuje R2 `WI-059` (upgrade FVE v Zonio sim). Review: `agent_pool/shared/reviews/WI-058.md`.

## 4. `plan_maker` ↔ elektro DTO, 3D délky a rozhraní pro AI agenty (`WI-060`, `research/claude/wi060-elektro-r3-planmaker.md`)
- *Otevřeno (D-051 bod 11): plan_maker použít, portovat, nebo vyřadit posuzuje WI-096. Průřezy z §6.2 jsou chybné (bod 10, oprava WI-095).*
- `plan_maker` (`zonio_app/simulace/plan_maker`, 2D editor) zůstává 2D editor a vizuál v Zonio; 3D výpočet délek a elektro fyzika patří službě What If (§1, ověřené chyby v `09-material.js`/`server.js`). Obousměrné mapování `plan-editor-v2` ↔ DTO `WI-041` (§2), API výpočtu délek v `WhatIf.Workshop.Server` (§3), upgrady 1–6 včetně rozhraní pro AI agenty — validátor, operace místo editace JSON, stromový výpis (§4), tickety pro zonio lane (§5). Spolu s `WI-058` je podkladem rozpadu blokovaného `WI-043` na E1–E4. Review: `agent_pool/shared/reviews/WI-060.md`.

## 5. Upgrade FVE v Zonio sim — plán pro zonio lane (`WI-059`, `research/claude/wi059-elektro-r2-zonio-fve-sim.md`)
- *Platí směr multi-inverter v Zonio backendu (D-051 bod 8). Z4 (přepojení na elektro službu What If) odpadá, k otázce na `SolaxSimulatorV5` jako offline fallback uživatel odkazuje na Solax Cloud sim („myslím že v7“, plánovaná jako plná součást serveru what_if, bod 9; verzi ověří WI-095). Otázky §5 jsou zodpovězené.*
- Audit `solax_project` (§1): `SolaxSimulatorV5` = 1 měnič, 1 pole, 1 baterie; `CloudClient.fetchConfig()` se nevolá (Cloud mock nastavení fyziku neovlivní), spotřebiče se odečítají až po `sim.step()`; Cloud mock `powerdc1/2` = půlení `pv/2`, `phasePower` statické. Home Sim (`simulace/home`) má vlastní PV/baterii (`energy-model.js`) nezávislou na `solax_project`.
- Plán (§3–4): `inverters[]` 1–3 ks Leader/Follower bez paralel boxu, 2 MPPT + stringy na měnič, baterie `per_inverter` (výchozí) / `shared_virtual`, rozšíření `/internal/datalog` a MQTT při zachování `physicsToCloudBattery()`; rozpad Z1–Z4 (Z4 = přepojení na `POST /v0/electro/fve/step` z [[workshop-elektro]] §3). Schémata jsou „návrh, nezměřeno“; otázky §5 čekají na uživatele. Nálezy N1–N3 (věty bez zdroje o vyrovnávání SOC přes CAN a sdílení stacku) v review `agent_pool/shared/reviews/WI-059.md`.
