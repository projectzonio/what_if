# ADR-007: Environmentální mřížka a vzorkování prostředí

- **Stav:** Proposed — čeká na uživatele: USER-006 věrnost meteorologie (`decisions/USER_DECISIONS.md:111-116`), OQ-18 zachované veličiny (`:167-172`), OQ-05 velikost buňky jako validační parametr (`:210`) · DECISION_LOG (`decisions/DECISION_LOG.md`): žádné D (USER-006, OQ-18, OQ-05 otevřené)
- **Datum:** 2026-11-16 (šablona), 2026-11-24 (doplněno ve WI-010)
- **PE:** PE-004, PE-016 (`decisions/PE_REGISTER.md`)
- **Rozpory:** INT-09 vzorky prostředí, INT-12 vodní bilance (`research/gpt/final_for_orchestrator.md:605`, `:608`)
- **Validace:** V2 Prostor, V7 Prostředí (MB §9); benchmark Environment (`research/gpt/final_for_orchestrator.md:893-905`)
- **Podklad:** MB §3.2, §3.3, §6

## Kontext

- Prostorový stav je hierarchie `SpatialState = (FrameId, AnchorId, Cell[i64;3], Local[f64;3])` (Final §3.2, `research/gpt/final_for_orchestrator.md:432-442`). Velikost buňky `2^15 m` je **návrh, nezměřeno** (`:444`). ECEF je odvozená reprezentace (`:446`).
- Environmentální pole vlastní Environment Runtime (Final §1.3, `research/gpt/final_for_orchestrator.md:105-127`; MB §1.1). Environment dodává podmínky, ne vlastnictví sil (`:477-481`).
- Final odděluje prostorový LOD, environmentální LOD, fyzikální tier, numerickou variantu a doménu/integrátor (Final §2.8, `research/gpt/final_for_orchestrator.md:380-390`).
- **Topologie mřížky.** Šablona doporučovala „cubed-sphere / hybrid“. V `research/gpt` takové doporučení není: zdroje topologii environmentální mřížky nevybírají. Požadují identitu mřížky nebo sítě ve stavu přechodu (`research/gpt/gpt08.md:710`) a konzervativní přenos mezi rozlišeními (`:930-944`).

## Rozhodnutí (navrhované)

1. **Kontrakt vzorku, ne topologie.** Konzumenti čtou prostředí přes verzované vzorky `EnvironmentSample` a `WaterSample` s explicitní časovou platností a revizí (`research/gpt/final_for_orchestrator.md:458-470`; V7, `:883-887`; MB §3.3). Topologie mřížky je interní věc environmentálního modelu.
2. **Identita mřížky je součást stavu.** Profil prostředí nese rozlišení a model, přechod nese identitu mřížky nebo sítě (`research/gpt/gpt08.md:669`, `:710`).
3. **Změna rozlišení je konzervativní vazba, ne interpolace.** Jemnější mřížka nesmí vytvořit atmosférickou hmotu nebo energii jen proto, že má víc buněk (`research/gpt/gpt08.md:200`, `:944`). Pravidla přechodů jsou v ADR-014.
4. **Mutace terénu invaliduje dotčené projekce** (V7, `research/gpt/final_for_orchestrator.md:883-887`; B3:44; B4:42).
5. **Chybějící vzorek** odloží krok nebo použije předem povolený profil s doloženou chybou (INT-09; MB §6; B3:26; B4:42).
6. Mřížka prostředí nenahrazuje prostorové dělení vlastnictví (regiony) ani fyzikální ostrovy (`research/gpt/final_for_orchestrator.md:125-127`).

## Důsledky

- Výběr topologie (např. pro globální atmosféru a oceán) se dělá s modelem podle USER-006 a měří se v benchmark bráně Environment: cena vzorkování a latence projekcí (`research/gpt/final_for_orchestrator.md:893-905`).
- Konzistence vzorků na hranicích regionů je validační invariant V7 (`research/gpt/final_for_orchestrator.md:883-887`). UD doporučuje pro první validaci konzistentní vzorky větru a stavu atmosféry na hranicích regionů (`decisions/USER_DECISIONS.md:113`).
- Vodní bilance začíná prokazatelně dotčenou oblastí s okrajovými toky (INT-12; MB §6; B3:44, B3:59; B4:43).

## Stav

**Proposed.** PE-004 a PE-016 jsou ve Final §7 „Conditional“ (`research/gpt/final_for_orchestrator.md:810`, `:822`). Čeká na USER-006 (cíl věrnosti meteorologie), OQ-18 (zachované veličiny) a OQ-05 jako validační parametr velikosti buňky (`decisions/USER_DECISIONS.md:111-116`, `:167-172`, `:210`; MB §10).

## Otevřené body

- Topologie globální environmentální mřížky: bez podkladu v `research/gpt`. Doporučení: neuzavírat v ADR, vybrat ji s modelem po USER-006 a změřit.
- USER-007 (zpětná vazba entit do atmosféry) mění, zda mřížka přijímá toky od entit (ADR-014).

## Zdroje

- `research/gpt/final_for_orchestrator.md:105-127`, `:380-390`, `:432-446`, `:458-481`, `:605`, `:608`, `:810`, `:822`, `:883-905`
- `research/gpt/gpt08.md:200`, `:669`, `:710`, `:930-944`
- B3:26, B3:44, B3:59; B4:42-43; MB §1.1, §3.2, §3.3, §6, §10
- `decisions/USER_DECISIONS.md:111-116`, `:167-172`, `:210`
