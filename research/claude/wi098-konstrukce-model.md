# WI-098 — Konstrukce: model stavby domů, sítí a rozvodů (návrh v1)

**Stav:** Research (`WI-098`, T3 z WI-096), bez změny kódu. Návrh, ne rozhodnutí: ADR z něj vznikne až po rozhodnutí uživatele (brief WI-098 §Úkol).
**Zadání:** bod 11 uživatele 2026-12-05 „Ve what_if budeme mít konstrukční část- stavění domů, sítí, rozvodů...“ (`decisions/USER_DECISIONS.md:420`, D-051 `decisions/DECISION_LOG.md:81`); T3 navržený ve WI-096 (`research/claude/wi096-planmaker-konstrukce.md:123`).
**Rozsah v1:** výchozí odpověď na Q2 z WI-096 (`wi096-planmaker-konstrukce.md:139`): budova + elektro, potrubí a datové sítě jen jako rozšiřitelné místo. Jiná odpověď uživatele mění rozpad v §3, model v §2 ne.
**Třídy důkazů** (jako `research/claude/wi041-elektro-architecture.md:4`): `[V]` ověřeno v této relaci (`path:řádky`), `[O]` návrh / odhad, `návrh, nezměřeno`. Cesty `plan_maker/` jsou relativní k `D:/workspace/zonio_app/simulace/plan_maker/`. Zkratky: `wi041` = `research/claude/wi041-elektro-architecture.md`, `wi060` = `research/claude/wi060-elektro-r3-planmaker.md`, `wi095` = `research/claude/wi095-elektro-r4-odpovedi-20261205.md`, `wi096` = `research/claude/wi096-planmaker-konstrukce.md`, `Final` = `research/gpt/final_for_orchestrator.md`.

---

## 0. Shrnutí

1. Dnešní `BuildingSpec` a `BuildingGenerator` popisují **holou nosnou kostru**: patra s výškami, jednu desku na patro (jen tloušťka), sloupy, jádro se šachtami výtahů a schodišť a půdorysné sloty. Zdi, otvory, prostupy, trasy, střecha, montážní kotvy, identita s revizí ani vrstva hráčských úprav neexistují (§1.2).
2. Navržený model má pět vrstev: **generovaný základ** (L0) → **žurnál konstrukčních mutací** na budovu (L1) → **efektivní konstrukce** jako čistá funkce `Apply(L0, L1)` (L2) → **doménové grafy** (elektro WI-041, později potrubí a data) nad prvky konstrukce (L3) → **projekce** (výkaz materiálu, kolize, navigace, replikace do Unity) (L4) (§2.2). Je to zobecnění duality „generátor + žurnál“ z `wi041:94-111` z elektra na celou konstrukci.
3. Konstrukční operace jsou idempotentní příkazy se třemi fázemi podle ADR-013 (commit → konvergence projekcí → aktivace), s revizí na prvek a `structure_revision` na budovu. Globální skalár se nepoužívá (ADR-013 bod 2, 7) (§2.4).
4. Elektro se na konstrukci váže třemi vazbami: montáž přístroje na **kotvu hostitelského prvku**, kabel vede **nosnými trasami** (žlab, trubka, stoupačka), které patří konstrukci a jsou doménově neutrální, a přechod deskou nebo zdí vyžaduje **prostup** nebo stoupačku. `CutPenetration` se proto stěhuje z elektro žurnálu do konstrukčního (§2.6, rozdíl proti `wi041:108` je v §4 R3).
5. Výkaz materiálu je **odvozená projekce** se svou verzí. Pravidla jsou převzatá z `plan_maker/public/modules/09-material.js` s opravami z WI-060 §3.2: 3D délka, průběžný přístroj 2× svisle, rozvaděč z výšek, přechody výšek jako geometrie. Výšky jsou parametry profilu (§2.8).
6. Rozpad: 7 implementačních kroků K1–K7. Konstrukční jádro (K1–K3, K6) na bráně WI-043 nezávisí, elektro vazba a výkaz kabelů (K4, K5a = T1) ano (§3). Pět otázek pro uživatele má každá výchozí odpověď (§5).

---

## 1. Inventura současného stavu `[V]`

### 1.1 Co dnes popisuje `BuildingSpec` a generátor

| Oblast | Stav v kódu a datech | Zdroj |
| --- | --- | --- |
| Souřadnice | Lokální metry budovy: půdorys `[0, width]` (východ) × `[0, depth]` (sever), `y` nahoru od základny 0. | `src/WhatIf.Workshop/BuildingModel.cs:26-29` |
| Vstup `BuildingSpec` | `id`, `width`, `depth`, `floorCount`, `groundFloorHeight`, `floorHeight`, `slabThickness`, `columnSpacing`, `slotKinds[]`, `core`, `bands[]`. | `BuildingModel.cs:30-44` |
| Jádro a šachty | `CoreSpec` je obdélník přes všechna patra, obsahuje `ShaftSpec[]` (`id`, `kind`, obdélník, `doorSide`, `landingOffset`). Druhy šachet jsou jen `elevator` a `stair`, jiný druh generátor odmítne. | `BuildingModel.cs:5-9,46-75`; `src/WhatIf.Workshop/BuildingGenerator.cs:210-213` |
| Dveře | Dveře nejsou prvek. Generátor u šachty dopočte jen práh `doorX/doorZ` na hraně **jádra** podle `doorSide` a bod výstupu `landingX/Z` (výchozí odstup 0,5 m). Výstup mimo půdorys je chyba. | `BuildingGenerator.cs:232-276`; `BuildingModel.cs:122-141`; výchozí `BuildingGenerator.cs:19` |
| Pásy pater | `FloorBandSpec` přepíše pro souvislý rozsah pater výšku, rozteč sloupů a druhy slotů. Pásy se nesmí překrývat, `columnSpacing == 0` je hala se sloupy jen po obvodu. | `BuildingModel.cs:77-90`; `BuildingGenerator.cs:107-165` |
| Patro | `FloorDef`: `index`, `elevation` (součet výšek pater pod ním), `height`, `slabThickness`, `bandId`, `columns[]`, `slots[]`. | `BuildingModel.cs:143-157`; `BuildingGenerator.cs:65-93` |
| Deska | Jen číslo `slabThickness`, stejné pro všechna patra (validace: menší než výška patra). Geometrii, otvory ani prostupy deska nemá. | `BuildingModel.cs:39,153`; `BuildingGenerator.cs:52-55` |
| Sloupy | Mřížka podle rozteče, v hale jen obvod, uvnitř jádra se vynechají. Pevný rozměr 0,6 m (konstanta v kódu, ne měření). ID `"f{patro}-c{pořadí}"`. | `BuildingGenerator.cs:20,308-356` (ID `:345`) |
| Sloty | Nepřekrývající se obdélníky na podlaze mimo jádro, po buňkách mřížky. Buňka, kterou protíná jádro, se rozdělí na 4 pásy. ID `"f{patro}-s{pořadí}"`, `allowedKinds[]`. | `BuildingGenerator.cs:358-447` (ID `:439`); `BuildingModel.cs:172-184` |
| Determinismus | `Generate` je čistá funkce `BuildingSpec → BuildingDef`. Seznam úprav hráče nemá. | `BuildingGenerator.cs:28-105`; také `wi041:27` |
| Data `v0` | `building.skyscraper.v0`: 160 × 120 m, 108 pater, přízemí 8 m, patro 3,6 m, deska 0,3 m, rozteč 8 m, jádro 36 × 20 m na (62, 50), 8 výtahů + 2 schodiště, pásy `tech-base`, `datacenter`, `karting` (hala), `shooting` (hala), `tech-mid`, `tech-top`. | `data/workshop/building.skyscraper.v0.json:1-20,100-190` |
| Kdo budovu používá | Server ji generuje přes registr `IBuildingGenerator`. `ZonioUnitRegistry` umisťuje jednotky do prvního volného slotu patra 0 (`placement.slotId`), záloha je pevný bod u stolu. | `src/WhatIf.Workshop/WorkshopDefaults.cs:176`; `src/WhatIf.Workshop.Server/WorkshopServerHost.cs:193`; `src/WhatIf.Workshop.Server/ZonioUnitRegistry.cs:752-808`; `ProtocolModels.cs:258-267` |
| Revize dnes | Registr jednotek má jeden čítač `_catalogRevision`, který každá změna zvýší o 1. | `ZonioUnitRegistry.cs:39,190,238,264,285` |
| Trvalé uložení | Atomický zápis `tmp` + `Flush(true)` + `File.Move(overwrite)`. | `src/WhatIf.Workshop.Server/WorkshopStateStore.cs:105-137` (`File.Move` `:121`) |
| Parcely | `SiteElementDef` (`plotId`, `kind`, poloha, rozměry) nemá vlastní `id`. | `src/WhatIf.Workshop/SiteLayout.cs:27-37`; nález i ve `wi041:23` |

### 1.2 Co z konstrukce chybí

| Chybí | Důsledek | Zdroj stavu |
| --- | --- | --- |
| **Zdi** (obvodové, jádra, příčky) | Model zdi nemá. Jádro je jen obdélník. Fasáda a vnitřní dělení nejsou adresovatelné, takže chybí plocha pro montáž, okna, prostupy i FVE na fasádě (bod 5 uživatele, `wi095:103`). | `BuildingModel.cs:30-184` (žádný typ zdi) |
| **Deska jako prvek** | Desku nejde adresovat, mít v ní otvor ani prostup. | `BuildingModel.cs:153` |
| **Otvory** (dveře, okna) | Dveře jsou jen bod na hraně jádra. Okna nejsou. WI-087 má ID otvoru teprve odvodit „z identifikované budovy, patra a polohy generátoru“. | `BuildingGenerator.cs:232-269`; `.planning/what-if/tasks/WI-087.md:17` |
| **Prostupy** deskou a zdí | Prostupy nejsou. Elektro návrh je zatím jen popisuje (`BuildingPenetrationDef`). | `wi041:25,118` |
| **Trasy** (žlab, trubka, lišta, stoupačka) | Tras není. Elektro šachty v jádru generátor ani nepřijme (jen `elevator`/`stair`). | `BuildingGenerator.cs:210-213`; `wi041:25,101,117` |
| **Střecha** | Střecha není, jen `totalHeight`. Střecha jako plocha pro FVE (bod 5, `wi095:103`) chybí. | `BuildingModel.cs:102`; `BuildingGenerator.cs:101` |
| **Montážní plochy a kotvy** | `SlotDef` je jen půdorysný obdélník na podlaze, bez stěny, stropu a výšky. | `BuildingModel.cs:172-184`; `wi041:24` |
| **Identita a revize prvků** | ID sloupů a slotů jsou pořadová čísla. Pro stejný `BuildingSpec` jsou deterministická, ale změna rozteče nebo pásu je přečísluje (§4 R4). Revize, vlastník ani původ (`generated`/`player`) neexistují. | `BuildingGenerator.cs:345,439` |
| **Vrstva hráčských úprav** | Chybí žurnál i operace, budova je jen výstup generátoru. | `BuildingGenerator.cs:28`; `wi041:27` |
| **Místnosti / zóny** | Chybí. V plan_makeru je nese až oddělený `manifest` virtuálního domu, ne formát plánu. | `wi096:37` |

### 1.3 ADR-013 (mutace světa): co platí a co je návrh

- **Accepted:** první verze přijímá stavby jen v jednom regionu. Ekonomická transakce se potvrzuje v regionálním žurnálu (USER-005, USER-004) (`decisions/ADR/ADR-013-world-mutation.md:19,38-40`).
- **Proposed (conditional) do V4:** tři oddělené fáze (commit, konvergence, aktivace) bez jedné globální bariéry; oddělené `state_version`, `structure_revision` a `RevisionVector`; kandidát B3 (`MutationCommitted` s `effective_instant = T`, `ProjectionStatus`); účinnost `T > W`; fyzikální krok jen nad jedním neměnným pohledem (`ADR-013-world-mutation.md:21-27,41`).
- Vlastnictví podle Final §2.5: mutace zapisuje strukturální fakt a revize, kolize staví Physics, projekce Environment, průjezdnost Navigation, verze publikuje Replication (`Final:276-288`; `ADR-013-world-mutation.md:14`). Příklad mostu: commit ještě neznamená hotovou kolizi, navigaci ani vizuál v Unity (`Final:268-275`).
- V4 ověřuje neměnnou identitu a revizi, žádné přepsání novější revize, aktivaci jen v povoleném okamžiku, nezávislou obnovu projekcí a žádný starý collider po bariéře (`ADR-013-world-mutation.md:34`). Odpovídající test „Bridge construction“ je v `research/gpt/gpt05.md:1006-1013`.
- Determinismus: konstrukce je D3 pro výsledky mutací („Versioned operations and geometry“). D3 znamená „Identical output for identical versioned inputs“. Identita světa: D3 „Stable canonical identifiers“. Pořadí regionálních mutací: D3 (`research/gpt/gpt07.md:29,656-658,661`).
- Potvrzená stavba = nulová ztráta po trvanlivém zápisu (D-022, `decisions/DECISION_LOG.md:52`).
- Doporučení GPT-03: oddělit logickou identitu stavby od dynamické fyzikální konektivity (`research/gpt/gpt03.md:896-902`).
- Otevřený je jednotný životní cyklus entity (přidělení identity, vlastnictví, rodič–potomek, tombstone) (`Final:727-738`).

### 1.4 WI-041 (elektro graf) a WI-095

- Dualita: vrstva 0 je deterministický páteřní generátor (`ElectroBackboneGenerator`) z `BuildingDef` + `SiteDef`, vrstva 1 serverový žurnál idempotentních mutací (`ElectroMutationLog`). Výsledkem je `EffectiveElectroGraph = ApplyMutations(Generate(...), MutationLog)`. Kolize s změněnou budovou dá stav `detached` / `needs-reroute` místo pádu (`wi041:94-111`).
- Mutace hráče: komponenty, kabely, svorky, úseky tras, **`CutPenetration` / `SealPenetration`**, jističe, `TombstoneGenerated` (`wi041:103-110`).
- Návrhy prvků budovy: `ElectroRouteSegmentDef` (druh, rozsah, patro, `start/end`, rozměry, plnění), `BuildingPenetrationDef` (deska v jádru / v poli / zeď, `fireSealed`, validace proti jádru, sloupům a tloušťce desky), rozvaděčové niky jako nové `SlotKinds` (`wi041:113-119`).
- Kabel nese `routeSegmentIds[]` a `lengthMeters` „vypočtená z geometrie… nikdy neuhodnutá konstanta“ (`wi041:74-75`). Umístění komponenty má `mountSurface` (`floor|wall|ceiling|rack|riser|enclosure`) a `parentComponentId` (`wi041:43`).
- Doménová maska elektra už obsahuje i sítě `net-eth`, `net-rs485`, `net-fiber` (`wi041:41,54`).
- WI-095: rozpad E1–E4 platí s úpravami. FVE je ve WI-043 jen uzel se svorkami bez fyziky, výkon a SOC čte elektro služba ze Zonio sim (`wi095:146-150,300-309`). Hodnoty uzlů, svorek a průřezů jsou návrh, dokud neprojde validace (bod 12, brána WI-043). Model je proto nefixuje (brief WI-098 §Kontext).

### 1.5 WI-096 §3–4

- Doporučení B: portuje se znalost, ne kód. Pravidla výkazu kabelů jako specifikace serverového výpočtu s opravami z WI-060 §3.2, výšky jako parametry, ke každé známé chybě regresní test (`wi096:98-105`).
- Výkaz v What If = serverová projekce nad efektivním grafem stavby (kabely podle `cableSpecId`, krabice, žlaby, prostupy, přístroje), ne samostatný dokument (`wi096:103`).
- T1 (pravidla výkazu, brána WI-043, S), T2 (katalog 8 symbolů → `catalogId`, S), T3 (tento ticket), T4 (volitelný import `plan-editor-v2`, jen po Q1 = „rozvíjet“) (`wi096:119-124`).

### 1.6 Souběžné tickety, které se konstrukce dotýkají

| Ticket | Co zavádí | Vztah ke konstrukci |
| --- | --- | --- |
| WI-084 (běží) | Odděluje `definitionId` (typ), `spawnId` (výskyt) a `unitId`. Zavádí revize a idempotentní operace vytvoření, uchopení, umístění, přesunu a zrušení. | Stejné schéma identity a revizí má mít konstrukce, třetí schéma nevymýšlet (§2.3). `.planning/what-if/tasks/WI-084.md:17-18` |
| WI-087 (todo) | Stabilní ID otvoru z budovy, patra a polohy generátoru, okno v otvoru, montážní kotvy. Odebrání obsazeného okna v prvním řezu odmítne. | První konstrukční prvky (otvor, kotva) vzniknou tady. Musí sedět na pravidla §2.3 a §2.4. `.planning/what-if/tasks/WI-087.md:17-18,24` |
| WI-090 (blocked) | Kabel se `spawnId`, oběma konci, trasou, stavem a revizí. Graf odděluje napájení od montáže a logických vazeb. | Trasa kabelu = odkaz na nosné trasy konstrukce (§2.6). `.planning/what-if/tasks/WI-090.md:17-19` |
| WI-043 (blocked, brána) | Implementační jádro elektra po validaci uživatelem. | K4 a K5a jsou za branou (§3). `.planning/what-if/tasks/WI-043.md:13,21` |

---

## 2. Model konstrukce v1 `[O]`

### 2.1 Zásady (každá má zdroj)

1. Server je autorita, Unity posílá jen příkazy a zobrazuje potvrzený stav (D-001, D-034; `decisions/DECISION_LOG.md:31,64`).
2. Stavba je verzovaná mutace světa se třemi fázemi (ADR-013 bod 1–4, `ADR-013-world-mutation.md:21-24`). Výsledek mutace je D3 (`research/gpt/gpt07.md:661`).
3. Mutace zapisuje jen strukturální fakt. Odvozené reprezentace (kolize, navigace, výkaz, vizuál) vlastní jejich subsystémy jako projekce s vlastní verzí (`Final:280-286`; `ADR-013-world-mutation.md:31`).
4. Hráč nikdy needituje generovaný dokument. Generovaný základ + žurnál úprav = efektivní stav (`wi041:96-111`, zobecněno z elektra na konstrukci).
5. Logická identita konstrukce je oddělená od fyzikální konektivity (`research/gpt/gpt03.md:902`). Prvek má ID nezávislé na tom, jak ho Physics rozdělí do ostrovů.
6. v1 = stavby v jednom regionu, transakce v regionálním žurnálu (ADR-013 bod 0, Accepted, `ADR-013-world-mutation.md:19`). Budova je v jednom regionu celá, proto žurnál stačí po budovách.
7. Souřadnice konstrukce jsou lokální metry budovy s `y` nahoru (`BuildingModel.cs:28`). Rozpor s WI-060 je v §4 R1.

### 2.2 Vrstvy

| Vrstva | Obsah | Kdo ji vlastní | Determinismus |
| --- | --- | --- | --- |
| **L0 Generovaný základ** | `BuildingDef = BuildingGenerator.Generate(spec)` (dnes) + nově odvozené konstrukční prvky: deska patra, obvodové zdi, zdi jádra, otvory šachet, střecha. Vazba na `specHash` + `generatorVersion`. | generátor (C#, na serveru, D-030 `DECISION_LOG.md:60`) | D3, čistá funkce |
| **L1 Žurnál konstrukce** | Uspořádaný seznam potvrzených příkazů na budovu (`ConstructionCommit`), trvanlivě zapsaný před potvrzením (D-022). | konstrukční služba serveru | D3 pořadí v regionu (`gpt07.md:658`) |
| **L2 Efektivní konstrukce** | `EffectiveConstruction = Apply(L0, L1)`: množina prvků s ID, revizí, původem, vlastníkem a stavem. | konstrukční služba | D3 (stejný L0 + stejný L1 → stejný výsledek) |
| **L3 Doménové grafy** | Elektro (`EffectiveElectroGraph`, `wi041:111`) a později potrubí a data. Uzly a hrany odkazují na prvky L2 podle ID. | doménové služby (elektro: elektro služba What If, `wi095:171`) | podle domény |
| **L4 Projekce** | výkaz materiálu (§2.8), kolize/fyzika, navigace, replikační snapshot a delta pro Unity, náhled. | Physics, Navigation, Replication, výkaz (`Final:282-286`) | každá s vlastní verzí a `ProjectionStatus` (`ADR-013-world-mutation.md:23`) |

Proč L0 rozšířit o odvozené prvky a nepřidávat je do `BuildingSpec`: zdi, desky a střecha jsou z dnešního spec jednoznačně odvoditelné (obvod půdorysu, obdélník jádra, výšky pater). Jejich vygenerování vstup nemění, takže `building.skyscraper.v0.json` zůstane platný. Nová pole `BuildingSpec` (např. skladba fasády) přijdou až s potřebou a s novou verzí generátoru.

### 2.3 Entity v1, identita, revize, vlastník

**Společná hlavička každého prvku** (`ConstructionElementDef`, konvence DTO jako `wi041:33`: `[Serializable]`, camelCase pole, pole místo slovníků):

| Pole | Význam |
| --- | --- |
| `elementId` | Stabilní ID (pravidla níže). |
| `kind` | `slab`, `wall`, `column`, `shaft`, `opening`, `penetration`, `carrier`, `mount`, `roof` (v1). |
| `definitionId` | Typ nebo skladba z katalogu (např. `wall.facade.glass`, `carrier.tray.200x60`). Význam jako `definitionId` ve WI-084 (`tasks/WI-084.md:17`). |
| `origin` | `generated` / `player`. |
| `ownerId` | Vlastník: `system` pro generované, jinak aktér, který prvek potvrdil. Vymáhání práv je otázka QK3 (§5) a ekonomiky (OQ-07, `Final:721-723`). |
| `hostElementId` | Rodič: otvor a prostup → zeď nebo deska; kotva → zeď, deska, strop nebo sloup; nosná trasa → patro nebo šachta. |
| `elementRevision` | Zvýší se při každém potvrzeném příkazu, který prvek mění. Nikdy neklesá. |
| `state` | `active` / `tombstoned` / `detached` (vazba na zmizelý prvek L0, `wi041:111`). |
| `geometry` | Podle druhu, v lokálních metrech budovy (`y` nahoru). |

**Druhy v1:**

| Druh | Geometrie a pole | Generovaný (L0) | Hráč (L1) |
| --- | --- | --- | --- |
| `slab` | patro, obdélník půdorysu minus jádro, `thickness` = `FloorDef.slabThickness` | 1 na patro | ne (v1) |
| `wall` | osa `start(x,z)`–`end(x,z)`, `floorFrom..floorTo`, `thickness`, `height`, `structural` (bool), `side` u fasády | obvod (4 na patro), zdi jádra | příčky (`structural = false`) |
| `column` | dnešní `ColumnDef` | ano | ne (nosný, nesmí se protnout, `wi041:118`) |
| `shaft` | dnešní `ShaftDef` + nové druhy `riser-power`, `riser-data` (`wi041:101`) | ano | ne (v1, šachty mění jen spec) |
| `opening` | v zdi: `offset` podél osy, `sill`, `width`, `height`, `openingKind` (`door`/`window`/`generic`) | dveře šachet z dnešního prahu (`BuildingGenerator.cs:232-269`), okna fasády podle WI-087 | ano |
| `penetration` | v desce nebo zdi: obdélník / kruh, `fireSealed`, `kindHint` (`slab-core`/`slab-field`/`wall`, `wi041:118`) | stoupačky v jádru | ano |
| `carrier` | nosná trasa: polyline bodů `(x,y,z)`, `carrierKind` (`tray`/`conduit`/`trunking`/`riser`/`duct`, `wi041:117`), průřez, `allowedDomains[]`, `maxFillPct` (`návrh, nezměřeno`) | obvodové žlaby a páteřní stoupačky (`wi041:101-102`) | ano |
| `mount` | kotva na ploše hostitele: `surface` (`floor`/`wall`/`ceiling`/`rack`/`riser`/`enclosure`, jako `wi041:43`), lokální `(u, v)` na ploše a `y` | ne | ano (WI-087 kotvy) |
| `roof` | horní plocha nad posledním patrem | 1 | ne |

Sloty (`SlotDef`) zůstávají pro zpětnou kompatibilitu (`ZonioUnitRegistry.cs:768-796`). Nový `mount` se `surface = floor` je jejich obecnější náhrada. Migraci řeší K3.

**Pravidla identity:**

1. **Generované prvky dostávají sémantický klíč, ne pořadové číslo:** `gen:<buildingId>:<kind>:<klíč>`, kde klíč je složený z geometrických os. Příklady: `gen:building.skyscraper.v0:wall:f12:south`, `…:slab:f12`, `…:column:f12:x8:z16` (souřadnice průsečíku mřížky v metrech), `…:opening:f12:shaft-e1`. Dnešní ID `f{f}-c{n}` a `f{f}-s{n}` (`BuildingGenerator.cs:345,439`) jsou pro stejný spec deterministická, ale změna rozteče je přečísluje a odkazy z žurnálu by ukazovaly na jiný prvek (§4 R4). Je to stejný princip jako ve WI-087 „z budovy, patra a polohy generátoru“ (`tasks/WI-087.md:17`). Stará ID zůstanou jako alias, kvůli `placement.slotId` (`ProtocolModels.cs:262`).
2. **Prvky hráče dostávají ID od serveru při commitu, ne od klienta:** `cx:<buildingId>:<journalSeq>:<opIndex>`. Odvozené z pořadí v žurnálu, takže přehrání žurnálu dá stejná ID (D3, `gpt07.md:656`). Klient posílá jen `clientRef` pro spárování odpovědi. ID z `Date.now()` + `Math.random()` jako v plan_makeru je vyloučené (`plan_maker/public/modules/01-state.js:17-19`; `wi096:79`).
3. **Výskyt vs. typ** jako ve WI-084: `elementId` je výskyt, `definitionId` typ (`tasks/WI-084.md:17`). Předmět spawnovaný hráčem (okno, svítidlo) má `spawnId` podle WI-084/087. Konstrukční vztah (okno v otvoru) je `mount` / `opening` s odkazem na tento `spawnId`. Druhou identitu téhož předmětu konstrukce nezavádí.

**Revize:**

- `elementRevision` na prvek (optimistická souběžnost, V4 „žádné přepsání novější revize“, `ADR-013-world-mutation.md:34`).
- `structure_revision` na budovu = délka potvrzeného žurnálu. Je to složka regionálního `RevisionVector` (`ADR-013-world-mutation.md:22-23`). Globální skalár se nezavádí. Registrový `_catalogRevision` (`ZonioUnitRegistry.cs:39`) se pro konstrukci nepoužije (§4 R5).
- Projekce nesou `(structure_revision, revize doménového grafu, verze profilu)` (§2.8).

### 2.4 Konstrukční operace jako mutace

**Obálka příkazu (klient → server):** `{ commandId, idempotencyKey, actorId, buildingId, baseStructureRevision, ops[] }`. Každá operace v `ops[]` uvádí cílové `elementId` a `expectedRevision`. Idempotence je stejná jako u stávajících zápisů (`idempotencyKey`, `ZonioUnitRegistry.cs:180`; `wi041:104`).

**Životní cyklus (ADR-013 bod 1–4):**

1. **Validace na serveru** nad L2 v `baseStructureRevision`. Výsledek je deterministický, se strojovým kódem důvodu (styl jako validátor 6a, `wi060:137-152`).
2. **Commit:** trvanlivý zápis do žurnálu (atomický vzor `WorkshopStateStore.cs:105-137`), `structure_revision += 1`, `MutationCommitted { effective_instant = T }` (`ADR-013-world-mutation.md:23-24`). Odpověď: `committed` / `rejected{code}` / `duplicate` (stejný `idempotencyKey` vrátí původní výsledek).
3. **Konvergence:** projekce L4 přepočítají dotčené prvky, každá hlásí svůj `ProjectionStatus` (`Pending/Prepared/Active/...`).
4. **Aktivace:** fyzika použije nový pohled od `T` (`ADR-013-world-mutation.md:24-25`). Unity smí zobrazit „postaveno“ až s potvrzenou revizí. Kolize a navigace se mohou zpozdit a klient to nesmí zastírat (`research/gpt/gpt05.md:1013`).

`ops[]` jednoho příkazu je atomický (vše nebo nic) uvnitř jedné budovy, tedy jednoho regionu (ADR-013 bod 0). Víceregionální stavba je mimo v1 (PE-018, ADR-014, `ADR-013-world-mutation.md:19,42`).

**Operace v1:**

| Operace | Klíčové podmínky validace (deterministické) | Dotčené projekce |
| --- | --- | --- |
| `PlaceWall` / `RemoveWall` | jen `structural = false` v1. Osa uvnitř půdorysu a mimo jádro. Nesmí protnout sloup ani šachtu. | kolize, navigace, výkaz, vizuál |
| `CutOpening` / `FillOpening` | hostitel = zeď. Otvor leží celý ve zdi a nepřekrývá jiný otvor. V nosné zdi jen do limitu (`návrh, nezměřeno`). | kolize, navigace, vizuál |
| `CutPenetration` / `SealPenetration` | hostitel = deska nebo zeď. Nesmí protnout sloup (`wi041:118`). Tloušťka = tloušťka hostitele. `fireSealed` je stav prostupu (povinnost ucpávky je otevřená otázka WI-041, `wi041:176-177`). | výkaz, vizuál |
| `AddCarrier` / `RemoveCarrier` | polyline v rámci budovy. Úsek mezi patry musí vést `riser` šachtou nebo prostupem (§2.6). Úsek skrz zeď vede prostupem nebo otvorem. | výkaz, vizuál, doménové grafy (dostupné trasy) |
| `AddMount` / `RemoveMount` | bod leží na ploše hostitele (`surface`) a uvnitř jeho hranic | doménové grafy, vizuál |
| `SetDefinition` | změna skladby nebo typu (např. žlab 200→300) se zachováním ID, kontrola plnění u nosné trasy | výkaz, vizuál |
| `TombstoneGenerated` / `RestoreGenerated` | skryje nebo vrátí generovaný prvek L0, který není `structural` (stejný princip jako `wi041:110`) | vše dotčené |

**Odebrání prvku se závislostmi** (zeď s otvorem, deska s prostupem, kterým vede nosná trasa, nosná trasa s kabelem, kotva s přístrojem): v1 operaci odmítne s kódem `has-dependents` a seznamem závislých ID. Stejné pravidlo má první řez WI-087 (`tasks/WI-087.md:24`). Kaskádové odebrání je otázka QK5 (§5).

**Pohyb prvku** (`Move*`) v1 není: hráč ho provede jako `Remove` + `Place` v jednom atomickém příkazu. ID se tím změní. Zachování ID při posunu přijde s potřebou (vazby by se musely přepočítat).

### 2.5 Generované vs. hráčem změněné

- Hráč L0 nemění. Jeho změny jsou jen v L1, generované prvky skrývá `TombstoneGenerated` (`wi041:104,110`).
- Žurnál je vázán na `baseSpecHash` + `generatorVersion`. Změna `BuildingSpec` (správa nebo design, v1 ne hráč) vytvoří nový L0. Server pak přehraje L1 nad novým L0 a znovu validuje každou operaci. Operace, jejíž hostitel zmizel nebo už nevyhoví, se nezahodí: prvek přejde do `state = detached` s důvodem (`wi041:111`) a hráč ho vidí. Sémantické klíče (§2.3 bod 1) drží co nejvíc hostitelů napříč změnou spec.
- Stejný spec + stejný žurnál → stejný L2 bit po bitu (D3, `gpt07.md:29,661`). Na tom stojí regresní test K2.
- Elektro generátor (`ElectroBackboneGenerator`, `wi041:98-102`) staví nad L2. Při detached hostiteli má generovaná elektro hrana stav `needs-reroute` (`wi041:111`).

### 2.6 Vazba elektro grafu WI-041 na konstrukci

| Vazba | Návrh | Proč / zdroj |
| --- | --- | --- |
| **Montáž přístroje** | `ElectroPlacement` dostane `hostElementId` + `mountId`. `mountSurface` (`wi041:43`) se odvodí z kotvy. `slotId` zůstává jako alias. | Kotva je konstrukční prvek se závislostmi (§2.4) a WI-087 kotvy už zavádí (`tasks/WI-087.md:17-18`). |
| **Trasa kabelu** | `ElectroCableDef.routeSegmentIds[]` (`wi041:74`) odkazuje na úseky **konstrukčních nosných tras** (`carrier`). `ElectroRouteSegmentDef` (`wi041:117`) se tím stává konstrukčním prvkem s `allowedDomains` místo elektro DTO. Krátký úsek „volně“ od trasy ke kotvě je část kabelu (svislý svod, §2.8 R2). | Jeden žlab nese silnoproud i data. Výkaz počítá žlab jednou. Plnění se počítá přes všechny domény. Doménově neutrální nosná trasa je rozšiřitelné místo pro potrubí a data (§2.7). |
| **Přechod deskou** | Kabel, jehož trasa mění patro, musí vést nosnou trasou `riser` v šachtě `riser-*` nebo přes `penetration` v desce. Jinak je validace `rejected{crosses-slab-without-penetration}`. | `wi041:25,118`; brief WI-098 §Úkol 2 („prostup deskou“) |
| **Přechod zdí** | Úsek nosné trasy přes zeď vyžaduje `penetration` nebo `opening` v té zdi. | totéž pro zdi |
| **Stoupačky v jádru** | Nové druhy šachet `riser-power`, `riser-data` (`wi041:101`). Generátor je dnes odmítne (`BuildingGenerator.cs:210-213`), K1 je musí povolit s ohledem na kompatibilitu `WhatIf.Workshop.dll` v race_game (`wi041:88`). | — |
| **Prostup jako vlastník** | `CutPenetration` / `SealPenetration` patří do konstrukčního žurnálu, ne do `ElectroMutationLog` (`wi041:108`). Elektro na prostup jen odkazuje. | Prostup potřebuje i potrubí a data a mění desku nebo zeď (strukturální fakt, `Final:280`). Rozdíl proti WI-041 hlásím v §4 R3. |
| **Délka kabelu** | `lengthMeters` = součet 3D délek úseků nosných tras na cestě kabelu + svislé svody ke kotvám + rezervy (parametry) (§2.8). | `wi041:75`; `wi060:100-106` |
| **FVE na fasádě a střeše** | Pole panelů je uzel na kotvách `wall` (fasáda) nebo `roof`. Konstrukce dává plochu a kotvy, výkon počítá Zonio sim, elektro služba ho čte (D-051 bod 8). | `wi095:103,169`; `wi095:308` |
| **Co model nefixuje** | `catalogId`, svorky, průřezy, jištění, hodnoty WI-095 §10.2. Jsou to návrhy do validace (bod 12, brána WI-043). | brief WI-098 §Kontext; `wi095:300-317` |

Hranice zůstává (`wi041:83-88`; `tasks/WI-090.md:18`): konstrukce = kde věc je a čím vede, elektro = co je s čím spojené a co teče, Zonio vazba = logika FW. Napájení vyhodnocuje elektro služba z grafu (`tasks/WI-090.md:19`), konstrukce nic nepočítá.

### 2.7 Rozšiřitelné místo: potrubí a datové sítě (doména na hraně grafu)

- Doménový graf má tvar `DomainEdge { edgeId, domain, definitionId, endpoints[] (mountId nebo port uzlu), carrierIds[], geometryMode }`. Elektro kabel je `DomainEdge` s `domain ∈ power-*/net-*` (`wi041:41`).
- `carrier.allowedDomains[]` řekne, co nosná trasa smí nést: `power-lv`, `net-eth` a později `water`, `sewer`, `hvac`, `gas`. Validace odmítne nepovolenou doménu.
- `geometryMode = carried` (kabel ve žlabu) / `self` (potrubí je samo sobě nosnou trasou a jeho geometrie je hrana). Potrubí proto nepotřebuje samostatný `carrier`, prostupy a otvory ale sdílí s elektrem.
- **Datové sítě:** fyzická vrstva (kabel `utp-cat6a`, porty `net-eth`) už je v elektro grafu WI-041 (`wi041:41,54,69`). Logická topologie sítě (switching, VLAN, adresy) by byla nová doména. V1 ji podle výchozí Q2 nemá. Rozpor v pojmu „datové sítě“ je v §4 R2.
- Fyzika jiných domén (průtok, tlak, teplota) v1 není. Model dává jen místo: ID, geometrii, prostupy a výkaz.

### 2.8 Výkaz materiálu jako odvozená projekce

**Definice:** `MaterialTakeoff = Project(L2, L3, Profile)`. Výkaz se neukládá jako autorita: přepočítá se a nese verzi `(structure_revision, electroGraphRevision, profileId@version)`. Projekce má vlastní verzi a obnovu (`ADR-013-world-mutation.md:31`; `wi096:103`). Počítá ho server, Unity ho jen zobrazuje (D-034). Jazyk služby neurčuji (WI-096 R2, `wi096:134`).

**Pravidla pro kabely** (z `09-material.js` přes WI-096 §3 B1 a WI-060 §3.2):

| # | Pravidlo v What If | Původ v plan_makeru | Oprava / zdroj |
| --- | --- | --- | --- |
| R1 | Délka úseku = 3D vzdálenost bodů nosné trasy, `√(Δx²+Δy²+Δz²)`. V pravoúhlém žlabu volitelně součet průmětů. | 2D `Math.hypot(...) * metersPerPixel` (`plan_maker/public/modules/09-material.js:154`) | `wi060:102` |
| R2 | Svislý svod = `|y_trasy − y_kotvy|`. **Koncový** přístroj 1×, **průběžný** (kabel do přístroje vstupuje i vystupuje) 2×. Rozlišuje se podle topologie žil, ne podle pořadí bodů. | `countedDevices` přičte jen jednou, počáteční bod natvrdo `'link'` (`09-material.js:107,136-149,162-167`) | `wi060:30-31,103` |
| R3 | Rozvaděč: od výšky svorky v rozvaděči k výšce nosné trasy + vnitřní rezerva (parametr rozvaděče). | pevný `switchboardDropM` 3 m jednou na trasu (`09-material.js:130-134`) | `wi060:32-33,104` |
| R4 | Přechod mezi trasami různých výšek je geometrie: svislý úsek nosné trasy (nebo rozdíl `y` bodů). Nic se nepřičítá zvlášť. | chybí přechod přívod 3 m → propoj 0,5 m (`09-material.js:125-126,154`) | `wi060:34-35,105` |
| R5 | Třídění úseku na přívod a propoj: ruční volba hráče má přednost, automaticky „po rozvaděči až k prvnímu přístroji = přívod“. | automatika (`09-material.js:125-126`), ruční `segmentKinds` se ignoruje | `wi096:69` |
| R6 | Prořez = procento z délky **po `cableSpecId`**, parametr profilu. | jedno % z celku (`09-material.js:99-100`) | `wi096:43` |
| R7 | Výška přístroje = skutečné `y` jeho kotvy. Výchozí výšky jsou jen parametry profilu pro návrh polohy a pro generátor: zásuvka 0,4 m, vypínač 1,2 m, světlo 2,6 m, rozvaděč 0 m, propoj 0,5 m, přívod 3 m, spád rozvaděče 3 m, prořez 10 %. Jsou to hodnoty z praxe uživatele, v What If nezměřené. | `plan_maker/public/modules/01-state.js:3-15`; výběr výšky podle typu `09-material.js:169-174` | `wi096:44` |

Ke každé ze čtyř známých chyb (R2, R3, R4, R5) jeden regresní test: tři z `wi060:28-35` a ruční třídění z `wi096:69` (`wi096:100`).

**Řádky výkazu v1** (rozšíření z „kabel v m“, `wi096:46,103`):

| Řádek | Jednotka | Pravidlo | Stav pravidla |
| --- | --- | --- | --- |
| Kabely po `cableSpecId` | m (bez prořezu / s prořezem) | R1–R7 | zdroj: plan_maker + WI-060 |
| Nosné trasy po `definitionId` | m | 3D délka polyline | `návrh` |
| Prostupy | ks po druhu + ucpávka ano/ne | počet prvků `penetration` | `návrh` |
| Přístroje po `catalogId` | ks | počet uzlů na kotvách | počty podle typu dnes sčítá jen PDF export (`plan_maker/public/modules/06-export.js:120-152`, podle `wi096:46`) |
| Krabice, lišty, chráničky | ks / m | **pravidlo chybí** (`wi096:46`) | chybějící vstup od uživatele (§5) |
| Zdi, desky, otvory | m², ks | plocha podle `definitionId` | `návrh, nezměřeno`, plan_maker konstrukci nezná (`wi096:37`) |

Výkaz je informativní. Zda stavba spotřebovává materiál z inventáře, je otázka QK2. Transakce s inventářem by šla přes regionální žurnál (USER-004, `ADR-013-world-mutation.md:19`; OQ-07 `Final:721-723`).

### 2.9 Klient a replikace

- Unity dostane snapshot efektivní konstrukce s `structure_revision` a pak delty. Mezera v proudu = resynchronizace (`ADR-013-world-mutation.md:33`).
- Klient posílá jen obálky příkazů (§2.4). Výsledek ukáže až z potvrzení. Neodmítnutý, ale ještě nepotvrzený příkaz smí zobrazit jen jako „čeká“ (D-034).
- Stav projekcí (`ProjectionStatus`) je vidět ve vývojovém panelu (`Pending` u kolize ≠ postaveno, `gpt05.md:1013`).
- Frekvence průběhu stavby „1–10 Hz“ je kandidát GPT (`research/gpt/gpt06.md:192,1053`), `návrh, nezměřeno`. Pro v1 platí jen tehdy, když QK2 zvolí postupnou stavbu.

---

## 3. Rozpad na implementační tickety `[O]`

Velikosti jsou relativní (XS–L), nezměřené. Konstrukční jádro (K1–K3, K6) na bráně WI-043 **nezávisí**: nemá elektro hodnoty, jen konstrukci. Elektro vazba (K4) a výkaz kabelů (K5a = T1 z WI-096) jsou **za branou WI-043** (`tasks/WI-043.md:13,21`; `wi096:121`).

| Krok | Obsah | Write scope (návrh) | Závislosti | Velikost |
| --- | --- | --- | --- | --- |
| **K0** | ADR konstrukce z tohoto návrhu (orchestrátor po rozhodnutí QK1–QK5) | `decisions/ADR/**` | uživatel | XS |
| **K1** | DTO konstrukce (`ConstructionElementDef` a druhy §2.3), sémantická ID generovaných prvků s aliasy starých ID, generátor L0 (deska, obvodové zdi, zdi jádra, otvory šachet, střecha), druhy šachet `riser-*`. Testy determinismu a stability ID při změně rozteče. Kompatibilita `WhatIf.Workshop.dll` v race_game. | `src/WhatIf.Workshop/**`, `tests/WhatIf.Workshop.Tests/**` | K0; sladit s WI-087 (ID otvoru) | M |
| **K2** | Konstrukční žurnál a autorita: obálka příkazu, idempotence, `elementRevision` / `structure_revision`, validace, atomický trvalý zápis, přehrání (replay) = D3 test, `detached` po změně spec, protokol `/v0/construction/*` (snapshot, delta, command). | `src/WhatIf.Workshop.Server/**`, `architecture/workshop/PROTOCOL-v0.md`, testy serveru | K1; vzor identity a revizí z WI-084 | M |
| **K3** | Operace v1 (§2.4): příčky, otvory, prostupy, nosné trasy, kotvy, tombstone. Pravidla závislostí (`has-dependents`), migrace `slotId` → `mount`. | jako K2 | K2 | M |
| **K4** | Vazba elektra: `ElectroPlacement.hostElementId/mountId`, `routeSegmentIds` → nosné trasy, validace přechodu deskou a zdí, přesun `CutPenetration` do konstrukce. | elektro část `src/WhatIf.Workshop*/**` | K3 + **brána WI-043** (E1/E2); WI-090 na ní staví | S |
| **K5a** (= T1) | Výkaz kabelů R1–R7 + 4 regresní testy | elektro služba | K4, **brána WI-043** | S |
| **K5b** | Výkaz konstrukce: nosné trasy, prostupy, přístroje, zdi, desky, otvory jako projekce s verzí | konstrukční služba | K3 (a K5a pro sjednocený výkaz) | S |
| **K6** | Unity: vykreslení desek, zdí, otvorů, prostupů a nosných tras ze snapshotu, nástroje příkazů, „čeká“ / potvrzeno / odmítnuto s důvodem, `ProjectionStatus`. Výsledkový test podle PD-009 (oracle, mutant, `-Upstream none`). | `engine-unity/WhatIf/Assets/Scripts/Workshop/**`, `tools/whatif-workshop/**` | K2, K3 | M–L |
| **K7** | (po Q2) Další domény: `DomainEdge` s `geometryMode = self` pro potrubí, logická datová síť. Nejdřív research, pak implementace. | research → kód | K3; odpověď Q2 | S (research) + M |

**Vztah k ostatním:**

- **T2** (katalog symbolů → `catalogId`, `wi096:122`) je nezávislý na K1–K3 a dodá `definitionId` přístrojů na kotvách. Patří pod WI-041 E1.
- **T4** (import `plan-editor-v2`, `wi096:124`) by mapoval 2D body na kotvy a nosné trasy jednoho patra podle `wi060:48-56`. Jen po Q1 = „rozvíjet“.
- **WI-087** zavádí první otvory a kotvy. Doporučuji, aby jeho formát ID otvoru byl sémantický klíč §2.3 bod 1. Když WI-087 doběhne dřív než K1, K1 převezme jeho formát.
- **WI-090** ukládá trasu kabelu. Pokud poběží před K3, jeho trasa bude seznam bodů a K4 ji převede na odkazy na nosné trasy (migrace, `S`).
- **Pořadí:** K0 → K1 → K2 → K3 → (K5b, K6) a nezávisle po bráně WI-043 → K4 → K5a.

---

## 4. Rozpory a díry ve zdrojích (hlášeno, ne vyřešeno)

- **R1 — osa výšky.** `BuildingModel.cs:28` má `y` nahoru, stejně jako WI-060 §2.1 (`wi060:51`). WI-060 §3.2 ale v pravidlech 3D délky používá pro výšku `z` (`switchboard.z`, `z_route`, `|z_route - z_device|`, `wi060:103-105`). Model používá `y` nahoru. Pravidla R1–R4 v §2.8 jsou přepsaná na `y`.
- **R2 — co jsou „datové sítě“.** WI-041 má síťové domény `net-eth/rs485/fiber` přímo v elektro grafu (`wi041:41,54`). WI-096 Q2 bere „datové sítě“ jako samostatnou doménu mimo v1 (`wi096:139`). Model: fyzická datová kabeláž je v elektro grafu (v1), logická topologie sítě je rozšíření (§2.7). Pokud uživatel myslí Q2 jinak, změní se K7.
- **R3 — vlastník prostupu.** WI-041 dává `CutPenetration` / `SealPenetration` do `ElectroMutationLog` (`wi041:108`). Model je dává do konstrukčního žurnálu (§2.6), protože prostup je strukturální fakt (`Final:280`) sdílený doménami. Mění to návrh pro WI-043 E1/E2, a proto to musí vidět ten, kdo bránu WI-043 uvolňuje.
- **R4 — stabilita ID.** ID sloupů a slotů jsou pořadová (`BuildingGenerator.cs:345,439`), deterministická jen pro stejný spec. D3 identita světa požaduje „Stable canonical identifiers“ (`gpt07.md:656`) a WI-087 stabilní ID otvoru z polohy (`tasks/WI-087.md:17`). `placement.slotId` dnes na pořadové ID spoléhá (`ZonioUnitRegistry.cs:768-785`). Řeší K1 (alias).
- **R5 — skalární revize v registru.** `_catalogRevision` je jeden čítač registru (`ZonioUnitRegistry.cs:39`). ADR-013 globální skalární verzi pro stav světa zamítá (`ADR-013-world-mutation.md:22,27`). Rozpor to přímo není (katalog jednotek ≠ stav světa), ale konstrukce ho nesmí převzít.
- **R6 — `world_revision` v GPT-05.** Příklad výsledku mutace W06 nese `"world_revision": 121` (`research/gpt/gpt05.md:110-125`) proti Final §3.5 a ADR-013 bod 2. Rozpor je už v ADR-013 jako R4 (`ADR-013-world-mutation.md:15`). Model drží ADR-013.
- **R7 — kde běží konstrukční služba.** D-018 dává autoritativní jádro do Rustu (`DECISION_LOG.md:48`). D-030 nechává C# generátor na serveru, Rust přebírá verzované výstupy s hashem (`DECISION_LOG.md:60`). Dnešní budova žije v C# `WhatIf.Workshop.Server` (`WorkshopServerHost.cs:193`). Pro žurnál konstrukce zdroje jazyk neurčují, proto je to otázka QK4.
- **Díra — střecha a fasáda.** Bod 5 uživatele počítá s panely na stěnách a střeše (`wi095:103`), ale budova nemá střechu ani zdi (§1.2). K1 je doplní.
- **Díra — pravidla výkazu konstrukce.** Plan_maker zná jen kabely (`wi096:46`). Pro krabice, lišty, zdi a desky pravidla neexistují (§2.8).

---

## 5. Otázky pro uživatele (jen kde zůstávají 2+ řešení, D-050)

Každá má výchozí odpověď, se kterou návrh počítá. Q2 z WI-096 (rozsah v1) už je v bloku orchestrátora. Tady jen připomínám, že model počítá s výchozí odpovědí „budova + elektro“.

- **QK1 = Q2 z WI-096** (už položeno): rozsah v1. **Výchozí: budova + elektro**, potrubí a logická datová síť jako K7.
- **QK2 — Stavba v1: okamžitá, nebo s časem a materiálem?**
  - (A) Okamžitá: potvrzený příkaz se aktivuje hned, výkaz je jen informativní.
  - (B) Postupná: stavba trvá, kandidát „Construction progress 1–10 Hz“ (`gpt06.md:1053`), spotřebuje materiál z inventáře přes regionální žurnál (USER-004).
  - **Výchozí: A.** Ekonomika a inventář nejsou navržené (OQ-07, `Final:721-723`). B jde přidat později bez změny modelu, jen jako další fáze před aktivací.
- **QK3 — Kdo smí měnit budovu ve v1?**
  - (A) V Dílně kdokoli připojený (lab, jeden hráč, D-001 localhost). `ownerId` se jen zaznamenává.
  - (B) Jen vlastník budovy, ostatní dostanou `rejected{not-owner}`.
  - **Výchozí: A.** Vymáhání přijde s ekonomikou a vlastnictvím (OQ-07).
- **QK4 — Kde poběží konstrukční žurnál a validace?** (architektonické, po rozhodnutí ADR)
  - (A) V C# `WhatIf.Workshop.Server` vedle generátoru (tam, kde je dnes budova a kam míří WI-084/090), s jazykově neutrálním JSON kontraktem `/v0/construction/*`. Do Rust jádra přejde s celou Dílnou podle ADR-016.
  - (B) Rovnou v Rust autoritativním jádře (D-018). C# generátor by dodával L0 jako verzovaný výstup s hashem podle D-030.
  - **Výchozí: A.** Dílna dnes celá běží v C#. B by vyžadovalo Rust hostitele Dílny, který zatím neexistuje.
- **QK5 — Odebrání prvku, na kterém něco závisí.**
  - (A) Odmítnout (`has-dependents` se seznamem), hráč nejdřív odmontuje závislé prvky.
  - (B) Kaskáda: odebrat i závislé prvky v jednom atomickém příkazu, s potvrzením hráče.
  - **Výchozí: A**, shodně s prvním řezem WI-087 (`tasks/WI-087.md:24`). B jde doplnit jako volbu příkazu.

**Chybějící vstupy (nejsou to volby; bez nich zůstávají řádky výkazu bez pravidla):**
- pravidla krabic, lišt a chrániček pro výkaz (počty na přístroj, na metr, na odbočku);
- katalog skladeb zdí a desek, pokud má výkaz počítat i stavební materiál;
- zda má výkaz ukazovat i ceny (plan_maker je nezná, `wi096:46`).

Elektro otázky (ucpávky prostupů, plnění žlabů, průřezy) tady neopakuji. Patří k validaci WI-041 §5.2 (`wi041:164-179`) a WI-095 Z2 (`wi095:319-363`) před branou WI-043.
