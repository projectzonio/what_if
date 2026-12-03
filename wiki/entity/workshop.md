---
type: entity
sources:
  - src/WhatIf.Workshop/BuildingModel.cs
  - src/WhatIf.Workshop/BuildingGenerator.cs
  - src/WhatIf.Workshop/Modules.cs
  - src/WhatIf.Workshop/Elevator.cs
  - src/WhatIf.Workshop/Clock.cs
  - src/WhatIf.Workshop/WorkshopDefaults.cs
  - tests/WhatIf.Workshop.Tests/Program.cs
  - data/workshop/building.skyscraper.v0.json
  - data/workshop/modules.v0.json
  - agent_pool/shared/reviews/WI-013.md
  - research/claude/wi016-megatower-sizing.md
  - agent_pool/shared/briefs/WI-013.md
  - agent_pool/shared/reviews/WI-016.md
  - agent_pool/shared/reviews/WI-041.md
  - agent_pool/shared/reviews/WI-042.md
  - research/claude/wi041-elektro-architecture.md
  - research/claude/wi042-elektro-mtp-hdo.md
  - decisions/USER_DECISIONS.md
  - decisions/DECISION_LOG.md
updated: 2026-12-03
status: provisional
aliases:
  - dílna
  - workshop
  - mrakodrap
  - megatower
  - holá patra
  - velkoměsto
  - motokárová hala
  - datacentrum
---


# Dílna (Workshop): mrakodrap s holými patry ve velkoměstě Planety 2.0

Fáze W1. Uživatel 2026-11-23: „Mrakodrap ve městě, trafostanice + generátory, rozvodná síť, datová síť, datacentrum... stačí holá patra“; týž den: „Mrakodrap chci obrovský, aby se vešela dráha na motokáru, střelnice, datacentrum.“ Stav: model (WI-013), localhost server (WI-014) a Unity klient (WI-015) hotové a schválené 2026-11-24, další je motokárová hala WI-017; velikost navrhl research WI-016 (schválen).

## Ovládání dnes (po WI-056)
Hráč ovládá Dílnu příkazovou konzolí vlevo dole (Enter/F1, `//help`, popupy) a herní obrazovkou `//dash` — [[workshop-console]], [[workshop-dashboard]]. Pravé panely (`ZonioBuildPanel`, `ZonioHudPanel`) jsou zrušené (uživatel 2026-12-01, WI-056); jejich popis v [[workshop-client]] je historie.

## Architektura (rozhodnuto 2026-11-23)
- Model `src/WhatIf.Workshop` (`netstandard2.1`, bez balíčků a Unity typů) sdílí server i Unity jako DLL, stejně jako knihovny [[what-if-planet-runtime]].
- I single-player = localhost server (WI-014, HTTP + WebSocket, protokol v0) + klient; autoritu má server.
- Unity scéna se staví v `engine-unity/WhatIf` (importováno z `race_game` v `WI-027`, [[what-if-unity-vehicle-base]]). Viz [[what-if-project]].
- Budova = `BuildingSpec` → `BuildingGenerator` → holá patra (deska, sloupy, jádro, sloty). Pásy pater (`bands[]`) mají vlastní výšku a rastr sloupů. `columnSpacing = 0` znamená halu bez vnitřních sloupů (motokára, střelnice).
- Výtah je teleport (`TeleportElevator`), proto se kreslí jen aktuální patro.
- Moduly se vyměňují přes `ModuleRegistry` a `ModuleSelection` (role → implementace). Hodiny bere z PC (`SystemClock`).

## Model v kódu (WI-013, `src/WhatIf.Workshop`)
- DTO jsou `[Serializable]` třídy s veřejnými camelCase poli. Unity `JsonUtility` i `System.Text.Json` s `IncludeFields` je čtou bez další vrstvy. `ModuleSelection` je pole `bindings[{role, implementation}]`, ne slovník.
- Souřadnice budovy jsou lokální: půdorys `[0,width] × [0,depth]`, x = východ, z = sever, y = `floor.elevation`. Jádro i šachty mají absolutní `x, z` v rámci budovy (žádné `y`). Šachta nese `doorSide` a `landingOffset`, výstup `ShaftDef` přidává `doorX/Z` a `landingX/Z`.
- Pás (`FloorBandSpec`) má `id`, `fromFloor`, `floorCount`, `floorHeight`, `columnSpacing` a `slotKinds`. Překryv pásů nebo přesah `floorCount` hodí výjimku se jménem pásu. Hala (`columnSpacing = 0`) má sloupy jen po obvodu a nejvýš 4 velké sloty kolem jádra.
- Role v0: `clock` → `pc`, `elevator` → `teleport`, `building-generator` → `grid-v0` (`WorkshopDefaults.CreateRegistry`). Chybějící výběr vyhodí výjimku, tichý default neexistuje.
- Změřený objem (Release, WI-013): budova 150 × 150 m / 300 pater se generuje 38 ms. Běžné patro má 361 slotů a 391 sloupů, celá budova 107 229 slotů. Klient proto dostává jen hlavičku budovy a jednotlivá patra, ne celý `BuildingDef` (WI-014).

## Čas (uživatel 2026-11-24, USER-002)
„Simulace mají manipulaci času. what_if jako takový musí mít čas serveru, v časové bublině dílny (mrakodrapu) se řídíme zonio simulací.“ Svět = čas serveru, 1:1 s reálným časem, bez zrychlení. Dnešní `SystemClock` (role `clock` → `pc`) je jen v0.

**Konečné znění (uživatel 2026-11-25, D-029, znovu se neptat):** „V simulaci jednotek používáme zrychlení času, už jsem na to odpovídal v několika chatech, lab bude ve 2 realitách- 1 realita je čistě zobrazení zonio simulací- interaktivní frontend s fyzikou reálného světa. V 2. realitě online/kampaň čas serveru- neumožnuje manipulaci času.“ Realita 1 = Zonio lab (zrychlení času v simulacích jednotek, interaktivní frontend). Realita 2 = What If online i kampaň (čas serveru, žádná manipulace ani bublina). Citát z 2026-11-24 výše je v části o bublině mrakodrapu nahrazený. **Potvrzeno D-038 (2026-11-25 13:40):** realita 1 = frontend pro zonio s manipulací času, realita 2 = herní čas serveru; časová kapsle ani bublina nebude (D-040, uživatel: „Časovou bublinu/kapsli vynecháme- uděláme 2 reality.“).

**Fyzika reality 1 (D-043, uživatel 2026-11-25 „3. Ano“ na návrh dohledu):** počítá ji simulace Zonia podle fixních pravidel, server What If se reality 1 nedotkne. Unity kreslí a posílá zásahy jako události se simulovaným časem, geometrie je předpočítaná podle rozmístění. Kolize a gravitace v Unity běží jen při 1× a simulaci neovlivňují; se skutečnou jednotkou jen 1×. Reality sdílejí jen verzovaná data. Otevřený zůstává rozsah interaktivity zobrazovače.

**Dílna je dvojí (uživatel 2026-11-24, rozšířeno 2026-11-27 `D-044`):**
- *Zonio lab (Realita 1):* úplně odtržená od What If. Původně `D-019` („Unity dílna je pouze zobrazovač dat a plně se podřídí zonio simulacím“); od `2026-11-27` (`D-044` bod 2) rozšířeno pro sestavování Zonio jednotek na **obousměrnou interakci**: jednotka sestavená v Zonio sim (backend) se objeví/sestaví ve hře a jednotka postavená ve hře se vytvoří v Zonio sim, přičemž čtecí část Reality 1 i autorita stavu v Zonio sim zůstávají (kontrakt připraví `WI-037` / `ADR-017`).
- *What If (Realita 2):* kopie Dílny jako základna hráče, řízená časem serveru What If (dnešní server WI-014 + klient WI-015).
Rozhodnutí: `decisions/USER_DECISIONS.md` („Rozhodnutí 2026-11-24“, „Odpovědi uživatele 2026-11-27 (~13:10, přes dohled)“) a `decisions/DECISION_LOG.md`.

## Velikost (WI-016, všechno návrh, nezměřeno)
- Doporučení: 160 × 120 m, 108 pater, ≈ 415 m. Pásy: technika, 2 patra datacentra, motokárová hala 12 m bez sloupů (trať 800 m), střelnice 10 / 25 / 50 m. Střelnice 300 m se do věže nevejde (potřebuje ≥ 290 m otevřeno k nebi), patří na venkovní parcelu.
- Výška ani půdorys nenarážejí na přesnost floatu (ulp 0,061 mm v 1 km) ani na zakřivení (0,5 mm přes 160 m). Výška je volba uživatele, ne limit.
- Skutečné meze:
  - Budova za `UnloadRadius` 760 m zmizí, protože obsah existuje jen v blízkých sektorech ([[what-if-planet-far-layer]] kreslí jen terén). Potřebuje vlastní landmark LOD a kolider, nezávislé na sektorech. Dohled vrcholu je 72,7 km pro 415 m a 113 km pro 1 km.
  - Velkoměsto zatíží rozpočet stavby sektoru 3 ms. Sektor se sídlem už měřil 3,14 ms (FAIL).
  - Obsah pater.
- Budova je serverový objekt s vlastním rámcem (jedna kotva), ne obsah sektoru. Sektory pod ní dostanou rovnou podložku.

## Velkoměsto
- Dnes existují sídla `Village / Town / City` s poloměry 450 / 900 / 1400 m (`src/WhatIf.Planet.Anchors/Settlements.cs:30-36`, [[what-if-planet-anchors]]).
- Návrh WI-016: třída `Metropolis`, poloměr 2,5 km, bloky 120 m, výškové budovy jako low-poly obálky. Kandidátní místo je spawn `p20_city` (pobřežní nížina, reliéf 2,3 m). Zatím neověřeno, že tam kotva vznikne.

## Měření a navazující práce
- Plán m1..m9 (≤ 1 h): landmark z 10 / 50 / 100 km, cold worst stavby sektoru velkoměsta ≤ 3 ms, P95 v hale ≤ 16,7 ms, far plane, noční okna, kolize letadla. Detail je v research §6.
- Navržené tickety: velkoměsto, umístění věže + landmark, hala v Unity, měřicí běh, venkovní střelnice a parcela trafostanice/generátorů. Založí se po potvrzení velikosti uživatelem.

- **Elektro vrstva Dílny (`WI-041`, `WI-042`, [[workshop-elektro]]):** research architektury hratelné i generovatelné kabeláže/tras/prostupů (`ElectroComponentDef`, `ElectroTerminalDef`, `ElectroCableDef`, `ElectroBackboneGenerator` + `ElectroMutationLog`) a rozbor nepřímého měření s `MTP1–3`, `FA01 400A`, `FU01`, `ZS`, `ELM+BS`, `OR`, `HDO K1 -> N 0%` z `L1` a výrobny ≤ `100 kW` (`research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg`); veškerá elektro implementace (`WI-043`) zůstává `blocked` do ruční validace uživatele (elektrikáře z povolání).

## Rozdělení stránky (WI-068, 2026-12-01)
Stránka měla > 80 `sources:` a retrieval ořezává zdroje na stránku (`SOURCES_PER_PAGE`, `tools/knowledge/rag-query.js`), proto je obsah rozdělen; žádný zdroj nevypadl.
- [[workshop-site]] — venkovní parcely (`WI-025`, `WI-047`).
- [[workshop-server]] — server `WI-014` a čtecí vrstva Zonio Reality 1 (`WI-028`, `WI-030`, `WI-033`).
- [[workshop-units]] — obousměrné jednotky, most `zonio-unit-bridge`, katalog desek (`WI-037`, `WI-038`, `WI-051`).
- [[workshop-client]] — Unity klient, Zonio panel (historie, zrušen WI-056), 3D desky a Dupont vodiče (`WI-015`, `WI-032`, `WI-040`, `WI-050`..`WI-053`).
- [[workshop-zonio-lab]] — A/B runner, rozšíření HTTP rozhraní, živý E2E (`WI-029`, `WI-031`, `WI-034`, `WI-036`, `WI-039`, `WI-044`, `WI-046`).
- [[workshop-qa-lab]] — QA lab, per-unit telemetrie, preflight (`WI-055`, `WI-057`, `WI-067`).
- [[workshop-kart-track]] — motokárová trať na patře 5, boxy, chůze od výtahu (`WI-078`); motokára [[whatif-kart]] (`WI-077`).
- [[workshop-console]] — příkazová konzole (`WI-056`); [[workshop-dashboard]] — herní dashboard `//dash` (`WI-066`); [[workshop-elektro]] — elektro vrstva (`WI-041`, `WI-042`).


## Mezery
- Hodnoty near/far/shadow v Unity `Planet/**` (race_game) nejsou zdokumentované.
- Samostatná wiki stránka o sídlech a městech planety chybí.
